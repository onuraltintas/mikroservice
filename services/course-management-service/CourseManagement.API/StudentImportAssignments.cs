using System.Globalization;
using CourseManagement.Application;
using CourseManagement.Domain;
using CourseManagement.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace CourseManagement.API;

/// <summary>Who runs a student import or adds a student: the owner, or a teacher of the workspace (15.12.2026).</summary>
public sealed record StudentImportActor(Guid UserId, bool IsOwner);

/// <summary>What a row's optional cells resolve to in the workspace.</summary>
public sealed record ResolvedStudentImportRow(Guid? GroupId, string? GroupName, Guid? TeacherUserId, string? TeacherName,
    string? GuardianName, string? GuardianEmail, string? GuardianPhone, GuardianRelationship? Relationship, string? Error)
{
    public static readonly ResolvedStudentImportRow Empty = new(null, null, null, null, null, null, null, null, null);
}

/// <summary>
/// Group, one-to-one teacher and guardian columns of the student import (15.12.2026). The group and the teacher are found
/// by name (or the teacher by e-mail) among the workspace's own groups and teachers; a teacher importing may only use
/// his own groups and himself. Loaded once for a preview or a commit.
/// </summary>
public sealed class StudentImportAssignments
{
    private static readonly CultureInfo Turkish = CultureInfo.GetCultureInfo("tr-TR");
    private readonly StudentImportActor actor;
    private readonly IReadOnlyList<GroupEntry> groups;
    private readonly IReadOnlyList<TeacherEntry> teachers;

    private StudentImportAssignments(StudentImportActor actor, IReadOnlyList<GroupEntry> groups, IReadOnlyList<TeacherEntry> teachers)
    {
        this.actor = actor;
        this.groups = groups;
        this.teachers = teachers;
    }

    private sealed record GroupEntry(Guid Id, string Name, string CourseName, Guid TeacherUserId);
    private sealed record TeacherEntry(Guid UserId, string? Name, IReadOnlyCollection<string> Emails);

    public static async Task<StudentImportAssignments> LoadAsync(CourseManagementDbContext db, Guid workspaceId, StudentImportActor actor,
        CancellationToken ct)
    {
        var groups = await (from item in db.Groups.AsNoTracking()
            join course in db.Courses.AsNoTracking() on item.CourseId equals course.Id
            where item.WorkspaceId == workspaceId && item.ArchivedAt == null
            select new GroupEntry(item.Id, item.Name, course.Name, item.TeacherUserId)).ToListAsync(ct);
        var ownerId = await db.Workspaces.AsNoTracking().Where(item => item.Id == workspaceId).Select(item => item.OwnerUserId).SingleAsync(ct);
        var teacherIds = await db.Memberships.AsNoTracking().Where(member => member.WorkspaceId == workspaceId && member.IsActive
                && member.Role == WorkspaceRole.Teacher).Select(member => member.UserId).ToListAsync(ct);
        teacherIds.Add(ownerId);
        var names = await db.UserProfiles.AsNoTracking().Where(profile => teacherIds.Contains(profile.UserId))
            .ToDictionaryAsync(profile => profile.UserId, profile => profile.DisplayName, ct);
        var emails = (await db.TeacherEmailInvitations.AsNoTracking().Where(invitation => invitation.WorkspaceId == workspaceId
                && invitation.Status == InvitationStatus.Accepted && invitation.AcceptedUserId != null
                && teacherIds.Contains(invitation.AcceptedUserId.Value))
            .Select(invitation => new { UserId = invitation.AcceptedUserId!.Value, invitation.Email }).ToListAsync(ct))
            .ToLookup(item => item.UserId, item => item.Email.ToLowerInvariant());
        var teachers = teacherIds.Distinct()
            .Select(id => new TeacherEntry(id, names.GetValueOrDefault(id), emails[id].Distinct().ToArray())).ToList();
        return new StudentImportAssignments(actor, groups, teachers);
    }

    /// <summary>Whether <paramref name="groupId"/> is a non-archived group this actor may put students in.</summary>
    public bool CanUseGroup(Guid groupId) =>
        groups.Any(item => item.Id == groupId && (actor.IsOwner || item.TeacherUserId == actor.UserId));

