using CourseManagement.API;
using CourseManagement.Domain;
using CourseManagement.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Shared.IntegrationTests.Fixtures;

namespace CourseManagement.IntegrationTests;

// Veli planı Aşama 3 (18.12.2026): a guardian sees only their own children, and loses them when the link goes.
public sealed class GuardianAccountPostgresTests
{
    [Fact]
    public async Task A_guardian_sees_only_active_children_of_their_own_contacts()
    {
        var postgres = new PostgresFixture();
        await postgres.InitializeAsync();
        try
        {
            var options = new DbContextOptionsBuilder<CourseManagementDbContext>().UseNpgsql(postgres.ConnectionString).Options;
            await using (var migrate = new CourseManagementDbContext(options)) await migrate.Database.MigrateAsync();

            var now = DateTimeOffset.UtcNow;
            var guardianUser = Guid.NewGuid();
            var otherUser = Guid.NewGuid();
            var first = Workspace.Create(Guid.NewGuid(), Guid.NewGuid(), "TEST Birinci Kurum", WorkspaceType.Institution);
            var second = Workspace.Create(Guid.NewGuid(), Guid.NewGuid(), "TEST İkinci Kurum", WorkspaceType.Institution);
            var child = StudentRecord.Create(Guid.NewGuid(), first.Id, "TEST Ada", null, null, now);
            var sibling = StudentRecord.Create(Guid.NewGuid(), first.Id, "TEST Can", null, null, now);
            var archived = StudentRecord.Create(Guid.NewGuid(), first.Id, "TEST Arşiv", null, null, now);
            archived.SetActive(false);
            var unlinkedChild = StudentRecord.Create(Guid.NewGuid(), first.Id, "TEST Eski Bağ", null, null, now);
            var stranger = StudentRecord.Create(Guid.NewGuid(), first.Id, "TEST Başka Öğrenci", null, null, now);
            var otherWorkspaceChild = StudentRecord.Create(Guid.NewGuid(), second.Id, "TEST Diğer Kurum", null, null, now);

            // The same parent recorded twice for siblings: both contacts carry the account.
            var contact = GuardianContact.Create(Guid.NewGuid(), first.Id, "TEST Veli", "veli@ornek.test", null, now);
            var duplicate = GuardianContact.Create(Guid.NewGuid(), first.Id, "TEST Veli (2)", "veli@ornek.test", null, now);
            contact.LinkAccount(guardianUser, now);
            duplicate.LinkAccount(guardianUser, now);
            var strangerContact = GuardianContact.Create(Guid.NewGuid(), first.Id, "TEST Başka Veli", "baska@ornek.test", null, now);
            strangerContact.LinkAccount(otherUser, now);
            // In the second workspace the same address has a contact, but no account was linked there.
            var notLinked = GuardianContact.Create(Guid.NewGuid(), second.Id, "TEST Veli", "veli@ornek.test", null, now);
            var oldLink = StudentGuardianLink.Create(Guid.NewGuid(), first.Id, unlinkedChild.Id, contact.Id, GuardianRelationship.Parent, now);
            oldLink.Deactivate();

            await using (var seed = new CourseManagementDbContext(options))
            {
                seed.Workspaces.AddRange(first, second);
                seed.Students.AddRange(child, sibling, archived, unlinkedChild, stranger, otherWorkspaceChild);
                seed.Guardians.AddRange(contact, duplicate, strangerContact, notLinked);
                seed.StudentGuardianLinks.AddRange(
                    StudentGuardianLink.Create(Guid.NewGuid(), first.Id, child.Id, contact.Id, GuardianRelationship.Parent, now),
                    StudentGuardianLink.Create(Guid.NewGuid(), first.Id, child.Id, duplicate.Id, GuardianRelationship.Parent, now),
                    StudentGuardianLink.Create(Guid.NewGuid(), first.Id, sibling.Id, duplicate.Id, GuardianRelationship.Parent, now),
                    StudentGuardianLink.Create(Guid.NewGuid(), first.Id, archived.Id, contact.Id, GuardianRelationship.Parent, now),
                    oldLink,
                    StudentGuardianLink.Create(Guid.NewGuid(), first.Id, stranger.Id, strangerContact.Id, GuardianRelationship.Parent, now),
                    StudentGuardianLink.Create(Guid.NewGuid(), second.Id, otherWorkspaceChild.Id, notLinked.Id, GuardianRelationship.Parent, now));
                await seed.SaveChangesAsync();
            }

            await using (var read = new CourseManagementDbContext(options))
            {
                var children = await GuardianAccountEndpoints.ChildrenAsync(read, guardianUser, CancellationToken.None);
                Assert.Equal(["TEST Ada", "TEST Can"], children.Select(item => item.StudentName));
                Assert.All(children, item => Assert.Equal(first.Id, item.WorkspaceId));
                Assert.Empty(await GuardianAccountEndpoints.ChildrenAsync(read, Guid.NewGuid(), CancellationToken.None));
                Assert.Equal(["TEST Başka Öğrenci"],
                    (await GuardianAccountEndpoints.ChildrenAsync(read, otherUser, CancellationToken.None)).Select(item => item.StudentName));
            }

            // The owner removes both links: the guardian sees nothing at once.
            await using (var unlink = new CourseManagementDbContext(options))
            {
                foreach (var guardian in await unlink.Guardians.Where(item => item.UserId == guardianUser).ToListAsync())
                    guardian.UnlinkAccount();
                await unlink.SaveChangesAsync();
            }
            await using (var after = new CourseManagementDbContext(options))
                Assert.Empty(await GuardianAccountEndpoints.ChildrenAsync(after, guardianUser, CancellationToken.None));
        }
        finally
        {
            await postgres.DisposeAsync();
        }
    }

