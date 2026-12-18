using CourseManagement.API;
using CourseManagement.Domain;
using CourseManagement.Infrastructure;
using EduPlatform.Shared.Contracts.Events.CourseManagement;
using MassTransit;
using MassTransit.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Shared.IntegrationTests.Fixtures;

namespace CourseManagement.IntegrationTests;

/// <summary>Written announcements by e-mail (MaxKampüs veli planı, Aşama 1, 18.12.2026) against PostgreSQL.</summary>
public sealed class CourseAnnouncementPostgresTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 18, 9, 0, 0, TimeSpan.Zero);

    private sealed record Seed(Workspace Workspace, Guid OwnerId, Guid TeacherId, Guid OtherTeacherId, Course Course,
        CourseGroup Group, CourseGroup OtherGroup, StudentRecord WithOwnAddress, StudentRecord Sibling, StudentRecord NoAddress,
        StudentRecord Muted, StudentRecord InOtherGroup, StudentRecord WithoutGroup);

    [Fact]
    public async Task The_owner_writes_to_any_target_and_a_teacher_only_to_their_own_groups_and_students()
    {
        await using var postgres = await StartAsync();
        await using var db = postgres.Context();
        var seed = await SeedAsync(postgres);
        var owner = new CourseAnnouncementEndpoints.AnnouncementActor(seed.OwnerId, true);
        var teacher = new CourseAnnouncementEndpoints.AnnouncementActor(seed.TeacherId, false);
        var workspaceId = seed.Workspace.Id;
        Guid[] group = [seed.WithOwnAddress.Id, seed.Sibling.Id, seed.NoAddress.Id, seed.Muted.Id];

        Assert.Equal(6, (await Students(db, workspaceId, owner, CourseAnnouncementTarget.Workspace, null))!.Count);
        Assert.Equivalent(group.Append(seed.InOtherGroup.Id),
            await Students(db, workspaceId, owner, CourseAnnouncementTarget.Course, seed.Course.Id));
        Assert.Equivalent(group, await Students(db, workspaceId, owner, CourseAnnouncementTarget.Group, seed.Group.Id));
        Assert.Equivalent(new[] { seed.WithoutGroup.Id },
            await Students(db, workspaceId, owner, CourseAnnouncementTarget.Student, seed.WithoutGroup.Id));

        Assert.Equivalent(group, await Students(db, workspaceId, teacher, CourseAnnouncementTarget.Group, seed.Group.Id));
        Assert.Equivalent(new[] { seed.Sibling.Id },
            await Students(db, workspaceId, teacher, CourseAnnouncementTarget.Student, seed.Sibling.Id));
        Assert.Null(await Students(db, workspaceId, teacher, CourseAnnouncementTarget.Workspace, null));
        Assert.Null(await Students(db, workspaceId, teacher, CourseAnnouncementTarget.Course, seed.Course.Id));
        Assert.Null(await Students(db, workspaceId, teacher, CourseAnnouncementTarget.Group, seed.OtherGroup.Id));
        Assert.Null(await Students(db, workspaceId, teacher, CourseAnnouncementTarget.Student, seed.InOtherGroup.Id));
        Assert.Null(await Students(db, workspaceId, teacher, CourseAnnouncementTarget.Student, seed.WithoutGroup.Id));
        // Another institution's group is not found, even for an owner.
        Assert.Null(await Students(db, Guid.NewGuid(), owner, CourseAnnouncementTarget.Group, seed.Group.Id));
    }

    [Fact]
    public async Task The_preview_counts_students_and_addresses_without_showing_them()
    {
        await using var postgres = await StartAsync();
        await using var db = postgres.Context();
        var seed = await SeedAsync(postgres);
        Guid[] group = [seed.WithOwnAddress.Id, seed.Sibling.Id, seed.NoAddress.Id, seed.Muted.Id];

        var both = await CourseAnnouncementEndpoints.AudienceAsync(db, seed.Workspace.Id, group, CourseEmailAudience.Both, default);
        var students = await CourseAnnouncementEndpoints.AudienceAsync(db, seed.Workspace.Id, group, CourseEmailAudience.Student, default);

        Assert.Equal(new AnnouncementAudienceView(4, 2, 1, 1, 2, true, CourseAnnouncementEndpoints.AnnouncementsPerDay), both);
        Assert.Equal(new AnnouncementAudienceView(4, 1, 2, 1, 1, true, CourseAnnouncementEndpoints.AnnouncementsPerDay), students);
    }

    [Fact]
    public async Task Each_address_reads_the_announcement_once_and_students_without_one_are_recorded()
    {
        await using var postgres = await StartAsync();
        var seed = await SeedAsync(postgres);
        Guid[] group = [seed.WithOwnAddress.Id, seed.Sibling.Id, seed.NoAddress.Id, seed.Muted.Id];
        var announcement = CourseAnnouncement.Create(Guid.NewGuid(), seed.Workspace.Id, seed.TeacherId, "Veli toplantısı",
            "Cuma 18:00'de kurumdayız.\nLütfen gelin.\n\nTeşekkürler.", CourseAnnouncementTarget.Group, seed.Group.Id,
            CourseEmailAudience.Both, group.Length, Now);
        await using (var db = postgres.Context())
        {
            db.Announcements.Add(announcement);
            foreach (var studentId in group)
                db.Emails.Add(CourseEmail.Create(seed.Workspace.Id, CourseEmailKind.Announcement, studentId,
                    CourseAnnouncement.EmailKey(announcement.Id, studentId), Now, Now, [announcement.Id]));
            await db.SaveChangesAsync();
        }

        await using var provider = new ServiceCollection().AddMassTransitTestHarness().BuildServiceProvider(true);
        var harness = provider.GetRequiredService<ITestHarness>();
        await harness.Start();
        try
        {
            await using (var db = postgres.Context())
                await CourseEmailSender.SendDueAsync(db, harness.Bus, new CourseEmailOptions(), Now.AddMinutes(1), default);

            var published = harness.Published.Select<CourseManagementEmailRequestedV1>().Select(item => item.Context.Message).ToArray();
            Assert.Equivalent(new[] { "ogrenci@ornek.test", "veli@ornek.test" }, published.Select(item => item.RecipientEmail).ToArray());
            Assert.All(published, message =>
            {
                Assert.Equal("Veli toplantısı", message.Subject);
                Assert.Equal("Veli toplantısı", message.Title);
                Assert.Equal(["Cuma 18:00'de kurumdayız.\nLütfen gelin.", "Teşekkürler."], message.Paragraphs);
                Assert.Null(message.InstitutionNote);
                Assert.Contains("/public/email/unsubscribe", message.UnsubscribeUrl);
            });

            await using var check = postgres.Context();
            var emails = await check.Emails.AsNoTracking().ToDictionaryAsync(email => email.StudentId);
            Assert.Equal("Alıcı e-postası yok", emails[seed.NoAddress.Id].SkipReason);
            Assert.Equal("Öğrenci için kapalı", emails[seed.Muted.Id].SkipReason);
            var siblings = new[] { emails[seed.WithOwnAddress.Id], emails[seed.Sibling.Id] };
            Assert.Equal(2, siblings.Sum(email => email.RecipientCount));
            Assert.All(siblings, email => Assert.True(email.Status == CourseEmailStatus.Sent
                || email.SkipReason == "Aynı adrese gönderildi"));
        }
        finally
        {
            await harness.Stop();
        }
    }

    [Fact]
    public async Task An_unsubscribed_address_and_a_workspace_without_consent_receive_nothing()
    {
        await using var postgres = await StartAsync();
        var seed = await SeedAsync(postgres);
        var announcement = CourseAnnouncement.Create(Guid.NewGuid(), seed.Workspace.Id, seed.OwnerId, "Tatil", "Kurum kapalı.",
            CourseAnnouncementTarget.Student, seed.Sibling.Id, CourseEmailAudience.Guardians, 1, Now);
        await using (var db = postgres.Context())
        {
            db.Announcements.Add(announcement);
            db.Emails.Add(CourseEmail.Create(seed.Workspace.Id, CourseEmailKind.Announcement, seed.Sibling.Id,
                CourseAnnouncement.EmailKey(announcement.Id, seed.Sibling.Id), Now, Now, [announcement.Id]));
            db.EmailOptOuts.Add(CourseEmailOptOut.Create(seed.Workspace.Id, "veli@ornek.test", Now));
            await db.SaveChangesAsync();
        }

        await using var provider = new ServiceCollection().AddMassTransitTestHarness().BuildServiceProvider(true);
        var harness = provider.GetRequiredService<ITestHarness>();
        await harness.Start();
        try
        {
            await using (var db = postgres.Context())
                await CourseEmailSender.SendDueAsync(db, harness.Bus, new CourseEmailOptions(), Now.AddMinutes(1), default);

            Assert.Empty(harness.Published.Select<CourseManagementEmailRequestedV1>());
            await using var check = postgres.Context();
            Assert.Equal("Alıcılar e-postalardan çıktı", (await check.Emails.AsNoTracking().SingleAsync()).SkipReason);
        }
        finally
        {
            await harness.Stop();
        }
    }

    private static Task<IReadOnlyList<Guid>?> Students(CourseManagementDbContext db, Guid workspaceId,
        CourseAnnouncementEndpoints.AnnouncementActor actor, CourseAnnouncementTarget target, Guid? targetId) =>
        CourseAnnouncementEndpoints.StudentsAsync(db, workspaceId, actor, target, targetId, default);

    private static async Task<Seed> SeedAsync(MigratedPostgres postgres)
    {
        await using var db = postgres.Context();
        var ownerId = Guid.NewGuid();
        var teacherId = Guid.NewGuid();
        var otherTeacherId = Guid.NewGuid();
        var workspace = Workspace.Create(Guid.NewGuid(), ownerId, "Örnek Kurs", WorkspaceType.Institution);
        var course = Course.Create(Guid.NewGuid(), workspace.Id, "Matematik", "Matematik", Now);
        var group = CourseGroup.Create(Guid.NewGuid(), workspace.Id, course.Id, teacherId, "8-A", Now);
        var otherGroup = CourseGroup.Create(Guid.NewGuid(), workspace.Id, course.Id, otherTeacherId, "8-B", Now);
        var withOwnAddress = StudentRecord.Create(Guid.NewGuid(), workspace.Id, "Ada Yılmaz", "ogrenci@ornek.test", null, Now);
        var sibling = StudentRecord.Create(Guid.NewGuid(), workspace.Id, "Can Yılmaz", null, null, Now);
        var noAddress = StudentRecord.Create(Guid.NewGuid(), workspace.Id, "Deniz Kaya", null, null, Now);
        var muted = StudentRecord.Create(Guid.NewGuid(), workspace.Id, "Ece Demir", null, null, Now);
        muted.SetEmailsMuted(true);
        var inOtherGroup = StudentRecord.Create(Guid.NewGuid(), workspace.Id, "Fatma Ak", null, null, Now);
        var withoutGroup = StudentRecord.Create(Guid.NewGuid(), workspace.Id, "Gül Er", null, null, Now);
        var parent = GuardianContact.Create(Guid.NewGuid(), workspace.Id, "Yılmaz Ailesi", "veli@ornek.test", null, Now);
        var mutedParent = GuardianContact.Create(Guid.NewGuid(), workspace.Id, "Demir Ailesi", "demir@ornek.test", null, Now);
        var settings = WorkspaceEmailSettings.CreateDefault(workspace.Id, Now);
        settings.Update([], 3, true, 3, 9, null, true, ownerId, Now);

        db.AddRange(workspace, course, group, otherGroup, withOwnAddress, sibling, noAddress, muted, inOtherGroup, withoutGroup,
            parent, mutedParent, settings);
        db.Memberships.AddRange(WorkspaceMembership.Create(workspace.Id, teacherId, WorkspaceRole.Teacher),
            WorkspaceMembership.Create(workspace.Id, otherTeacherId, WorkspaceRole.Teacher));
        foreach (var student in new[] { withOwnAddress, sibling, noAddress, muted })
            db.Enrollments.Add(StudentGroupEnrollment.Create(Guid.NewGuid(), workspace.Id, group.Id, student.Id, Now));
        db.Enrollments.Add(StudentGroupEnrollment.Create(Guid.NewGuid(), workspace.Id, otherGroup.Id, inOtherGroup.Id, Now));
        db.StudentGuardianLinks.AddRange(
            StudentGuardianLink.Create(Guid.NewGuid(), workspace.Id, withOwnAddress.Id, parent.Id, GuardianRelationship.Mother, Now),
            StudentGuardianLink.Create(Guid.NewGuid(), workspace.Id, sibling.Id, parent.Id, GuardianRelationship.Mother, Now),
            StudentGuardianLink.Create(Guid.NewGuid(), workspace.Id, muted.Id, mutedParent.Id, GuardianRelationship.Father, Now));
        await db.SaveChangesAsync();
        return new Seed(workspace, ownerId, teacherId, otherTeacherId, course, group, otherGroup, withOwnAddress, sibling, noAddress,
            muted, inOtherGroup, withoutGroup);
    }

    private static async Task<MigratedPostgres> StartAsync()
    {
        var fixture = new PostgresFixture();
        await fixture.InitializeAsync();
        var postgres = new MigratedPostgres(fixture);
        await using var db = postgres.Context();
        await db.Database.MigrateAsync();
        return postgres;
    }

    private sealed class MigratedPostgres(PostgresFixture fixture) : IAsyncDisposable
    {
        public CourseManagementDbContext Context() => new(new DbContextOptionsBuilder<CourseManagementDbContext>()
            .UseNpgsql(fixture.ConnectionString).Options);

        public async ValueTask DisposeAsync() => await fixture.DisposeAsync();
    }
}
