using Coaching.Application.Interfaces;
using Coaching.Domain.Entities;
using Coaching.Domain.Enums;
using Coaching.Infrastructure.Data;
using EduPlatform.Shared.Contracts.Events.Coaching;
using MassTransit.EntityFrameworkCoreIntegration;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace Coaching.Infrastructure.Reminders;

public sealed class CoachingReminderProcessor(CoachingDbContext db, ICoachingEventPublisher events, TimeProvider clock,
    CoachingReminderScanState? scans = null, Coaching.Application.Profiles.ICoachingAccountDirectory? accounts = null)
{
    // Scans that found nothing more to send; recorded only after their transaction committed.
    private readonly List<(string Kind, string Zone, DateOnly Date)> finishedScans = [];

    private const int BatchSize = 100;
    // A missed task is mentioned for this many days; after that the student has seen it and the reminder would only nag.
    private const int OverdueReminderDays = 3;
    // Parents hear about an assignment that became overdue this recently; older ones (a long outage, the first run) stay quiet.
    private const int OverdueAssignmentDays = 2;

    public async Task<int> ProcessAsync(CancellationToken ct = default)
    {
        var now = clock.GetUtcNow();
        var studyCount = await LockedAsync(() => StudyDaysAsync(now, ct), false, ct); RememberFinishedScans();
        var overdueCount = await LockedAsync(() => StudyDaysAsync(now, ct, true), false, ct); RememberFinishedScans();
        var feeCount = await LockedAsync(() => OverdueFeesAsync(now, ct), false, ct);
        var assignmentCount = await LockedAsync(() => AssignmentsDueAsync(now, ct), false, ct);
        var lateCount = await LockedAsync(() => AssignmentsOverdueAsync(now, ct), false, ct);
        var endingCount = await LockedAsync(() => PlansEndingAsync(now, ct), false, ct);
        return studyCount + overdueCount + feeCount + assignmentCount + lateCount + endingCount + await LockedAsync(() => SessionsAsync(now, ct), true, ct);
    }

    private void RememberFinishedScans()
    {
        foreach (var scan in finishedScans) scans?.Finish(scan.Kind, scan.Zone, scan.Date);
        finishedScans.Clear();
    }

    private async Task<int> StudyDaysAsync(DateTimeOffset now, CancellationToken ct, bool overdue = false)
    {
        finishedScans.Clear();
        var count = 0;
        var kind = overdue ? "StudyOverdue" : "StudyDay";
        // E3 #34 (06.11.2026): everyone is on Türkiye time; reminders are due at 09:00 in Istanbul.
        var zones = new[] { Coaching.Domain.CoachingTime.ZoneId };
        foreach (var zoneId in zones)
        {
            var zone = TimeZoneInfo.FindSystemTimeZoneById(zoneId); var local = TimeZoneInfo.ConvertTime(now, zone);
            if (local.Hour < 9) continue;
            var date = DateOnly.FromDateTime(local.DateTime); var since = date.AddDays(-OverdueReminderDays);
            if (scans?.IsFinished(kind, zoneId, date) == true) continue;
            var limit = BatchSize - count;
            var occurrence = date.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
            var due = TimeZoneInfo.ConvertTimeToUtc(date.ToDateTime(new TimeOnly(9, 0)), zone);
            var plans = await (from plan in db.StudyPlanRevisions.AsNoTracking()
                where plan.IsActive
                    && db.StudyPlanTasks.Any(task => task.RevisionId == plan.Id && task.StudentId == plan.StudentId
                        && !task.IsCompleted && task.SkippedAt == null && (overdue ? task.PlannedDate < date && task.PlannedDate >= since : task.PlannedDate == date))
                    && !db.CoachingReminderReceipts.Any(receipt => receipt.Kind == kind && receipt.SourceId == plan.Id
                        && receipt.RecipientUserId == plan.StudentId && receipt.OccurrenceKey == occurrence)
                orderby plan.StudentId, plan.Id
                select new { plan.Id, plan.StudentId })
                .Take(limit).ToListAsync(ct);
            foreach (var plan in plans)
            {
                var key = "coaching-study-plan:" + plan.StudentId;
                await db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock(hashtextextended({key}, 0))", ct);
                if (!await db.StudyPlanRevisions.AnyAsync(x => x.Id == plan.Id && x.IsActive, ct)
                    || !await db.StudyPlanTasks.AnyAsync(x => x.RevisionId == plan.Id && x.StudentId == plan.StudentId && (overdue ? x.PlannedDate < date && x.PlannedDate >= since : x.PlannedDate == date) && !x.IsCompleted && x.SkippedAt == null, ct)) continue;
                if (await QueueAsync(CoachingReminderReceipt.Create(plan.StudentId, plan.Id, kind, occurrence, due, now.UtcDateTime), ct)) count++;
                if (count == BatchSize) break;
            }
            if (plans.Count < limit) finishedScans.Add((kind, zoneId, date));
            if (count == BatchSize) break;
        }
        return count;
    }

    /// <summary>
    /// User decision 15.11.2026: a plan that covers only part of the way to the exam (this week, or up to a chosen date) ends
    /// today or tomorrow and nothing follows it: whoever made it (the teacher, else the student) is told once, at 09:00.
    /// </summary>
    private async Task<int> PlansEndingAsync(DateTimeOffset now, CancellationToken ct)
    {
        var zone = TimeZoneInfo.FindSystemTimeZoneById(Coaching.Domain.CoachingTime.ZoneId); var local = TimeZoneInfo.ConvertTime(now, zone);
        if (local.Hour < 9) return 0;
        var today = DateOnly.FromDateTime(local.DateTime);
        var due = TimeZoneInfo.ConvertTimeToUtc(today.ToDateTime(new TimeOnly(9, 0)), zone);
        // The weekly source is one JSON value; the few active plans built from a weekly schedule are looked at in memory.
        var plans = await db.StudyPlanRevisions.AsNoTracking().Where(x => x.IsActive && x.WeeklySource != null)
            .Select(x => new { x.Id, x.StudentId, x.CreatedByTeacherId, x.WeeklySource }).ToListAsync(ct);
        var count = 0;
        var ending = plans.Where(x => x.WeeklySource is { Partial: true } source && source.EndDate >= today && source.EndDate <= today.AddDays(1))
            .OrderBy(x => x.StudentId).ToArray();
        // A teacher is told whose plan it is. Without the name (the directory is away) the reminder still goes out.
        var names = new Dictionary<Guid, string>();
        var taught = ending.Where(x => x.CreatedByTeacherId.HasValue).Select(x => x.StudentId).Distinct().ToArray();
        if (accounts is not null && taught.Length > 0)
        {
            try
            {
                foreach (var account in await accounts.GetAccountsAsync(taught, ct))
                    names[account.UserId] = $"{account.FirstName} {account.LastName}".Trim();
            }
            catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested) { }
        }
        foreach (var plan in ending)
        {
            var receipt = CoachingReminderReceipt.Create(plan.CreatedByTeacherId ?? plan.StudentId, plan.Id, "PlanEnding",
                plan.WeeklySource!.EndDate.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture), due, now.UtcDateTime);
            var student = plan.CreatedByTeacherId.HasValue && names.TryGetValue(plan.StudentId, out var name) && name.Length > 0 ? name : null;
            if (await QueueAsync(receipt, ct, student)) count++;
            if (count == BatchSize) break;
        }
        return count;
    }

    private async Task<int> SessionsAsync(DateTimeOffset now, CancellationToken ct)
    {
        var start = now.UtcDateTime; var end = start.AddHours(1); var count = 0;
        var sessions = await db.CoachingSessions.AsNoTracking().Include(x => x.Attendances)
            .Where(x => x.Status == SessionStatus.Scheduled && x.ScheduledDate > start && x.ScheduledDate <= end
                && (!db.CoachingReminderReceipts.Any(receipt => receipt.Kind == "Session" && receipt.SourceId == x.Id
                        && receipt.RecipientUserId == x.TeacherId && receipt.DueAt == x.ScheduledDate)
                    || x.Attendances.Any(attendance => !db.CoachingReminderReceipts.Any(receipt => receipt.Kind == "Session"
                        && receipt.SourceId == x.Id && receipt.RecipientUserId == attendance.StudentId && receipt.DueAt == x.ScheduledDate))))
            .OrderBy(x => x.ScheduledDate).ThenBy(x => x.Id).Take(BatchSize).ToListAsync(ct);
        foreach (var session in sessions)
        {
            var existing = (await db.CoachingReminderReceipts.AsNoTracking()
                .Where(x => x.Kind == "Session" && x.SourceId == session.Id && x.DueAt == session.ScheduledDate)
                .Select(x => x.RecipientUserId).ToListAsync(ct)).ToHashSet();
            foreach (var recipient in session.Attendances.Select(x => x.StudentId).Append(session.TeacherId).Distinct())
            {
                if (existing.Contains(recipient)) continue;
                if (await QueueAsync(CoachingReminderReceipt.Create(recipient, session.Id, "Session",
                    session.ScheduledDate.Ticks.ToString(System.Globalization.CultureInfo.InvariantCulture), session.ScheduledDate, now.UtcDateTime), ct)) count++;
                if (count == BatchSize) break;
            }
            if (count == BatchSize) break;
        }
        return count;
    }

    /// <summary>
    /// Roadmap O8: once per student and due date, within the last 24 hours before an active assignment is due,
    /// a student who has not handed it in is reminded. A moved due date is a new occurrence.
    /// </summary>
    private async Task<int> AssignmentsDueAsync(DateTimeOffset now, CancellationToken ct)
    {
        var start = now.UtcDateTime; var until = start.AddHours(24); var count = 0;
        var waiting = await (from link in db.AssignmentStudents.AsNoTracking()
                join assignment in db.Assignments.AsNoTracking() on link.AssignmentId equals assignment.Id
                where assignment.Status == AssignmentStatus.Active && assignment.DueDate > start && assignment.DueDate <= until
                    && (link.Status == StudentAssignmentStatus.Assigned || link.Status == StudentAssignmentStatus.InProgress)
                    && !db.CoachingReminderReceipts.Any(receipt => receipt.Kind == "AssignmentDue" && receipt.SourceId == assignment.Id
                        && receipt.RecipientUserId == link.StudentId && receipt.DueAt == assignment.DueDate)
                orderby assignment.DueDate, assignment.Id, link.StudentId
                select new { assignment.Id, assignment.Title, assignment.DueDate, link.StudentId })
            .Take(BatchSize).ToListAsync(ct);
        foreach (var item in waiting)
        {
            var due = DateTime.SpecifyKind(item.DueDate, DateTimeKind.Utc);
            var receipt = CoachingReminderReceipt.Create(item.StudentId, item.Id, "AssignmentDue",
                due.Ticks.ToString(System.Globalization.CultureInfo.InvariantCulture), due, now.UtcDateTime);
            if (await QueueAsync(receipt, ct, item.Title)) count++;
        }
        return count;
    }

    /// <summary>
    /// User decision 17.12.2026: once per student and due date, from 09:00 in Istanbul (never at night), an assignment that was
    /// not handed in on time is announced for the student's parents. Who they are is decided by the notification service.
    /// </summary>
    private async Task<int> AssignmentsOverdueAsync(DateTimeOffset now, CancellationToken ct)
    {
        var zone = TimeZoneInfo.FindSystemTimeZoneById(Coaching.Domain.CoachingTime.ZoneId);
        if (TimeZoneInfo.ConvertTime(now, zone).Hour < 9) return 0;
        var until = now.UtcDateTime; var since = until.AddDays(-OverdueAssignmentDays); var count = 0;
        var late = await (from link in db.AssignmentStudents.AsNoTracking()
                join assignment in db.Assignments.AsNoTracking() on link.AssignmentId equals assignment.Id
                where assignment.Status == AssignmentStatus.Active && assignment.DueDate < until && assignment.DueDate >= since
                    && (link.Status == StudentAssignmentStatus.Assigned || link.Status == StudentAssignmentStatus.InProgress)
                    && !db.CoachingReminderReceipts.Any(receipt => receipt.Kind == "AssignmentOverdue" && receipt.SourceId == assignment.Id
                        && receipt.RecipientUserId == link.StudentId && receipt.DueAt == assignment.DueDate)
                orderby assignment.DueDate, assignment.Id, link.StudentId
                select new { assignment.Id, assignment.Title, assignment.DueDate, link.StudentId })
            .Take(BatchSize).ToListAsync(ct);
        foreach (var item in late)
        {
            var due = DateTime.SpecifyKind(item.DueDate, DateTimeKind.Utc);
            var receipt = CoachingReminderReceipt.Create(item.StudentId, item.Id, "AssignmentOverdue",
                due.Ticks.ToString(System.Globalization.CultureInfo.InvariantCulture), due, now.UtcDateTime);
            if (await db.CoachingReminderReceipts.AnyAsync(x => x.Id == receipt.Id, ct)) continue;
            db.CoachingReminderReceipts.Add(receipt);
            await events.PublishAsync(new AssignmentOverdueEvent(receipt.Id, item.Id, item.StudentId, item.Title, due), ct);
            count++;
        }
        return count;
    }

    private async Task<int> OverdueFeesAsync(DateTimeOffset now, CancellationToken ct)
    {
        var count = 0;
        var financialDate = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, TimeZoneInfo.FindSystemTimeZoneById("Europe/Istanbul")).DateTime);
        var overdue = db.CoachingFeeAgreements.AsNoTracking().Where(fee => !fee.IsCancelled
            && (fee.Installments.Where(x => x.DueOn < financialDate).Sum(x => (decimal?)x.Amount) ?? 0m) > fee.PaidAmount);
        // E3 #34 (06.11.2026): everyone is on Türkiye time; reminders are due at 09:00 in Istanbul.
        var zones = new[] { Coaching.Domain.CoachingTime.ZoneId };
        foreach (var zoneId in zones) {
            var zone = TimeZoneInfo.FindSystemTimeZoneById(zoneId); var local = TimeZoneInfo.ConvertTime(now, zone);
            if (local.Hour < 9) continue;
            var date = DateOnly.FromDateTime(local.DateTime); var occurrence = date.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
            var due = TimeZoneInfo.ConvertTimeToUtc(date.ToDateTime(new TimeOnly(9, 0)), zone);
            var students = await (from fee in overdue
                where !db.CoachingReminderReceipts.Any(receipt => receipt.Kind == "FeeOverdue" && receipt.SourceId == fee.StudentId
                        && receipt.RecipientUserId == fee.StudentId && receipt.OccurrenceKey == occurrence)
                select fee.StudentId).Distinct().OrderBy(x => x).Take(BatchSize - count).ToListAsync(ct);
            foreach (var student in students) {
                var studyKey = "coaching-study-plan:" + student; var financeKey = "coaching-finance:" + student;
                await db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock(hashtextextended({studyKey}, 0))", ct);
                await db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock(hashtextextended({financeKey}, 0))", ct);
                if (!await overdue.AnyAsync(x => x.StudentId == student, ct)) continue;
                if (await QueueAsync(CoachingReminderReceipt.Create(student, student, "FeeOverdue", occurrence, due, now.UtcDateTime), ct)) count++;
                if (count == BatchSize) break;
            }
            if (count == BatchSize) break;
        }
        return count;
    }

    private async Task<bool> QueueAsync(CoachingReminderReceipt receipt, CancellationToken ct, string? subjectTitle = null)
    {
        if (db.CoachingReminderReceipts.Local.Any(x => x.Id == receipt.Id)
            || await db.CoachingReminderReceipts.AnyAsync(x => x.Id == receipt.Id, ct)) return false;
        db.CoachingReminderReceipts.Add(receipt);
        await events.PublishAsync(new CoachingReminderDueEvent(receipt.Id, receipt.RecipientUserId, receipt.SourceId, receipt.Kind, receipt.DueAt) { SubjectTitle = subjectTitle }, ct);
        return true;
    }

    private async Task<int> LockedAsync(Func<Task<int>> action, bool sessions, CancellationToken ct)
    {
        var ready = false; var completed = 0; Guid[] receiptIds = [];
        return await db.Database.CreateExecutionStrategy().ExecuteAsync<object?, int>(null, async (_, _, token) =>
        {
            ready = false;
            await using var transaction = await db.Database.BeginTransactionAsync(ct);
            var committed = false;
            var priorStates = db.ChangeTracker.Entries<OutboxState>().ToDictionary(x => x.Entity.OutboxId, x => x.State);
            try
            {
                await db.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock(hashtextextended('coaching-reminders', 0))", ct);
                if (sessions) await db.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock(hashtextextended('coaching-session-scheduling', 0))", ct);
                completed = await action();
                receiptIds = db.ChangeTracker.Entries<CoachingReminderReceipt>().Where(x => x.State == EntityState.Added).Select(x => x.Entity.Id).ToArray();
                await db.SaveChangesAsync(ct); ready = true;
                await transaction.CommitAsync(ct); committed = true; return completed;
            }
            finally
            {
                foreach (var entry in db.ChangeTracker.Entries<CoachingReminderReceipt>().ToArray()) entry.State = EntityState.Detached;
                if (!committed)
                {
                    foreach (var entry in db.ChangeTracker.Entries<OutboxMessage>().ToArray()) entry.State = EntityState.Detached;
                    foreach (var entry in db.ChangeTracker.Entries<OutboxState>().ToArray()) entry.State = priorStates.GetValueOrDefault(entry.Entity.OutboxId, EntityState.Added);
                }
            }
        }, async (_, _, token) =>
        {
            var committed = ready && receiptIds.Length > 0 && await db.CoachingReminderReceipts.AsNoTracking().CountAsync(x => Enumerable.Contains(receiptIds, x.Id), token) == receiptIds.Length;
            if (committed)
            {
                var states = db.ChangeTracker.Entries<OutboxState>().Where(x => x.State == EntityState.Added).ToArray(); var ids = states.Select(x => x.Entity.OutboxId).ToArray();
                var persisted = await db.Set<OutboxState>().AsNoTracking().Where(x => Enumerable.Contains(ids, x.OutboxId)).Select(x => x.OutboxId).ToListAsync(token);
                foreach (var state in states.Where(x => persisted.Contains(x.Entity.OutboxId))) state.State = EntityState.Unchanged;
            }
            return new ExecutionResult<int>(committed, completed);
        }, ct);
    }
}