    public ResolvedStudentImportRow Resolve(StudentCsvImportRow row)
    {
        GroupEntry? group = null;
        if (row.Group is not null)
        {
            var (found, error) = FindGroup(row.Group);
            if (error is not null) return ResolvedStudentImportRow.Empty with { Error = error };
            group = found;
            if (!actor.IsOwner && group!.TeacherUserId != actor.UserId)
                return ResolvedStudentImportRow.Empty with { Error = $"Bu grup sizin değil: {row.Group}" };
        }

        TeacherEntry? teacher = null;
        if (row.Teacher is not null)
        {
            var (found, error) = FindTeacher(row.Teacher);
            if (error is not null) return ResolvedStudentImportRow.Empty with { Error = error };
            teacher = found;
            if (!actor.IsOwner && teacher!.UserId != actor.UserId)
                return ResolvedStudentImportRow.Empty with { Error = "Yalnız kendinizi öğretmen olarak yazabilirsiniz." };
        }

        string? guardianEmail = null;
        GuardianRelationship? relationship = null;
        if (row.HasGuardian)
        {
            if (row.GuardianEmail is not null)
            {
                try { guardianEmail = WorkspaceEmailSettings.NormalizeEmail(row.GuardianEmail); }
                catch (ArgumentException) { guardianEmail = null; }
                if (guardianEmail is null) return ResolvedStudentImportRow.Empty with { Error = "Veli e-posta adresi geçersiz." };
            }
            relationship = (GuardianRelationship)(StudentCsvImportParser.ParseRelationship(row.Relationship) ?? 1);
        }

        return new ResolvedStudentImportRow(group?.Id, group is null ? null : $"{group.CourseName} / {group.Name}",
            teacher?.UserId, teacher is null ? null : teacher.Name ?? teacher.Emails.FirstOrDefault(),
            row.HasGuardian ? row.GuardianName : null, guardianEmail, row.HasGuardian ? row.GuardianPhone : null, relationship, null);
    }

    public static string RelationshipLabel(GuardianRelationship relationship) => relationship switch
    {
        GuardianRelationship.Mother => "Anne",
        GuardianRelationship.Father => "Baba",
        GuardianRelationship.LegalGuardian => "Vasi",
        GuardianRelationship.Other => "Diğer",
        _ => "Veli"
    };

    /// <summary>"8-A" by group name; "LGS Matematik / 8-A" when two courses have a group of the same name.</summary>
    private (GroupEntry? Group, string? Error) FindGroup(string text)
    {
        var byName = groups.Where(item => Same(item.Name, text)).ToList();
        if (byName.Count == 1) return (byName[0], null);
        if (byName.Count > 1) return (null, "Bu adda birden çok grup var; \"Kurs adı / Grup adı\" yazın.");
        var slash = text.IndexOf('/');
        if (slash > 0)
        {
            var course = text[..slash];
            var name = text[(slash + 1)..];
            var byCourse = groups.Where(item => Same(item.CourseName, course) && Same(item.Name, name)).ToList();
            if (byCourse.Count == 1) return (byCourse[0], null);
        }
        return (null, $"Grup bulunamadı: {text}");
    }

    private (TeacherEntry? Teacher, string? Error) FindTeacher(string text)
    {
        var matches = text.Contains('@')
            ? teachers.Where(item => item.Emails.Contains(text.Trim().ToLowerInvariant())).ToList()
            : teachers.Where(item => item.Name is not null && Same(item.Name, text)).ToList();
        return matches.Count switch
        {
            1 => (matches[0], null),
            0 => (null, $"Öğretmen bulunamadı: {text}"),
            _ => (null, "Bu adda birden çok öğretmen var; e-posta adresini yazın.")
        };
    }

    private static bool Same(string left, string right) => string.Equals(Fold(left), Fold(right), StringComparison.Ordinal);

    public static string Fold(string text) =>
        string.Join(' ', text.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)).ToUpper(Turkish);

    /// <summary>
    /// Guardians written in an import: an existing guardian of the workspace with the same e-mail, or with the same name and
    /// phone, is linked instead of a new one; two siblings with the same parent in one file share one guardian.
    /// </summary>
    public sealed class GuardianFinder(IEnumerable<GuardianContact> existing)
    {
        private readonly List<GuardianContact> guardians = existing.ToList();

        public GuardianContact? Find(string name, string? email, string? phone)
        {
            if (email is not null)
            {
                var byEmail = guardians.FirstOrDefault(item => string.Equals(item.Email, email, StringComparison.OrdinalIgnoreCase));
                if (byEmail is not null) return byEmail;
            }
            var digits = Digits(phone);
            return digits.Length == 0 ? null
                : guardians.FirstOrDefault(item => Digits(item.PhoneNumber) == digits && Same(item.DisplayName, name));
        }

        public void Add(GuardianContact guardian) => guardians.Add(guardian);

        private static string Digits(string? phone) => new((phone ?? string.Empty).Where(char.IsDigit).ToArray());
    }
}
