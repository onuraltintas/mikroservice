using CourseManagement.API;
using CourseManagement.Domain;
using CourseManagement.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Shared.IntegrationTests.Fixtures;

namespace CourseManagement.IntegrationTests;

// Mobil personel planı M4 (23.12.2026): only the teacher of an ended lesson with missing attendance is reminded, once.
public sealed class AttendanceReminderPostgresTests
{
    [Fact]
    public async Task Teacher_is_reminded_once_for_an_ended_lesson_with_missing_attendance()
    {
        var postgres = new PostgresFixture();
        await postgres.InitializeAsync();
        try
        {
            var options = new DbContextOptionsBuilder<CourseManagementDbContext>().UseNpgsql(postgres.ConnectionString).Options;
            await using (var migrate = new CourseManagementDbContext(options)) await migrate.Database.MigrateAsync();

            // PostgreSQL keeps microseconds.
            var now = DateTimeOffset.FromUnixTimeSeconds(DateTimeOffset.UtcNow.ToUnixTimeSeconds());
            Guid owner = Guid.NewGuid(), left = Guid.NewGuid();
            var workspace = Workspace.Create(Guid.NewGuid(), owner, "TEST Kurum", WorkspaceType.Institution);
            var course = Course.Create(Guid.NewGuid(), workspace.Id, "TEST Matematik", "Matematik", now);
            var first = StudentRecord.Create(Guid.NewGuid(), workspace.Id, "TEST Ada", null, null, now);
            var second = StudentRecord.Create(Guid.NewGuid(), workspace.Id, "TEST Can", null, null, now);
            LessonSession Lesson(Guid teacher, int endedMinutesAgo) => LessonSession.Create(Guid.NewGuid(), workspace.Id, course.Id, null, teacher,
                now.AddMinutes(-endedMinutesAgo - 60), now.AddMinutes(-endedMinutesAgo), now.AddDays(-1));
            var missing = Lesson(owner, 40);
            var marked = Lesson(owner, 40);
            var justEnded = Lesson(owner, 10);
            var old = Lesson(owner, 7 * 60);
            var empty = Lesson(owner, 40);
            var leftTeacher = Lesson(left, 40);

            await using (var seed = new CourseManagementDbContext(options))
            {
                seed.Workspaces.Add(workspace);
                seed.Courses.Add(course);
                seed.Students.AddRange(first, second);
                seed.LessonSessions.AddRange(missing, marked, justEnded, old, empty, leftTeacher);
                foreach (var lesson in new[] { missing, marked, justEnded, old, leftTeacher })
                    foreach (var student in new[] { first, second })
                        seed.LessonParticipants.Add(LessonParticipant.Create(Guid.NewGuid(), workspace.Id, lesson.Id, student.Id));
                foreach (var (lesson, student) in new[] { (missing, first), (marked, first), (marked, second) })
                    seed.AttendanceRecords.Add(AttendanceRecord.Create(Guid.NewGuid(), workspace.Id, lesson.Id, student.Id,
                        LessonAttendanceStatus.Present, owner, now));
                await seed.SaveChangesAsync();
            }

            await using (var collect = new CourseManagementDbContext(options))
            {
                Assert.Equal(1, await CourseAttendanceReminders.CollectAsync(collect, null, now, CancellationToken.None));
                Assert.Equal(0, await CourseAttendanceReminders.CollectAsync(collect, null, now.AddMinutes(1), CancellationToken.None));
            }

            await using var read = new CourseManagementDbContext(options);
            var reminder = await read.Reminders.AsNoTracking().SingleAsync();
            Assert.Equal((missing.Id, owner, CourseManagementReminderType.AttendanceMissing, CourseManagementReminderStatus.Pending),
                (reminder.RelatedEntityId, reminder.RecipientUserId, reminder.Type, reminder.Status));
            Assert.True(CourseManagementReminderSchedule.IsDeliverable(reminder.Type, reminder.TargetAt, now));
            Assert.Equal(3, CourseAttendanceReminders.Target(workspace.Id, missing.Id, missing.EndsAt).Split('/').Length);
        }
        finally
        {
            await postgres.DisposeAsync();
        }
    }
}
