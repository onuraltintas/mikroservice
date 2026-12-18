using CourseManagement.API;
using CourseManagement.Domain;
using CourseManagement.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Shared.IntegrationTests.Fixtures;

namespace CourseManagement.IntegrationTests;

// Veli planı Aşama 4 (18.12.2026): the guardian panel shows one child's lessons, attendance, homework and announcements,
// and nothing about another student.
public sealed class GuardianPanelPostgresTests
{
    [Fact]
    public async Task A_guardian_sees_their_childs_records_and_announcements_only()
    {
        var postgres = new PostgresFixture();
        await postgres.InitializeAsync();
        try
        {
            var options = new DbContextOptionsBuilder<CourseManagementDbContext>().UseNpgsql(postgres.ConnectionString).Options;
            await using (var migrate = new CourseManagementDbContext(options)) await migrate.Database.MigrateAsync();

            var now = DateTimeOffset.UtcNow;
            var guardianUser = Guid.NewGuid();
            var teacher = Guid.NewGuid();
            var workspace = Workspace.Create(Guid.NewGuid(), Guid.NewGuid(), "TEST Kurum", WorkspaceType.Institution);
            var child = StudentRecord.Create(Guid.NewGuid(), workspace.Id, "TEST Ada", null, null, now);
            var other = StudentRecord.Create(Guid.NewGuid(), workspace.Id, "TEST Başka", null, null, now);
            var guardian = GuardianContact.Create(Guid.NewGuid(), workspace.Id, "TEST Veli", "veli@ornek.test", null, now);
            guardian.LinkAccount(guardianUser, now);
            var course = Course.Create(Guid.NewGuid(), workspace.Id, "TEST Matematik", "Matematik", now);

            var upcoming = LessonSession.Create(Guid.NewGuid(), workspace.Id, course.Id, null, teacher, now.AddDays(1), now.AddDays(1).AddHours(1), now);
            var cancelled = LessonSession.Create(Guid.NewGuid(), workspace.Id, course.Id, null, teacher, now.AddDays(2), now.AddDays(2).AddHours(1), now);
            cancelled.Cancel();
            var otherLesson = LessonSession.Create(Guid.NewGuid(), workspace.Id, course.Id, null, teacher, now.AddDays(3), now.AddDays(3).AddHours(1), now);
            var past = LessonSession.Create(Guid.NewGuid(), workspace.Id, course.Id, null, teacher, now.AddDays(-2), now.AddDays(-2).AddHours(1), now);
            past.Complete();

            var assignment = CourseAssignment.Create(Guid.NewGuid(), workspace.Id, course.Id, null, child.Id, teacher, "TEST Ödev", "Sayfa 12",
                now.AddDays(-1), now.AddDays(-3));
            var recipient = CourseAssignmentRecipient.Create(Guid.NewGuid(), workspace.Id, assignment.Id, child.Id);
            recipient.MarkCompletion(CourseAssignmentCompletion.Partial, "3. soru boş", teacher, now);
            recipient.Review(72.5m, "Güzel çalışma", teacher, now);
            var otherRecipient = CourseAssignmentRecipient.Create(Guid.NewGuid(), workspace.Id, assignment.Id, other.Id);

            var toGuardians = CourseAnnouncement.Create(Guid.NewGuid(), workspace.Id, teacher, "TEST Veli toplantısı", "Cuma 18.00",
                CourseAnnouncementTarget.Workspace, null, CourseEmailAudience.Guardians, 2, now.AddHours(-2));
            var toStudents = CourseAnnouncement.Create(Guid.NewGuid(), workspace.Id, teacher, "TEST Öğrencilere", "Yalnız öğrenciler",
                CourseAnnouncementTarget.Workspace, null, CourseEmailAudience.Student, 2, now.AddHours(-1));
            var aboutOther = CourseAnnouncement.Create(Guid.NewGuid(), workspace.Id, teacher, "TEST Başka öğrenci", "Gizli",
                CourseAnnouncementTarget.Student, other.Id, CourseEmailAudience.Both, 1, now);

            await using (var seed = new CourseManagementDbContext(options))
            {
                seed.Workspaces.Add(workspace);
                seed.Students.AddRange(child, other);
                seed.Guardians.Add(guardian);
                seed.StudentGuardianLinks.Add(StudentGuardianLink.Create(Guid.NewGuid(), workspace.Id, child.Id, guardian.Id, GuardianRelationship.Mother, now));
                seed.Courses.Add(course);
                seed.LessonSessions.AddRange(upcoming, cancelled, otherLesson, past);
                seed.LessonParticipants.AddRange(
                    LessonParticipant.Create(Guid.NewGuid(), workspace.Id, upcoming.Id, child.Id),
                    LessonParticipant.Create(Guid.NewGuid(), workspace.Id, cancelled.Id, child.Id),
                    LessonParticipant.Create(Guid.NewGuid(), workspace.Id, otherLesson.Id, other.Id),
                    LessonParticipant.Create(Guid.NewGuid(), workspace.Id, past.Id, child.Id));
                seed.AttendanceRecords.AddRange(
                    AttendanceRecord.Create(Guid.NewGuid(), workspace.Id, past.Id, child.Id, LessonAttendanceStatus.Late, teacher, now),
                    AttendanceRecord.Create(Guid.NewGuid(), workspace.Id, past.Id, other.Id, LessonAttendanceStatus.Absent, teacher, now));
                seed.Assignments.Add(assignment);
                seed.AssignmentRecipients.AddRange(recipient, otherRecipient);
                seed.Announcements.AddRange(toGuardians, toStudents, aboutOther);
                foreach (var announcement in new[] { toGuardians, toStudents })
                foreach (var student in new[] { child, other })
                    seed.Emails.Add(CourseEmail.Create(workspace.Id, CourseEmailKind.Announcement, student.Id,
                        CourseAnnouncement.EmailKey(announcement.Id, student.Id), announcement.SentAt, announcement.SentAt, [announcement.Id]));
                seed.Emails.Add(CourseEmail.Create(workspace.Id, CourseEmailKind.Announcement, other.Id,
                    CourseAnnouncement.EmailKey(aboutOther.Id, other.Id), now, now, [aboutOther.Id]));
                await seed.SaveChangesAsync();
            }

            await using (var read = new CourseManagementDbContext(options))
            {
                var mine = await GuardianPanelEndpoints.ChildAsync(read, guardianUser, child.Id, CancellationToken.None);
                Assert.NotNull(mine);
                Assert.Null(await GuardianPanelEndpoints.ChildAsync(read, guardianUser, other.Id, CancellationToken.None));
                Assert.Null(await GuardianPanelEndpoints.ChildAsync(read, Guid.NewGuid(), child.Id, CancellationToken.None));

                var lessons = await GuardianPanelEndpoints.LessonsAsync(read, mine!, now, CancellationToken.None);
                Assert.Equal([(upcoming.Id, "Scheduled"), (cancelled.Id, "Cancelled")], lessons.Select(item => (item.LessonId, item.Status)));

                var attendance = Assert.Single(await GuardianPanelEndpoints.AttendanceAsync(read, mine!, CancellationToken.None));
                Assert.Equal((past.Id, "Late"), (attendance.LessonId, attendance.Status));

                var homework = Assert.Single(await GuardianPanelEndpoints.AssignmentsAsync(read, mine!, CancellationToken.None));
                Assert.Equal(("Partial", "3. soru boş", 72.5m, "Güzel çalışma"),
                    (homework.Completion, homework.CompletionNote, homework.Score, homework.Feedback));

                var announcements = await GuardianPanelEndpoints.AnnouncementsAsync(read, guardianUser, null, CancellationToken.None);
                var shown = Assert.Single(announcements);
                Assert.Equal((toGuardians.Id, "TEST Kurum"), (shown.Id, shown.WorkspaceName));
                Assert.Equal(["TEST Ada"], shown.StudentNames);
                Assert.Null(shown.ReadAt);
                Assert.Empty(await GuardianPanelEndpoints.AnnouncementsAsync(read, guardianUser, aboutOther.Id, CancellationToken.None));
            }

            await using (var mark = new CourseManagementDbContext(options))
            {
                mark.GuardianAnnouncementReads.Add(GuardianAnnouncementRead.Create(workspace.Id, toGuardians.Id, guardianUser, now));
                await mark.SaveChangesAsync();
            }
            await using (var after = new CourseManagementDbContext(options))
                Assert.NotNull(Assert.Single(await GuardianPanelEndpoints.AnnouncementsAsync(after, guardianUser, null, CancellationToken.None)).ReadAt);
        }
        finally
        {
            await postgres.DisposeAsync();
        }
    }
}
