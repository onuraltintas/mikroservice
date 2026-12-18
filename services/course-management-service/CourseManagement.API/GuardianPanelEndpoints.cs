using System.Security.Claims;
using CourseManagement.Domain;
using CourseManagement.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace CourseManagement.API;

public sealed record GuardianLessonView(Guid LessonId, string CourseName, string? Subject, string? GroupName, string? TeacherName,
    DateTimeOffset StartsAt, DateTimeOffset EndsAt, string Status);
public sealed record GuardianAttendanceView(Guid LessonId, string CourseName, string? Subject, DateTimeOffset StartsAt,
    DateTimeOffset EndsAt, string Status);
public sealed record GuardianAssignmentView(Guid AssignmentId, string CourseName, string Title, string? Instructions, DateTimeOffset DueAt,
    string Completion, string? CompletionNote, decimal? Score, string? Feedback, DateTimeOffset? ReviewedAt);
public sealed record GuardianAnnouncementView(Guid Id, Guid WorkspaceId, string WorkspaceName, string Title, string Body,
    DateTimeOffset SentAt, string[] StudentNames, DateTimeOffset? ReadAt);

/// <summary>
/// The guardian panel (veli planı Aşama 4, 18.12.2026): what a guardian sees about the children an institution linked
/// to their account. Every address answers 404 for a student who is not their active, linked child.
/// </summary>
public sealed record GuardianInstallmentView(Guid Id, string Label, decimal Amount, decimal RemainingAmount, DateOnly DueOn);
public sealed record GuardianPaymentView(Guid Id, string Method, decimal Amount, DateTimeOffset ReceivedAt);
public sealed record GuardianFinanceView(Guid StudentId, decimal Balance, decimal TotalCharges, decimal TotalPayments,
    IReadOnlyList<GuardianInstallmentView> Installments, IReadOnlyList<GuardianPaymentView> Payments);
public sealed record SetGuardianPayerRequest(bool IsPayer);

public static class GuardianPanelEndpoints
{
    private const int PageSize = 100;
    private const int AnnouncementPageSize = 50;

