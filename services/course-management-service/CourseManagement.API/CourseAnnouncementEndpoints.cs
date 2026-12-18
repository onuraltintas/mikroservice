using System.Security.Claims;
using CourseManagement.Domain;
using CourseManagement.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace CourseManagement.API;

/// <summary>
/// Written announcements by e-mail (MaxKampüs veli planı, Aşama 1). The owner writes to the whole institution, a course,
/// a group or a student; a teacher to their own groups and students. Each student of the target gets one waiting
/// <see cref="CourseEmail"/> that the e-mail worker sends on its next run.
/// </summary>
public static class CourseAnnouncementEndpoints
{
    public const int AnnouncementsPerDay = 10;
    public const int MaxPageSize = 100;

    public static void MapCourseAnnouncementEndpoints(this RouteGroupBuilder api)
    {
        api.MapGet("/workspaces/{workspaceId:guid}/announcements/audience", async (Guid workspaceId, CourseAnnouncementTarget? target,
            Guid? targetId, CourseEmailAudience? audience, ClaimsPrincipal user, CourseManagementDbContext db, CancellationToken ct) =>
        {
            if (target is not { } chosenTarget || audience is not { } chosenAudience || !Enum.IsDefined(chosenTarget)
                || !Enum.IsDefined(chosenAudience))
                return Results.BadRequest(new { code = "Announcement.InvalidInput" });
            var actor = await ActorAsync(db, workspaceId, user, ct);
            if (actor is null) return Results.NotFound();
            var studentIds = await StudentsAsync(db, workspaceId, actor.Value, chosenTarget, targetId, ct);
            if (studentIds is null) return Results.NotFound();
            return Results.Ok(await AudienceAsync(db, workspaceId, studentIds, chosenAudience, ct));
        });

        api.MapPost("/workspaces/{workspaceId:guid}/announcements", async (Guid workspaceId, SendAnnouncementRequest request,
            ClaimsPrincipal user, CourseManagementDbContext db, CancellationToken ct) =>
        {
            if (request.Id == Guid.Empty || !Enum.IsDefined(request.Target) || !Enum.IsDefined(request.Audience))
                return Results.BadRequest(new { code = "Announcement.InvalidInput" });
            string title, body;
            try
            {
                title = CourseAnnouncement.NormalizeTitle(request.Title);
                body = CourseAnnouncement.NormalizeBody(request.Body);
            }
            catch (ArgumentException)
            {
                return Results.BadRequest(new { code = "Announcement.InvalidInput" });
            }
            var actor = await ActorAsync(db, workspaceId, user, ct);
            if (actor is null) return Results.NotFound();

            var existing = await db.Announcements.AsNoTracking().SingleOrDefaultAsync(item => item.Id == request.Id, ct);
            if (existing is not null)
                return existing.WorkspaceId == workspaceId && existing.SentByUserId == actor.Value.UserId && existing.Title == title
                    && existing.Body == body && existing.Target == request.Target && existing.TargetId == request.TargetId
                    && existing.Audience == request.Audience
                    ? Results.Ok((await ViewsAsync(db, workspaceId, [existing], actor.Value.UserId, ct)).Single())
                    : Results.Conflict(new { code = "Announcement.IdempotencyConflict" });

            var studentIds = await StudentsAsync(db, workspaceId, actor.Value, request.Target, request.TargetId, ct);
            if (studentIds is null) return Results.NotFound();
            if (studentIds.Count == 0) return Results.Conflict(new { code = "Announcement.NoStudents" });
            var settings = await db.EmailSettings.AsNoTracking().SingleOrDefaultAsync(item => item.WorkspaceId == workspaceId, ct);
            if (settings?.InformedConsentAt is null) return Results.Conflict(new { code = "Announcement.ConsentRequired" });
            // Whole microseconds, as PostgreSQL stores them: the e-mails are found again by this time.
            var utcNow = DateTimeOffset.UtcNow;
            var now = new DateTimeOffset(utcNow.Ticks - utcNow.Ticks % 10, TimeSpan.Zero);
            var since = now.AddDays(-1);
            if (await db.Announcements.CountAsync(item => item.WorkspaceId == workspaceId && item.SentAt >= since, ct) >= AnnouncementsPerDay)
                return Results.Json(new { code = "Announcement.DailyLimit" }, statusCode: StatusCodes.Status429TooManyRequests);

            var announcement = CourseAnnouncement.Create(request.Id, workspaceId, actor.Value.UserId, title, body, request.Target,
                request.Target == CourseAnnouncementTarget.Workspace ? null : request.TargetId, request.Audience, studentIds.Count, now);
            db.Announcements.Add(announcement);
            foreach (var studentId in studentIds)
                db.Emails.Add(CourseEmail.Create(workspaceId, CourseEmailKind.Announcement, studentId,
                    CourseAnnouncement.EmailKey(announcement.Id, studentId), now, now, [announcement.Id]));
            AssignmentEndpoints.AddAudit(db, workspaceId, actor.Value.UserId, announcement.Id, "Announcement.Sent");
            try
            {
                await db.SaveChangesAsync(ct);
            }
            catch (DbUpdateException exception) when (exception.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
            {
                return Results.Conflict(new { code = "Announcement.ConcurrentCreation" });
            }
            return Results.Created($"/api/course-management/v1/workspaces/{workspaceId}/announcements/{announcement.Id}",
                (await ViewsAsync(db, workspaceId, [announcement], actor.Value.UserId, ct)).Single());
        });

        api.MapGet("/workspaces/{workspaceId:guid}/announcements", async (Guid workspaceId, int? skip, int? take, ClaimsPrincipal user,
            CourseManagementDbContext db, CancellationToken ct) =>
        {
            if (skip is < 0 || take is < 1 or > MaxPageSize) return Results.BadRequest(new { code = "Announcement.InvalidPage" });
            var actor = await ActorAsync(db, workspaceId, user, ct);
            if (actor is null) return Results.NotFound();
            var query = db.Announcements.AsNoTracking().Where(item => item.WorkspaceId == workspaceId);
            // A teacher sees what they sent; the owner sees everything sent in the institution.
            if (!actor.Value.IsOwner) query = query.Where(item => item.SentByUserId == actor.Value.UserId);
            var page = await query.OrderByDescending(item => item.SentAt).ThenBy(item => item.Id)
                .Skip(skip ?? 0).Take(take ?? 50).ToListAsync(ct);
            return Results.Ok(await ViewsAsync(db, workspaceId, page, actor.Value.UserId, ct));
        });
    }

    public readonly record struct AnnouncementActor(Guid UserId, bool IsOwner);

    internal static async Task<AnnouncementActor?> ActorAsync(CourseManagementDbContext db, Guid workspaceId, ClaimsPrincipal user, CancellationToken ct)
    {
        var userId = AssignmentEndpoints.UserId(user);
        if (await db.Workspaces.AnyAsync(item => item.Id == workspaceId && item.OwnerUserId == userId, ct)) return new AnnouncementActor(userId, true);
        return await db.Memberships.AnyAsync(member => member.WorkspaceId == workspaceId && member.UserId == userId && member.IsActive
            && member.Role == WorkspaceRole.Teacher, ct) ? new AnnouncementActor(userId, false) : null;
    }

    /// <summary>
    /// The active students of the target, or null when the target does not exist or is not the actor's to write to.
    /// The whole institution and a course are the owner's; a teacher writes to the groups they teach and to the students
    /// of those groups or of their one-to-one lessons.
    /// </summary>
    public static async Task<IReadOnlyList<Guid>?> StudentsAsync(CourseManagementDbContext db, Guid workspaceId, AnnouncementActor actor,
        CourseAnnouncementTarget target, Guid? targetId, CancellationToken ct)
    {
        var students = db.Students.AsNoTracking().Where(student => student.WorkspaceId == workspaceId && student.IsActive);
        var enrollments = db.Enrollments.AsNoTracking().Where(item => item.WorkspaceId == workspaceId && item.Status == EnrollmentStatus.Active);
        switch (target)
        {
            case CourseAnnouncementTarget.Workspace:
                if (!actor.IsOwner || targetId is not null) return null;
                return await students.Select(student => student.Id).ToListAsync(ct);
            case CourseAnnouncementTarget.Course:
            {
                if (!actor.IsOwner || targetId is not { } courseId
                    || !await db.Courses.AnyAsync(course => course.Id == courseId && course.WorkspaceId == workspaceId, ct))
                    return null;
                return await students.Where(student => enrollments.Any(item => item.StudentId == student.Id
                        && db.Groups.Any(group => group.Id == item.GroupId && group.CourseId == courseId))
                    || db.LessonSeries.Any(series => series.WorkspaceId == workspaceId && series.CourseId == courseId
                        && series.StudentId == student.Id))
                    .Select(student => student.Id).ToListAsync(ct);
            }
            case CourseAnnouncementTarget.Group:
            {
                if (targetId is not { } groupId) return null;
                var group = await db.Groups.AsNoTracking().SingleOrDefaultAsync(item => item.Id == groupId && item.WorkspaceId == workspaceId, ct);
                if (group is null || !actor.IsOwner && group.TeacherUserId != actor.UserId) return null;
                return await students.Where(student => enrollments.Any(item => item.StudentId == student.Id && item.GroupId == groupId))
                    .Select(student => student.Id).ToListAsync(ct);
            }
            case CourseAnnouncementTarget.Student:
            {
                if (targetId is not { } studentId) return null;
                var student = await students.SingleOrDefaultAsync(item => item.Id == studentId, ct);
                if (student is null) return null;
                var teaches = actor.IsOwner || student.OneToOneTeacherUserId == actor.UserId
                    || await enrollments.AnyAsync(item => item.StudentId == studentId && db.Groups.Any(group => group.Id == item.GroupId
                        && group.TeacherUserId == actor.UserId), ct);
                return teaches ? [student.Id] : null;
            }
            default:
                return null;
        }
    }

    /// <summary>How many students and addresses the announcement would reach; no address is shown.</summary>
    public static async Task<AnnouncementAudienceView> AudienceAsync(CourseManagementDbContext db, Guid workspaceId,
        IReadOnlyList<Guid> studentIds, CourseEmailAudience audience, CancellationToken ct)
    {
        var ids = studentIds.ToArray();
        var students = await db.Students.AsNoTracking().Where(student => student.WorkspaceId == workspaceId && ids.Contains(student.Id))
            .Select(student => new { student.Id, student.Email, student.EmailsMuted }).ToListAsync(ct);
        var guardians = audience == CourseEmailAudience.Student ? [] : await (from link in db.StudentGuardianLinks.AsNoTracking()
            join guardian in db.Guardians.AsNoTracking() on link.GuardianContactId equals guardian.Id
            where link.WorkspaceId == workspaceId && link.IsActive && guardian.Email != null && ids.Contains(link.StudentId)
            select new { link.StudentId, Email = guardian.Email! }).ToListAsync(ct);
        var optedOut = (await db.EmailOptOuts.AsNoTracking().Where(item => item.WorkspaceId == workspaceId).Select(item => item.Email)
            .ToListAsync(ct)).ToHashSet(StringComparer.Ordinal);
        var consent = await db.EmailSettings.AsNoTracking().AnyAsync(item => item.WorkspaceId == workspaceId && item.InformedConsentAt != null, ct);

        var reached = 0;
        var muted = 0;
        var addresses = new HashSet<string>(StringComparer.Ordinal);
        foreach (var student in students)
        {
            if (student.EmailsMuted) { muted++; continue; }
            var own = new List<string>();
            if (audience != CourseEmailAudience.Guardians && !string.IsNullOrWhiteSpace(student.Email)) own.Add(student.Email);
            own.AddRange(guardians.Where(item => item.StudentId == student.Id).Select(item => item.Email));
            var usable = own.Select(address => address.Trim().ToLowerInvariant())
                .Where(address => address.Contains('@') && !optedOut.Contains(address)).ToArray();
            if (usable.Length == 0) continue;
            reached++;
            addresses.UnionWith(usable);
        }
        return new AnnouncementAudienceView(students.Count, reached, students.Count - reached - muted, muted, addresses.Count, consent,
            AnnouncementsPerDay);
    }

    private static async Task<IReadOnlyList<AnnouncementView>> ViewsAsync(CourseManagementDbContext db, Guid workspaceId,
        IReadOnlyList<CourseAnnouncement> announcements, Guid userId, CancellationToken ct)
    {
        if (announcements.Count == 0) return [];
        // Each announcement's e-mails were created at its sending time with its key prefix.
        var times = announcements.Select(item => item.SentAt).Distinct().ToArray();
        var emails = await db.Emails.AsNoTracking().Where(email => email.WorkspaceId == workspaceId
                && email.Kind == CourseEmailKind.Announcement && times.Contains(email.CreatedAt))
            .Select(email => new { email.DedupKey, email.Status, email.RecipientCount, email.FailedRecipientCount }).ToListAsync(ct);
        var targetIds = announcements.Where(item => item.TargetId is not null).Select(item => item.TargetId!.Value).Distinct().ToArray();
        var names = new Dictionary<Guid, string>();
        foreach (var row in await db.Courses.AsNoTracking().Where(item => item.WorkspaceId == workspaceId && targetIds.Contains(item.Id))
                     .Select(item => new { item.Id, item.Name }).ToListAsync(ct)) names[row.Id] = row.Name;
        foreach (var row in await db.Groups.AsNoTracking().Where(item => item.WorkspaceId == workspaceId && targetIds.Contains(item.Id))
                     .Select(item => new { item.Id, item.Name }).ToListAsync(ct)) names[row.Id] = row.Name;
        foreach (var row in await db.Students.AsNoTracking().Where(item => item.WorkspaceId == workspaceId && targetIds.Contains(item.Id))
                     .Select(item => new { item.Id, item.DisplayName }).ToListAsync(ct)) names[row.Id] = row.DisplayName;

        return announcements.Select(announcement =>
        {
            var prefix = CourseAnnouncement.KeyPrefix(announcement.Id);
            var own = emails.Where(email => email.DedupKey.StartsWith(prefix, StringComparison.Ordinal)).ToArray();
            return new AnnouncementView(announcement.Id, announcement.Title, announcement.Body, announcement.Target.ToString(),
                announcement.TargetId, announcement.TargetId is { } id ? names.GetValueOrDefault(id) : null, announcement.Audience.ToString(),
                announcement.SentByUserId == userId, announcement.SentAt, announcement.StudentCount,
                own.Count(email => email.Status == CourseEmailStatus.Pending), own.Count(email => email.Status == CourseEmailStatus.Sent),
                own.Count(email => email.Status == CourseEmailStatus.Skipped), own.Sum(email => email.RecipientCount),
                own.Sum(email => email.FailedRecipientCount));
        }).ToArray();
    }
}

public sealed record SendAnnouncementRequest(Guid Id, string? Title, string? Body, CourseAnnouncementTarget Target, Guid? TargetId,
    CourseEmailAudience Audience);

/// <param name="StudentCount">Active students of the target.</param>
/// <param name="ReachableStudentCount">Students with at least one address that has not left the e-mails.</param>
/// <param name="NoAddressStudentCount">Students without such an address.</param>
/// <param name="MutedStudentCount">Students the institution switched e-mails off for.</param>
/// <param name="AddressCount">Different addresses it would go to.</param>
public sealed record AnnouncementAudienceView(int StudentCount, int ReachableStudentCount, int NoAddressStudentCount,
    int MutedStudentCount, int AddressCount, bool ConsentConfirmed, int DailyLimit);

/// <param name="PendingCount">Students whose e-mail waits for the next run.</param>
/// <param name="SentCount">Students whose e-mail went out.</param>
/// <param name="SkippedCount">Students who got none (no address, muted, already told through a sibling).</param>
public sealed record AnnouncementView(Guid Id, string Title, string Body, string Target, Guid? TargetId, string? TargetName,
    string Audience, bool SentByMe, DateTimeOffset SentAt, int StudentCount, int PendingCount, int SentCount, int SkippedCount,
    int RecipientCount, int FailedRecipientCount);