    [Fact]
    public async Task One_open_invitation_per_guardian_and_removing_the_contact_removes_its_invitations()
    {
        var postgres = new PostgresFixture();
        await postgres.InitializeAsync();
        try
        {
            var options = new DbContextOptionsBuilder<CourseManagementDbContext>().UseNpgsql(postgres.ConnectionString).Options;
            await using (var migrate = new CourseManagementDbContext(options)) await migrate.Database.MigrateAsync();
            var now = DateTimeOffset.UtcNow;
            var workspace = Workspace.Create(Guid.NewGuid(), Guid.NewGuid(), "TEST Kurum", WorkspaceType.Institution);
            var guardian = GuardianContact.Create(Guid.NewGuid(), workspace.Id, "TEST Veli", "veli@ornek.test", null, now);
            var (open, _) = GuardianInvitation.Create(Guid.NewGuid(), workspace.Id, guardian.Id, "veli@ornek.test", workspace.OwnerUserId, now);
            await using (var seed = new CourseManagementDbContext(options))
            {
                seed.Workspaces.Add(workspace);
                seed.Guardians.Add(guardian);
                seed.GuardianInvitations.Add(open);
                await seed.SaveChangesAsync();
            }

            await using (var second = new CourseManagementDbContext(options))
            {
                var (another, _) = GuardianInvitation.Create(Guid.NewGuid(), workspace.Id, guardian.Id, "veli@ornek.test", workspace.OwnerUserId, now);
                second.GuardianInvitations.Add(another);
                await Assert.ThrowsAsync<DbUpdateException>(() => second.SaveChangesAsync());
            }

            await using (var remove = new CourseManagementDbContext(options))
            {
                remove.Guardians.Remove(await remove.Guardians.SingleAsync());
                await remove.SaveChangesAsync();
            }
            await using (var verify = new CourseManagementDbContext(options))
                Assert.Empty(await verify.GuardianInvitations.ToListAsync());
        }
        finally
        {
            await postgres.DisposeAsync();
        }
    }
}
