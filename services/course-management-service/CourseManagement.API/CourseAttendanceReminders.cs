using System.Security.Cryptography;
using System.Text;
using CourseManagement.Domain;
using CourseManagement.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace CourseManagement.API;

/// <summary>
/// Mobil personel planı M4 (23.12.2026): half an hour after a lesson ends, its teacher is told once that attendance is
/// still missing. Found by looking at ended lessons, so moved, cancelled and handed-over lessons need no extra bookkeeping.
/// </summary>
public static class CourseAttendanceReminders
{
    private const int BatchSize = 200;

    /// <summary>Adds the reminders that are due now; the reminder worker sends them. Returns how many were added.</summary>
    public static async Task<int> CollectAsync(CourseManagementDbContext db, WorkspaceBillingPlans? billing, DateTimeOffset now, CancellationToken ct)
    {
        var endedBefore = now - CourseManagementReminderSchedule.AttendanceDelay;
        var endedAfter = now - CourseManagementReminderSchedule.AttendanceWindow;
        var lessons = await (from lesson in db.LessonSessions.AsNoTracking()
            join workspace in db.Workspaces.AsNoTracking() on lesson.WorkspaceId equals workspace.Id
            where lesson.Status == LessonSessionStatus.Scheduled && lesson.EndsAt <= endedBefore && lesson.EndsAt > endedAfter
                && !workspace.IsErasureReadOnly && workspace.ContentPurgedAt == null
                // Someone who left the institution can no longer mark the lesson.
                && (workspace.OwnerUserId == lesson.TeacherUserId || db.Memberships.Any(member => member.WorkspaceId == lesson.WorkspaceId
                    && member.UserId == lesson.TeacherUserId && member.IsActive && member.Role == WorkspaceRole.Teacher))
                && db.LessonParticipants.Any(participant => participant.WorkspaceId == lesson.WorkspaceId
                    && participant.LessonSessionId == lesson.Id && participant.IsActive
                    && !db.AttendanceRecords.Any(attendance => attendance.WorkspaceId == lesson.WorkspaceId
                        && attendance.LessonSessionId == lesson.Id && attendance.StudentId == participant.StudentId))
                && !db.Reminders.Any(reminder => reminder.WorkspaceId == lesson.WorkspaceId && reminder.RelatedEntityId == lesson.Id
                    && reminder.RecipientUserId == lesson.TeacherUserId && reminder.Type == CourseManagementReminderType.AttendanceMissing
                    && reminder.TargetAt == lesson.EndsAt)
            orderby lesson.EndsAt, lesson.Id
            select new { lesson.Id, lesson.WorkspaceId, lesson.TeacherUserId, lesson.EndsAt }).Take(BatchSize).ToListAsync(ct);

        var added = 0;
        foreach (var workspace in lessons.GroupBy(lesson => lesson.WorkspaceId))
        {
            // A read-only institution cannot mark attendance, so its teachers are not asked to.
            if (!await CourseEmailSender.HasPlanAsync(db, billing, workspace.Key, now, ct)) continue;
            foreach (var lesson in workspace)
                db.Reminders.Add(CourseManagementReminder.Create(ReminderId(lesson.Id, lesson.TeacherUserId, lesson.EndsAt), lesson.WorkspaceId,
                    lesson.Id, lesson.TeacherUserId, CourseManagementReminderType.AttendanceMissing, lesson.EndsAt,
                    CourseManagementReminderSchedule.AttendanceNotificationTime(lesson.EndsAt), now));
            try { added += await db.SaveChangesAsync(ct); }
            // Another replica added the same reminders first; the next run picks up anything left.
            catch (DbUpdateException exception) when (exception.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation }) { }
            finally { db.ChangeTracker.Clear(); }
        }
        return added;
    }

    /// <summary>The same lesson end always gives the same id, so two replicas cannot both tell the teacher.</summary>
    internal static Guid ReminderId(Guid lessonId, Guid teacherUserId, DateTimeOffset endsAt) =>
        new(SHA256.HashData(Encoding.UTF8.GetBytes($"attendance:{lessonId:N}:{teacherUserId:N}:{endsAt.UtcTicks}")).AsSpan(0, 16));

    /// <summary>What the phone opens: the institution, the lesson and its day in Turkey.</summary>
    public static string Target(Guid workspaceId, Guid lessonId, DateTimeOffset endsAt) =>
        $"{workspaceId:D}/{lessonId:D}/{CourseManagementReminderSchedule.IstanbulDay(endsAt):yyyy-MM-dd}";
}
