using CourseManagement.API;
using CourseManagement.Domain;
using CourseManagement.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Shared.IntegrationTests.Fixtures;

namespace CourseManagement.IntegrationTests;

// Veli planı Aşama 5 (18.12.2026): who may write to whom, and that removing a guardian's link ends their access.
public sealed class CourseMessagingPostgresTests
{
    [Fact]
    public async Task Teachers_write_about_their_own_students_and_guardians_lose_access_with_the_link()
    {
        var postgres = new PostgresFixture();
        await postgres.InitializeAsync();
        try
        {
            var options = new DbContextOptionsBuilder<CourseManagementDbContext>().UseNpgsql(postgres.ConnectionString).Options;
            await using (var migrate = new CourseManagementDbContext(options)) await migrate.Database.MigrateAsync();

            var now = DateTimeOffset.UtcNow;
            var owner = Guid.NewGuid();
            var groupTeacher = Guid.NewGuid();
            var soloTeacher = Guid.NewGuid();
            var otherTeacher = Guid.NewGuid();
            var leftTeacher = Guid.NewGuid();
            var guardianUser = Guid.NewGuid();
            var workspace = Workspace.Create(Guid.NewGuid(), owner, "TEST Kurum", WorkspaceType.Institution);
            var course = Course.Create(Guid.NewGuid(), workspace.Id, "TEST Matematik", "Matematik", now);
            var group = CourseGroup.Create(Guid.NewGuid(), workspace.Id, course.Id, groupTeacher, "TEST 8-A", now);
            var leftGroup = CourseGroup.Create(Guid.NewGuid(), workspace.Id, course.Id, leftTeacher, "TEST 8-B", now);
            var child = StudentRecord.Create(Guid.NewGuid(), workspace.Id, "TEST Ada", null, null, now);
            child.SetOneToOneTeacher(soloTeacher);
            var guardian = GuardianContact.Create(Guid.NewGuid(), workspace.Id, "TEST Veli", "veli@ornek.test", null, now);
            guardian.LinkAccount(guardianUser, now);
            var link = StudentGuardianLink.Create(Guid.NewGuid(), workspace.Id, child.Id, guardian.Id, GuardianRelationship.Mother, now);
            var conversation = CourseConversation.Create(Guid.NewGuid(), workspace.Id, CourseConversationKind.TeacherGuardian, child.Id, guardian.Id,
                groupTeacher, now);
            var message = CourseMessage.Create(Guid.NewGuid(), conversation, CourseMessageSide.Staff, groupTeacher, "TEST mesaj", now);
            conversation.Record(message);
            var leftMembership = WorkspaceMembership.Create(workspace.Id, leftTeacher, WorkspaceRole.Teacher);
            leftMembership.Revoke();

            await using (var seed = new CourseManagementDbContext(options))
            {
                seed.Workspaces.Add(workspace);
                seed.Memberships.AddRange(WorkspaceMembership.Create(workspace.Id, groupTeacher, WorkspaceRole.Teacher),
                    WorkspaceMembership.Create(workspace.Id, soloTeacher, WorkspaceRole.Teacher),
                    WorkspaceMembership.Create(workspace.Id, otherTeacher, WorkspaceRole.Teacher), leftMembership);
                seed.UserProfiles.AddRange(CourseUserProfile.Create(groupTeacher, "TEST Zeynep Hoca"), CourseUserProfile.Create(soloTeacher, "TEST Ali Hoca"));
                seed.Courses.Add(course);
                seed.Groups.AddRange(group, leftGroup);
                seed.Students.Add(child);
                seed.Enrollments.AddRange(StudentGroupEnrollment.Create(Guid.NewGuid(), workspace.Id, group.Id, child.Id, now),
                    StudentGroupEnrollment.Create(Guid.NewGuid(), workspace.Id, leftGroup.Id, child.Id, now));
                seed.Guardians.Add(guardian);
                seed.StudentGuardianLinks.Add(link);
                seed.Conversations.Add(conversation);
                seed.Messages.Add(message);
                await seed.SaveChangesAsync();
            }

            await using (var read = new CourseManagementDbContext(options))
            {
                var student = await read.Students.SingleAsync(item => item.Id == child.Id);
                Assert.True(await CourseMessagingEndpoints.TeachesAsync(read, workspace.Id, groupTeacher, student, CancellationToken.None));
                Assert.True(await CourseMessagingEndpoints.TeachesAsync(read, workspace.Id, soloTeacher, student, CancellationToken.None));
                Assert.False(await CourseMessagingEndpoints.TeachesAsync(read, workspace.Id, otherTeacher, student, CancellationToken.None));

                var targets = await CourseMessagingEndpoints.TargetsAsync(read,
                    (await GuardianPanelEndpoints.ChildAsync(read, guardianUser, child.Id, CancellationToken.None))!, CancellationToken.None);
                // The institution first, then the child's teachers who still work there, in Turkish order.
                Assert.Equal([("InstitutionGuardian", (Guid?)null, "TEST Kurum"), ("TeacherGuardian", soloTeacher, "TEST Ali Hoca"),
                    ("TeacherGuardian", groupTeacher, "TEST Zeynep Hoca")], targets.Select(item => (item.Kind, item.TeacherUserId, item.Name)));

                Assert.Equal([conversation.Id], await CourseMessagingEndpoints.GuardianConversationsQuery(read, guardianUser).Select(item => item.Id).ToListAsync());
                Assert.Empty(await CourseMessagingEndpoints.GuardianConversationsQuery(read, Guid.NewGuid()).ToListAsync());
            }

            // The owner removes the guardian's account: the conversation stays the institution's, the guardian no longer reads it.
            await using (var unlink = new CourseManagementDbContext(options))
            {
                (await unlink.Guardians.SingleAsync(item => item.Id == guardian.Id)).UnlinkAccount();
                await unlink.SaveChangesAsync();
            }
            await using (var after = new CourseManagementDbContext(options))
            {
                Assert.Empty(await CourseMessagingEndpoints.GuardianConversationsQuery(after, guardianUser).ToListAsync());
                Assert.Equal(1, await after.Messages.CountAsync());
            }

            // Erasing the guardian record removes the conversations about it.
            await using (var erase = new CourseManagementDbContext(options))
            {
                erase.StudentGuardianLinks.Remove(await erase.StudentGuardianLinks.SingleAsync());
                erase.Guardians.Remove(await erase.Guardians.SingleAsync());
                await erase.SaveChangesAsync();
            }
            await using (var gone = new CourseManagementDbContext(options))
            {
                Assert.Empty(await gone.Conversations.ToListAsync());
                Assert.Empty(await gone.Messages.ToListAsync());
            }
        }
        finally
        {
            await postgres.DisposeAsync();
        }
    }

