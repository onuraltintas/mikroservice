using System.Data;
using System.Globalization;
using CourseManagement.Domain;
using CourseManagement.Infrastructure;
using EduPlatform.Shared.Contracts.Events.CourseManagement;
using MassTransit;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace CourseManagement.API;

/// <summary>
/// Veli planı Aşama 6 (18.12.2026): tells guardians with accounts about lesson changes, new and reviewed assignments,
/// absences and announcements. Works like the institution e-mails: finds what happened after the correction window,
/// queues one notice per occasion and student, and checks it again when sending. Each guardian chooses in the panel
/// whether it also comes by e-mail or to the phone; the notification service applies that choice.
/// </summary>
public sealed class CourseGuardianNoticeWorker(IServiceScopeFactory scopeFactory, CourseEmailOptions options, CourseManagementFeatures features,
    TimeProvider clock, ILogger<CourseGuardianNoticeWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var polling = TimeSpan.FromSeconds(Math.Clamp(options.PollingSeconds, 1, 600));
        while (!stoppingToken.IsCancellationRequested)
        {
            try { await RunOnceAsync(stoppingToken); }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { return; }
            catch (Exception exception) { logger.LogError(exception, "Course management guardian notice run failed."); }

            try { await Task.Delay(polling, clock, stoppingToken); }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { return; }
        }
    }

    public async Task RunOnceAsync(CancellationToken ct)
    {
        if (!features.GuardianPortal) return;
        await using (var scope = scopeFactory.CreateAsyncScope())
            await CourseGuardianNoticeCollector.CollectAsync(scope.ServiceProvider.GetRequiredService<CourseManagementDbContext>(),
                TimeSpan.FromMinutes(Math.Max(0, options.DelayMinutes)), clock.GetUtcNow(), ct);
        await using (var scope = scopeFactory.CreateAsyncScope())
            await CourseGuardianNoticeSender.SendDueAsync(scope.ServiceProvider.GetRequiredService<CourseManagementDbContext>(),
                scope.ServiceProvider.GetRequiredService<IPublishEndpoint>(), clock.GetUtcNow(), ct);
    }
}

public static class CourseGuardianNoticeCollector
{
    internal static readonly TimeSpan Lookback = TimeSpan.FromHours(6);