    public static void MapGuardianPanelEndpoints(this RouteGroupBuilder api)
    {
        api.MapGet("/me/guardian/children/{studentId:guid}/lessons", async (Guid studentId, ClaimsPrincipal user,
            CourseManagementDbContext db, CancellationToken ct) =>
        {
            var child = await ChildAsync(db, UserId(user), studentId, ct);
            if (child is null) return Results.NotFound();
            return Results.Ok(await LessonsAsync(db, child, DateTimeOffset.UtcNow, ct));
        });

        api.MapGet("/me/guardian/children/{studentId:guid}/attendance", async (Guid studentId, ClaimsPrincipal user,
            CourseManagementDbContext db, CancellationToken ct) =>
        {
            var child = await ChildAsync(db, UserId(user), studentId, ct);
            if (child is null) return Results.NotFound();
            return Results.Ok(await AttendanceAsync(db, child, ct));
        });

        api.MapGet("/me/guardian/children/{studentId:guid}/assignments", async (Guid studentId, ClaimsPrincipal user,
            CourseManagementDbContext db, CancellationToken ct) =>
        {
            var child = await ChildAsync(db, UserId(user), studentId, ct);
            if (child is null) return Results.NotFound();
            return Results.Ok(await AssignmentsAsync(db, child, ct));
        });

        // Veli planı Aşama 6 (K5): only a guardian the institution marked as payer sees installments and payments, read-only.
        api.MapGet("/me/guardian/children/{studentId:guid}/finance", async (Guid studentId, ClaimsPrincipal user,
            CourseManagementDbContext db, CancellationToken ct) =>
        {
            var child = await ChildAsync(db, UserId(user), studentId, ct);
            if (child is null || !child.IsPayer) return Results.NotFound();
            return Results.Ok(await FinanceAsync(db, child, ct));
        });

        api.MapPut("/workspaces/{workspaceId:guid}/students/{studentId:guid}/guardians/{guardianId:guid}/payer", async (Guid workspaceId,
            Guid studentId, Guid guardianId, SetGuardianPayerRequest request, ClaimsPrincipal user, CourseManagementDbContext db, CancellationToken ct) =>
        {
            var userId = UserId(user);
            // Money is the owner's business, as in the finance pages.
            if (!await db.Workspaces.AnyAsync(item => item.Id == workspaceId && item.OwnerUserId == userId, ct)) return Results.NotFound();
            var link = await db.StudentGuardianLinks.SingleOrDefaultAsync(item => item.WorkspaceId == workspaceId && item.StudentId == studentId
                && item.GuardianContactId == guardianId && item.IsActive, ct);
            if (link is null) return Results.NotFound();
            if (link.IsPayer != request.IsPayer)
            {
                link.SetPayer(request.IsPayer);
                AssignmentEndpoints.AddAudit(db, workspaceId, userId, link.Id, request.IsPayer ? "StudentGuardian.PayerSet" : "StudentGuardian.PayerCleared");
                await db.SaveChangesAsync(ct);
            }
            return Results.Ok(new { guardianId, isPayer = link.IsPayer });
        });

        api.MapGet("/me/guardian/announcements", async (ClaimsPrincipal user, CourseManagementDbContext db, CancellationToken ct) =>
            Results.Ok(await AnnouncementsAsync(db, UserId(user), null, ct)));

        api.MapPost("/me/guardian/announcements/{announcementId:guid}/read", async (Guid announcementId, ClaimsPrincipal user,
            CourseManagementDbContext db, CancellationToken ct) =>
        {
            var userId = UserId(user);
            var announcement = (await AnnouncementsAsync(db, userId, announcementId, ct)).SingleOrDefault();
            if (announcement is null) return Results.NotFound();
            if (announcement.ReadAt is not null) return Results.NoContent();
            db.GuardianAnnouncementReads.Add(GuardianAnnouncementRead.Create(announcement.WorkspaceId, announcementId, userId, DateTimeOffset.UtcNow));
            try { await db.SaveChangesAsync(ct); }
            catch (DbUpdateException exception) when (exception.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
            {
                // Two tabs marked it at once: it is read either way.
            }
            return Results.NoContent();
        });
    }

    /// <summary>
    /// What the payer sees: open and paid installments and the payments, without reversed entries, internal notes or
    /// package details. The balance is the same as in the institution's account page.
    /// </summary>
    public static async Task<GuardianFinanceView> FinanceAsync(CourseManagementDbContext db, GuardianChildView child, CancellationToken ct)
    {
        var installments = await db.Installments.AsNoTracking().Where(item => item.WorkspaceId == child.WorkspaceId && item.StudentId == child.StudentId)
            .OrderBy(item => item.DueOn).ThenBy(item => item.CreatedAt).ToListAsync(ct);
        var payments = await db.Payments.AsNoTracking().Where(item => item.WorkspaceId == child.WorkspaceId && item.StudentId == child.StudentId)
            .OrderBy(item => item.ReceivedAt).ToListAsync(ct);
        var paymentIds = payments.Select(item => item.Id).ToArray();
        var allocations = await db.PaymentAllocations.AsNoTracking().Where(item => item.WorkspaceId == child.WorkspaceId
            && Enumerable.Contains(paymentIds, item.PaymentId)).ToListAsync(ct);
        var reversedInstallments = installments.Where(item => item.ReversalOfInstallmentId is not null)
            .Select(item => item.ReversalOfInstallmentId!.Value).ToHashSet();
        var reversedPayments = payments.Where(item => item.ReversalOfPaymentId is not null).Select(item => item.ReversalOfPaymentId!.Value).ToHashSet();
        var charges = installments.Sum(item => item.Amount);
        var paid = payments.Sum(item => item.Amount);
        return new GuardianFinanceView(child.StudentId, charges - paid, charges, paid,
            installments.Where(item => item.ReversalOfInstallmentId is null && !reversedInstallments.Contains(item.Id))
                .Select(item => new GuardianInstallmentView(item.Id, item.Label, item.Amount,
                    Math.Max(0, item.Amount - allocations.Where(allocation => allocation.InstallmentId == item.Id).Sum(allocation => allocation.Amount)),
                    item.DueOn)).ToArray(),
            payments.Where(item => item.ReversalOfPaymentId is null && !reversedPayments.Contains(item.Id))
                .Select(item => new GuardianPaymentView(item.Id, item.Method.ToString(), item.Amount, item.ReceivedAt)).ToArray());
    }

    /// <summary>The guardian's active, linked child, or null: the only gate of every child address.</summary>
    public static async Task<GuardianChildView?> ChildAsync(CourseManagementDbContext db, Guid userId, Guid studentId, CancellationToken ct) =>
        (await GuardianAccountEndpoints.ChildrenAsync(db, userId, ct)).FirstOrDefault(child => child.StudentId == studentId);

    /// <summary>Lessons from now on, cancelled ones too, so the guardian sees a cancellation.</summary>
    public static async Task<GuardianLessonView[]> LessonsAsync(CourseManagementDbContext db, GuardianChildView child, DateTimeOffset now,
        CancellationToken ct) =>
        (await (from participant in db.LessonParticipants.AsNoTracking()
            join lesson in db.LessonSessions.AsNoTracking() on participant.LessonSessionId equals lesson.Id
            join course in db.Courses.AsNoTracking() on lesson.CourseId equals course.Id
            join groupJoin in db.Groups.AsNoTracking() on lesson.GroupId equals groupJoin.Id into groupJoins
            from courseGroup in groupJoins.DefaultIfEmpty()
            join teacherJoin in db.UserProfiles.AsNoTracking() on lesson.TeacherUserId equals teacherJoin.UserId into teacherJoins
            from teacher in teacherJoins.DefaultIfEmpty()
            where participant.StudentId == child.StudentId && participant.WorkspaceId == child.WorkspaceId
                && lesson.WorkspaceId == child.WorkspaceId && lesson.EndsAt >= now
                && (participant.IsActive || lesson.Status == LessonSessionStatus.Cancelled)
                && lesson.Status != LessonSessionStatus.Completed
            orderby lesson.StartsAt
            select new { lesson.Id, courseName = course.Name, course.Subject, groupName = courseGroup == null ? null : courseGroup.Name,
                teacherName = teacher == null ? null : teacher.DisplayName, lesson.StartsAt, lesson.EndsAt, lesson.Status })
            .Take(PageSize).ToListAsync(ct))
        .Select(row => new GuardianLessonView(row.Id, row.courseName, row.Subject, row.groupName, row.teacherName, row.StartsAt, row.EndsAt,
            row.Status.ToString()))
        .ToArray();

    public static async Task<GuardianAttendanceView[]> AttendanceAsync(CourseManagementDbContext db, GuardianChildView child, CancellationToken ct) =>
        (await (from record in db.AttendanceRecords.AsNoTracking()
            join lesson in db.LessonSessions.AsNoTracking() on record.LessonSessionId equals lesson.Id
            join course in db.Courses.AsNoTracking() on lesson.CourseId equals course.Id
            where record.StudentId == child.StudentId && record.WorkspaceId == child.WorkspaceId
                && lesson.WorkspaceId == child.WorkspaceId && lesson.Status == LessonSessionStatus.Completed
            orderby lesson.StartsAt descending
            select new { lesson.Id, courseName = course.Name, course.Subject, lesson.StartsAt, lesson.EndsAt, record.Status })
            .Take(PageSize).ToListAsync(ct))
        .Select(row => new GuardianAttendanceView(row.Id, row.courseName, row.Subject, row.StartsAt, row.EndsAt, row.Status.ToString()))
        .ToArray();

    /// <summary>Homework with the teacher's mark, note, score and feedback; newest due date first.</summary>
    public static async Task<GuardianAssignmentView[]> AssignmentsAsync(CourseManagementDbContext db, GuardianChildView child, CancellationToken ct) =>
        (await (from recipient in db.AssignmentRecipients.AsNoTracking()
            join assignment in db.Assignments.AsNoTracking() on recipient.AssignmentId equals assignment.Id
            join course in db.Courses.AsNoTracking() on assignment.CourseId equals course.Id
            where recipient.StudentId == child.StudentId && recipient.WorkspaceId == child.WorkspaceId
                && assignment.WorkspaceId == child.WorkspaceId
            orderby assignment.DueAt descending
            select new { assignment.Id, courseName = course.Name, assignment.Title, assignment.Instructions, assignment.DueAt, recipient })
            .Take(PageSize).ToListAsync(ct))
        .Select(row => new GuardianAssignmentView(row.Id, row.courseName, row.Title, row.Instructions, row.DueAt,
            row.recipient.Completion.ToString(), row.recipient.CompletionNote, row.recipient.Score, row.recipient.Feedback, row.recipient.ReviewedAt))
        .ToArray();

    /// <summary>
    /// Announcements sent to guardians (or to guardians and students) about one of the guardian's children: an announcement
    /// e-mail row exists for that child, whatever became of the e-mail itself (sent, muted, no address).
    /// </summary>
    public static async Task<GuardianAnnouncementView[]> AnnouncementsAsync(CourseManagementDbContext db, Guid userId, Guid? onlyId,
        CancellationToken ct)
    {
        var children = await GuardianAccountEndpoints.ChildrenAsync(db, userId, ct);
        if (children.Length == 0) return [];
        var studentIds = children.Select(child => child.StudentId).ToArray();
        var workspaceIds = children.Select(child => child.WorkspaceId).Distinct().ToArray();
        var keys = await db.Emails.AsNoTracking()
            .Where(email => workspaceIds.Contains(email.WorkspaceId) && email.Kind == CourseEmailKind.Announcement
                && studentIds.Contains(email.StudentId))
            .Select(email => new { email.StudentId, email.DedupKey }).ToListAsync(ct);
        var studentsByAnnouncement = keys
            .Select(row => (row.StudentId, AnnouncementId: AnnouncementIdOf(row.DedupKey)))
            .Where(row => row.AnnouncementId is not null && (onlyId is null || row.AnnouncementId == onlyId))
            .GroupBy(row => row.AnnouncementId!.Value)
            .ToDictionary(group => group.Key, group => group.Select(row => row.StudentId).Distinct().ToArray());
        if (studentsByAnnouncement.Count == 0) return [];

        var ids = studentsByAnnouncement.Keys.ToArray();
        var announcements = await db.Announcements.AsNoTracking()
            .Where(item => ids.Contains(item.Id) && workspaceIds.Contains(item.WorkspaceId) && item.Audience != CourseEmailAudience.Student)
            .OrderByDescending(item => item.SentAt).ThenBy(item => item.Id)
            .Take(AnnouncementPageSize).ToListAsync(ct);
        var shownIds = announcements.Select(item => item.Id).ToArray();
        var reads = await db.GuardianAnnouncementReads.AsNoTracking()
            .Where(read => read.UserId == userId && shownIds.Contains(read.AnnouncementId))
            .ToDictionaryAsync(read => read.AnnouncementId, read => read.ReadAt, ct);
        var names = children.ToDictionary(child => child.StudentId, child => child.StudentName);
        var workspaceNames = children.GroupBy(child => child.WorkspaceId).ToDictionary(group => group.Key, group => group.First().WorkspaceName);

        return announcements.Select(item => new GuardianAnnouncementView(item.Id, item.WorkspaceId, workspaceNames[item.WorkspaceId],
                item.Title, item.Body, item.SentAt,
                studentsByAnnouncement[item.Id].Where(names.ContainsKey).Select(id => names[id])
                    .Order(StringComparer.Create(new System.Globalization.CultureInfo("tr-TR"), false)).ToArray(),
                reads.TryGetValue(item.Id, out var readAt) ? readAt : null))
            .ToArray();
    }

    /// <summary>The announcement an announcement e-mail's key names ("announcement:{id}:{student}"), or null.</summary>
    public static Guid? AnnouncementIdOf(string dedupKey)
    {
        const string prefix = "announcement:";
        if (!dedupKey.StartsWith(prefix, StringComparison.Ordinal)) return null;
        var end = dedupKey.IndexOf(':', prefix.Length);
        return end > prefix.Length && Guid.TryParseExact(dedupKey[prefix.Length..end], "N", out var id) ? id : null;
    }

    private static Guid UserId(ClaimsPrincipal user) => Guid.Parse(user.FindFirstValue("sub")!);
}