    [Fact]
    public async Task One_conversation_per_teacher_guardian_and_student()
    {
        var postgres = new PostgresFixture();
        await postgres.InitializeAsync();
        try
        {
            var options = new DbContextOptionsBuilder<CourseManagementDbContext>().UseNpgsql(postgres.ConnectionString).Options;
            await using (var migrate = new CourseManagementDbContext(options)) await migrate.Database.MigrateAsync();
            var now = DateTimeOffset.UtcNow;
            var workspace = Workspace.Create(Guid.NewGuid(), Guid.NewGuid(), "TEST Kurum", WorkspaceType.Institution);
            var child = StudentRecord.Create(Guid.NewGuid(), workspace.Id, "TEST Ada", null, null, now);
            var guardian = GuardianContact.Create(Guid.NewGuid(), workspace.Id, "TEST Veli", "veli@ornek.test", null, now);
            var teacher = Guid.NewGuid();
            await using (var seed = new CourseManagementDbContext(options))
            {
                seed.Workspaces.Add(workspace);
                seed.Students.Add(child);
                seed.Guardians.Add(guardian);
                seed.Conversations.AddRange(
                    CourseConversation.Create(Guid.NewGuid(), workspace.Id, CourseConversationKind.TeacherGuardian, child.Id, guardian.Id, teacher, now),
                    CourseConversation.Create(Guid.NewGuid(), workspace.Id, CourseConversationKind.InstitutionGuardian, child.Id, guardian.Id, null, now));
                await seed.SaveChangesAsync();
            }
            await using (var twiceTeacher = new CourseManagementDbContext(options))
            {
                twiceTeacher.Conversations.Add(CourseConversation.Create(Guid.NewGuid(), workspace.Id, CourseConversationKind.TeacherGuardian,
                    child.Id, guardian.Id, teacher, now));
                await Assert.ThrowsAsync<DbUpdateException>(() => twiceTeacher.SaveChangesAsync());
            }
            await using (var twiceInstitution = new CourseManagementDbContext(options))
            {
                twiceInstitution.Conversations.Add(CourseConversation.Create(Guid.NewGuid(), workspace.Id, CourseConversationKind.InstitutionGuardian,
                    child.Id, guardian.Id, null, now));
                await Assert.ThrowsAsync<DbUpdateException>(() => twiceInstitution.SaveChangesAsync());
            }
        }
        finally
        {
            await postgres.DisposeAsync();
        }
    }
}