    public static async Task CollectAsync(CourseManagementDbContext db, TimeSpan delay, DateTimeOffset now, CancellationToken ct)
    {
        // Only workspaces where some guardian has an account; everyone else would fill the table for nothing.
        var workspaceIds = await db.Guardians.AsNoTracking().Where(guardian => guardian.UserId != null)
            .Select(guardian => guardian.WorkspaceId).Distinct().ToListAsync(ct);
        foreach (var workspaceId in workspaceIds)
        {
            try
            {
                await CollectWorkspaceAsync(db, workspaceId, now - Lookback, now - delay, now, ct);
                await db.SaveChangesAsync(ct);
            }
            // Another replica stored the same notices first; the next poll picks up anything left.
            catch (DbUpdateException exception) when (exception.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation }) { }
            finally { db.ChangeTracker.Clear(); }
        }
    }

    private static async Task CollectWorkspaceAsync(CourseManagementDbContext db, Guid workspaceId, DateTimeOffset since,
        DateTimeOffset settled, DateTimeOffset now, CancellationToken ct)
    {
        var watched = (await (from link in db.StudentGuardianLinks.AsNoTracking()
            join guardian in db.Guardians.AsNoTracking() on link.GuardianContactId equals guardian.Id
            where link.WorkspaceId == workspaceId && link.IsActive && guardian.UserId != null
            select link.StudentId).Distinct().ToListAsync(ct)).ToHashSet();
        if (watched.Count == 0) return;
        var found = new List<(CourseGuardianNoticeKind Kind, Guid StudentId, Guid Reference, string Key)>();

        var absences = await db.AttendanceRecords.AsNoTracking().Where(attendance => attendance.WorkspaceId == workspaceId
                && attendance.Status == LessonAttendanceStatus.Absent && attendance.MarkedAt >= since && attendance.MarkedAt <= settled
                // A support correction tells no one.
                && !db.SupportAccessLogs.Any(log => log.WorkspaceId == workspaceId && log.AdminUserId == attendance.MarkedByUserId && log.IsChange))
            .Select(attendance => new { attendance.StudentId, attendance.LessonSessionId }).ToListAsync(ct);
        found.AddRange(absences.Select(item => (CourseGuardianNoticeKind.Absence, item.StudentId, item.LessonSessionId,
            $"absence:{item.LessonSessionId:N}:{item.StudentId:N}")));

        var reviews = await db.AssignmentRecipients.AsNoTracking().Where(item => item.WorkspaceId == workspaceId
                && (item.CompletionMarkedAt >= since && item.CompletionMarkedAt <= settled || item.ReviewedAt >= since && item.ReviewedAt <= settled))
            .Select(item => new { item.StudentId, item.AssignmentId }).ToListAsync(ct);
        found.AddRange(reviews.Select(item => (CourseGuardianNoticeKind.AssignmentReviewed, item.StudentId, item.AssignmentId,
            $"review:{item.AssignmentId:N}:{item.StudentId:N}")));

        var assigned = await (from recipient in db.AssignmentRecipients.AsNoTracking()
            join assignment in db.Assignments.AsNoTracking() on recipient.AssignmentId equals assignment.Id
            where recipient.WorkspaceId == workspaceId && assignment.CreatedAt >= since && assignment.CreatedAt <= settled
            select new { recipient.StudentId, recipient.AssignmentId }).ToListAsync(ct);
        found.AddRange(assigned.Select(item => (CourseGuardianNoticeKind.AssignmentNew, item.StudentId, item.AssignmentId,
            $"assignment:{item.AssignmentId:N}:{item.StudentId:N}")));

        found.AddRange(await LessonChangesAsync(db, workspaceId, since, settled, now, ct));

        var announcementEmails = await db.Emails.AsNoTracking().Where(email => email.WorkspaceId == workspaceId
                && email.Kind == CourseEmailKind.Announcement && email.CreatedAt >= since && email.CreatedAt <= now)
            .Select(email => new { email.StudentId, email.ReferencesJson }).ToListAsync(ct);
        var sent = announcementEmails.Select(item => (item.StudentId, AnnouncementId: CourseEmail.ParseReferences(item.ReferencesJson).FirstOrDefault()))
            .Where(item => item.AnnouncementId != Guid.Empty).ToList();
        var announcementIds = sent.Select(item => item.AnnouncementId).Distinct().ToArray();
        // Only announcements meant for guardians.
        var forGuardians = (await db.Announcements.AsNoTracking().Where(item => item.WorkspaceId == workspaceId && Enumerable.Contains(announcementIds, item.Id)
                && (item.Audience == CourseEmailAudience.Guardians || item.Audience == CourseEmailAudience.Both))
            .Select(item => item.Id).ToListAsync(ct)).ToHashSet();
        found.AddRange(sent.Where(item => forGuardians.Contains(item.AnnouncementId)).Select(item => (CourseGuardianNoticeKind.Announcement,
            item.StudentId, item.AnnouncementId, $"announcement:{item.AnnouncementId:N}:{item.StudentId:N}")));

        var wanted = found.Where(item => watched.Contains(item.StudentId)).DistinctBy(item => item.Key).ToList();
        if (wanted.Count == 0) return;
        var keys = wanted.Select(item => item.Key).ToArray();
        var known = (await db.GuardianNotices.AsNoTracking().Where(notice => notice.WorkspaceId == workspaceId && Enumerable.Contains(keys, notice.DedupKey))
            .Select(notice => notice.DedupKey).ToListAsync(ct)).ToHashSet(StringComparer.Ordinal);
        foreach (var item in wanted.Where(item => !known.Contains(item.Key)))
            db.GuardianNotices.Add(CourseGuardianNotice.Create(workspaceId, item.Kind, item.StudentId, item.Reference, item.Key, now));
    }

    /// <summary>The same lesson and series changes the institution e-mail reports; every change is its own occasion.</summary>
    private static async Task<IEnumerable<(CourseGuardianNoticeKind, Guid, Guid, string)>> LessonChangesAsync(CourseManagementDbContext db,
        Guid workspaceId, DateTimeOffset since, DateTimeOffset settled, DateTimeOffset now, CancellationToken ct)
    {
        string[] lessonActions = ["LessonSession.Cancelled", "LessonSession.Rescheduled", "LessonSession.SeriesSlotCancelled"];
        string[] seriesActions = ["LessonSeries.ScheduleUpdated", "LessonSeries.FutureCancelled"];
        var changes = await db.AuditEntries.AsNoTracking().Where(entry => entry.WorkspaceId == workspaceId
                && entry.OccurredAt >= since && entry.OccurredAt <= settled
                && (lessonActions.Contains(entry.Action) || seriesActions.Contains(entry.Action)))
            .Select(entry => new { entry.TargetId, entry.Action, entry.OccurredAt }).ToListAsync(ct);
        var result = new List<(CourseGuardianNoticeKind, Guid, Guid, string)>();
        string Key(Guid reference, Guid student, DateTimeOffset at) => $"lesson:{reference:N}:{student:N}:{at.UtcTicks}";

        var lessonChanges = changes.Where(change => lessonActions.Contains(change.Action)).ToList();
        var lessonIds = lessonChanges.Select(change => change.TargetId).Distinct().ToArray();
        if (lessonIds.Length > 0)
        {
            var participants = await (from participant in db.LessonParticipants.AsNoTracking()
                join lesson in db.LessonSessions.AsNoTracking() on participant.LessonSessionId equals lesson.Id
                where participant.WorkspaceId == workspaceId && Enumerable.Contains(lessonIds, participant.LessonSessionId)
                    && participant.IsActive && lesson.StartsAt > now
                select new { participant.StudentId, participant.LessonSessionId }).ToListAsync(ct);
            foreach (var change in lessonChanges)
                result.AddRange(participants.Where(item => item.LessonSessionId == change.TargetId).Select(item =>
                    (CourseGuardianNoticeKind.LessonChanged, item.StudentId, item.LessonSessionId, Key(item.LessonSessionId, item.StudentId, change.OccurredAt))));
        }

        var seriesChanges = changes.Where(change => seriesActions.Contains(change.Action)).ToList();
        var seriesIds = seriesChanges.Select(change => change.TargetId).Distinct().ToArray();
        if (seriesIds.Length > 0)
        {
            var series = await db.LessonSeries.AsNoTracking().Where(item => item.WorkspaceId == workspaceId && Enumerable.Contains(seriesIds, item.Id))
                .Select(item => new { item.Id, item.GroupId, item.StudentId }).ToListAsync(ct);
            var groupIds = series.Where(item => item.GroupId != null).Select(item => item.GroupId!.Value).ToArray();
            var enrolled = await db.Enrollments.AsNoTracking().Where(item => item.WorkspaceId == workspaceId
                    && Enumerable.Contains(groupIds, item.GroupId) && item.Status == EnrollmentStatus.Active)
                .Select(item => new { item.GroupId, item.StudentId }).ToListAsync(ct);
            foreach (var change in seriesChanges)
                foreach (var item in series.Where(item => item.Id == change.TargetId))
                {
                    var students = enrolled.Where(row => row.GroupId == item.GroupId).Select(row => row.StudentId).ToList();
                    if (item.StudentId is Guid single) students.Add(single);
                    result.AddRange(students.Distinct().Select(student =>
                        (CourseGuardianNoticeKind.LessonChanged, student, item.Id, Key(item.Id, student, change.OccurredAt))));
                }
        }
        return result;
    }
}

public static class CourseGuardianNoticeSender
{
    public const int BatchSize = 200;

    public static async Task<int> SendDueAsync(CourseManagementDbContext db, IPublishEndpoint publish, DateTimeOffset now, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);
        var due = await db.GuardianNotices.FromSqlInterpolated($"""
            SELECT * FROM "CourseGuardianNotices"
            WHERE "Status" = {(int)CourseGuardianNoticeStatus.Pending} AND "CreatedAt" <= {now}
            ORDER BY "CreatedAt"
            LIMIT {BatchSize}
            FOR UPDATE SKIP LOCKED
            """).ToListAsync(ct);
        var sent = 0;
        foreach (var notice in due)
        {
            var message = await ComposeAsync(db, notice, ct);
            if (message is null) { notice.Skip(now); continue; }
            await publish.Publish(message, context => context.MessageId = notice.Id, ct);
            notice.MarkSent(now);
            sent++;
        }
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return sent;
    }

    /// <summary>The notice as it stands now, or null when it no longer holds (corrected mark, removed work) or nobody is left to tell.</summary>
    internal static async Task<CourseManagementGuardianNoticeV1?> ComposeAsync(CourseManagementDbContext db, CourseGuardianNotice notice, CancellationToken ct)
    {
        var student = await db.Students.AsNoTracking().SingleOrDefaultAsync(item => item.Id == notice.StudentId
            && item.WorkspaceId == notice.WorkspaceId && item.IsActive, ct);
        if (student is null) return null;
        var recipients = await (from link in db.StudentGuardianLinks.AsNoTracking()
            join guardian in db.Guardians.AsNoTracking() on link.GuardianContactId equals guardian.Id
            where link.WorkspaceId == notice.WorkspaceId && link.StudentId == student.Id && link.IsActive && guardian.UserId != null
            select guardian.UserId!.Value).Distinct().ToListAsync(ct);
        if (recipients.Count == 0) return null;

        var name = student.DisplayName;
        (string Title, string Body)? text = notice.Kind switch
        {
            CourseGuardianNoticeKind.Absence => await AbsenceAsync(db, notice, name, ct),
            CourseGuardianNoticeKind.AssignmentNew => await AssignmentAsync(db, notice, name, reviewed: false, ct),
            CourseGuardianNoticeKind.AssignmentReviewed => await AssignmentAsync(db, notice, name, reviewed: true, ct),
            CourseGuardianNoticeKind.LessonChanged => await LessonAsync(db, notice, name, ct),
            CourseGuardianNoticeKind.Announcement => await AnnouncementAsync(db, notice, ct),
            _ => null
        };
        if (text is null) return null;
        return new CourseManagementGuardianNoticeV1(notice.Id, notice.WorkspaceId, notice.Kind.ToString(), student.Id, text.Value.Title,
            text.Value.Body, recipients, notice.ReferenceId.ToString());
    }

    public static string Format(DateTimeOffset at) =>
        TimeZoneInfo.ConvertTime(at, CourseManagementTime.Turkey).ToString("d MMMM yyyy HH:mm", CultureInfo.GetCultureInfo("tr-TR"));

    private static async Task<(string, string)?> AbsenceAsync(CourseManagementDbContext db, CourseGuardianNotice notice, string name, CancellationToken ct)
    {
        var lesson = await (from attendance in db.AttendanceRecords.AsNoTracking()
            join session in db.LessonSessions.AsNoTracking() on attendance.LessonSessionId equals session.Id
            where attendance.LessonSessionId == notice.ReferenceId && attendance.StudentId == notice.StudentId
                && attendance.Status == LessonAttendanceStatus.Absent
            select new { session.StartsAt }).FirstOrDefaultAsync(ct);
        return lesson is null ? null : ("Devamsızlık", $"{name}, {Format(lesson.StartsAt)} dersine katılmadı.");
    }

    private static async Task<(string, string)?> AssignmentAsync(CourseManagementDbContext db, CourseGuardianNotice notice, string name, bool reviewed,
        CancellationToken ct)
    {
        var assignment = await (from recipient in db.AssignmentRecipients.AsNoTracking()
            join item in db.Assignments.AsNoTracking() on recipient.AssignmentId equals item.Id
            where recipient.AssignmentId == notice.ReferenceId && recipient.StudentId == notice.StudentId
            select new { item.Title, item.DueAt, recipient.Completion, recipient.Score, recipient.Feedback }).FirstOrDefaultAsync(ct);
        if (assignment is null) return null;
        if (!reviewed) return ("Yeni ödev", $"{name} için yeni ödev: {assignment.Title}. Son teslim: {Format(assignment.DueAt)}.");
        var marked = assignment.Completion != CourseAssignmentCompletion.NotMarked || assignment.Score is not null || assignment.Feedback is not null;
        return marked ? ("Ödev değerlendirildi", $"{name} için \"{assignment.Title}\" ödevi değerlendirildi.") : null;
    }

    private static async Task<(string, string)?> LessonAsync(CourseManagementDbContext db, CourseGuardianNotice notice, string name, CancellationToken ct)
    {
        var lesson = await db.LessonSessions.AsNoTracking().Where(item => item.Id == notice.ReferenceId)
            .Select(item => new { item.StartsAt, item.Status }).FirstOrDefaultAsync(ct);
        // A student taken out of the lesson meanwhile is no longer told about it (a cancelled lesson keeps its list).
        if (lesson is not null && lesson.Status != LessonSessionStatus.Cancelled && !await db.LessonParticipants.AnyAsync(item =>
                item.LessonSessionId == notice.ReferenceId && item.StudentId == notice.StudentId && item.IsActive, ct))
            return null;
        if (lesson is not null)
            return lesson.Status == LessonSessionStatus.Cancelled
                ? ("Ders iptal edildi", $"{name} için {Format(lesson.StartsAt)} dersi iptal edildi.")
                : ("Ders zamanı değişti", $"{name} için bir dersin yeni zamanı: {Format(lesson.StartsAt)}.");
        var series = await db.LessonSeries.AsNoTracking().AnyAsync(item => item.Id == notice.ReferenceId, ct);
        return series ? ("Ders programı değişti", $"{name} için ders programı güncellendi. Güncel programı veli panelinde görebilirsiniz.") : null;
    }

    private static async Task<(string, string)?> AnnouncementAsync(CourseManagementDbContext db, CourseGuardianNotice notice, CancellationToken ct)
    {
        var title = await db.Announcements.AsNoTracking().Where(item => item.Id == notice.ReferenceId).Select(item => item.Title)
            .FirstOrDefaultAsync(ct);
        return title is null ? null : ("Yeni duyuru", title);
    }
}
