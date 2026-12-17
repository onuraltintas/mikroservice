using System.Net;
using System.Text;
using Coaching.API.Controllers;
using Coaching.Application.Attachments;
using Coaching.Domain.Entities;
using Coaching.Domain.Profiles;
using Coaching.Infrastructure.Attachments;
using Coaching.Infrastructure.Management;
using Coaching.Infrastructure.Privacy;
using EduPlatform.Shared.Contracts.Events.Coaching;
using EduPlatform.Shared.Contracts.Events.Privacy;
using EduPlatform.Shared.Kernel.Exceptions;
using FluentAssertions;
using Identity.Domain.Entities;
using Identity.Domain.Enums;
using Identity.Infrastructure.Persistence;
using Identity.Infrastructure.Services;
using MassTransit;
using MassTransit.Testing;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Notification.Application.Consumers;
using Notification.Application.Interfaces;
using Notification.Application.Services;
using Notification.Infrastructure.ExternalServices;
using Setup = Identity.API.IntegrationTests.CoachingMessagingTests.Setup;

namespace Identity.API.IntegrationTests;

// User decision 17.12.2026: the institution's management and the parents of its students write to each other (one inbox shared
// by the admins), and the institution sends announcements to all of those parents.
public sealed class CoachingInstitutionParentMessagingTests
{
    private static readonly byte[] Pdf = Encoding.ASCII.GetBytes("%PDF-1.4\nduyuru");

    [Fact]
    public async Task TheAdminsShareOneInboxAndTheParentSeesTheInstitutionWithTheWritersName()
    {
        await using var w = await World.CreateAsync();
        var (s, school) = (w.S, w.School);
        var contact = (await s.Messages.ContactsAsync(s.Admin, default, school)).Should().ContainSingle().Subject;
        (contact.UserId, contact.Role, contact.StudentName).Should().Be((w.Parent, "Parent", "Ada Yılmaz"));

        var started = await s.Messages.StartAsync(s.Admin, new(w.Parent, s.Student), default, school);
        (started.Kind, started.OtherName, started.OtherRole, started.CanSend).Should().Be(("InstitutionParent", "Ayşe Yılmaz", "Parent", true));
        await s.Messages.SendAsync(s.Admin, started.Id, new("Toplantı cuma günü.", null), default, school);
        var notice = s.Events.Messages.OfType<CoachingMessageReceivedEvent>().Should().ContainSingle().Subject;
        (notice.RecipientUserId, notice.RecipientRole, notice.SenderName).Should().Be((w.Parent, "Parent", "Kurum yönetimi"));

        var seen = (await s.Messages.ListAsync(w.Parent, 1, 20, default)).Items.Should().ContainSingle().Subject;
        (seen.OtherUserId, seen.OtherName, seen.OtherRole, seen.UnreadCount).Should().Be((school, "Kurum yönetimi", "Institution", 1));
        var opened = (await s.Messages.GetAsync(w.Parent, started.Id, null, default)).Messages.Single();
        (opened.SenderName, opened.Mine).Should().Be(("Kurum Yönetici", false));

        s.Clock.Advance(TimeSpan.FromMinutes(1));
        await s.Messages.SendAsync(w.Parent, started.Id, new("Geleceğim.", null), default);
        var toAdmins = s.Events.Messages.OfType<CoachingInstitutionMessageReceivedEvent>().Should().ContainSingle().Subject;
        (toAdmins.InstitutionId, toAdmins.ConversationId, toAdmins.SenderName).Should().Be((school, started.Id, "Ayşe Yılmaz"));
        (await s.Messages.UnreadCountAsync(w.Colleague, default, school)).Should().Be(1);
        (await s.Messages.ListAsync(w.Colleague, 1, 20, default, school)).Items.Single().UnreadCount.Should().Be(1);

        s.Clock.Advance(TimeSpan.FromMinutes(1));
        var thread = await s.Messages.GetAsync(w.Colleague, started.Id, null, default, school);
        thread.Messages.Select(x => (x.SenderName, x.Mine, x.ReadByOther)).Should().Equal(("Kurum Yönetici", true, true), ("Ayşe Yılmaz", false, false));
        (await s.Messages.UnreadCountAsync(s.Admin, default, school)).Should().Be(0, "the inbox is shared: a colleague read it");
        (await s.Messages.SendAsync(w.Colleague, started.Id, new("Bekliyoruz.", null), default, school)).SenderName.Should().Be("İkinci Yönetici");
        (await s.Messages.GetAsync(w.Parent, started.Id, null, default)).Messages.Select(x => x.Mine).Should().Equal(false, true, false);
    }

    [Fact]
    public async Task AParentStartsWithTheInstitutionOfTheirChildOnly()
    {
        await using var w = await World.CreateAsync(); var s = w.S;
        (await s.Messages.ContactsAsync(w.Parent, default)).Should().Contain(x => x.UserId == w.School && x.Role == "Institution" && x.StudentId == s.Student)
            .And.Contain(x => x.UserId == s.Teacher && x.Role == "Teacher");
        var conversation = await s.Messages.StartAsync(w.Parent, new(w.School, s.Student), default);
        (await s.Messages.StartAsync(s.Admin, new(w.Parent, s.Student), default, w.School)).Id.Should().Be(conversation.Id, "both sides open the same one");

        var stranger = s.Person("Parent", "Başka", "Veli");
        await Forbidden(() => s.Messages.StartAsync(stranger, new(w.School, s.Student), default));
        await Forbidden(() => s.Messages.StartAsync(w.Parent, new(Guid.NewGuid(), s.Student), default));
        await Forbidden(() => s.Messages.StartAsync(s.Admin, new(stranger, s.Student), default, w.School));
        await Forbidden(() => s.Messages.StartAsync(s.Admin, new(s.Student, s.Student), default, w.School));
    }

    [Fact]
    public async Task OnlyTheInstitutionsOwnAdminsReadAndWriteInItsInbox()
    {
        await using var w = await World.CreateAsync(); var s = w.S;
        var conversation = await s.Messages.StartAsync(w.Parent, new(w.School, s.Student), default);
        await s.Messages.SendAsync(w.Parent, conversation.Id, new("Merhaba", null), default);

        var other = Guid.NewGuid(); s.F.Accounts.Institutions.Add(other);
        var otherAdmin = s.Person("InstitutionAdmin", "Diğer", "Yönetici"); s.F.Accounts.Admins[otherAdmin] = new(false, other);
        var platform = s.Person("SystemAdmin", "Site", "Yönetici"); s.F.Accounts.Admins[platform] = new(true, null);
        foreach (var outsider in new[] { otherAdmin, platform, s.Teacher, w.Parent })
        {
            await Forbidden(() => s.Messages.ListAsync(outsider, 1, 20, default, w.School));
            await Forbidden(() => s.Messages.GetAsync(outsider, conversation.Id, null, default, w.School));
            await Forbidden(() => s.Messages.SendAsync(outsider, conversation.Id, new("Ben", null), default, w.School));
        }
        await Assert.ThrowsAsync<KeyNotFoundException>(() => s.Messages.GetAsync(otherAdmin, conversation.Id, null, default, other));
        await Assert.ThrowsAsync<KeyNotFoundException>(() => s.Messages.GetAsync(s.Teacher, conversation.Id, null, default));
        await Assert.ThrowsAsync<KeyNotFoundException>(() => s.Messages.GetAsync(s.Student, conversation.Id, null, default));
        // The review list is about the teachers' conversations.
        (await s.Messages.ListInstitutionAsync(s.Admin, w.School, 1, 20, default)).Items.Should().BeEmpty();
        await Assert.ThrowsAsync<KeyNotFoundException>(() => s.Messages.ReviewAsync(s.Admin, w.School, conversation.Id, "Merak ettim, bakıyorum", default));
    }

    [Fact]
    public async Task ItClosesWhenTheStudentLeaves_AndAnAdminDoesNotAnswerThemself()
    {
        await using var w = await World.CreateAsync(); var s = w.S;
        var conversation = await s.Messages.StartAsync(w.Parent, new(w.School, s.Student), default);
        var file = await s.Messages.UploadAsync(s.Admin, conversation.Id, "duyuru.pdf", "application/pdf", new MemoryStream(Pdf), default, w.School);
        await s.Messages.SendAsync(s.Admin, conversation.Id, new(null, [file.Id]), default, w.School);
        await using (var opened = await s.Messages.OpenAttachmentAsync(w.Parent, conversation.Id, file.Id, default)) opened.FileName.Should().Be("duyuru.pdf");
        await using (var opened = await s.Messages.OpenAttachmentAsync(w.Colleague, conversation.Id, file.Id, default, w.School)) opened.FileName.Should().Be("duyuru.pdf");

        s.F.Accounts.Admins[w.Parent] = new(false, w.School);
        s.F.Accounts.Users[w.Parent] = s.F.Accounts.Users[w.Parent] with { Roles = ["Parent", "InstitutionAdmin"] };
        (await Assert.ThrowsAsync<BusinessRuleException>(() => s.Messages.SendAsync(w.Parent, conversation.Id, new("Kendime", null), default, w.School)))
            .Code.Should().Be("Messaging.Closed");

        (await s.F.Db.CoachingInstitutionMemberships.SingleAsync(x => x.UserId == s.Student)).SetActive(false, s.Admin);
        await s.F.Db.SaveChangesAsync();
        (await s.Messages.ListAsync(w.Parent, 1, 20, default)).Items.Single().CanSend.Should().BeFalse();
        (await Assert.ThrowsAsync<BusinessRuleException>(() => s.Messages.SendAsync(s.Admin, conversation.Id, new("Son", null), default, w.School))).Code.Should().Be("Messaging.Closed");
        (await s.Messages.GetAsync(s.Admin, conversation.Id, null, default, w.School)).Messages.Should().ContainSingle();
        (await s.Messages.ContactsAsync(s.Admin, default, w.School)).Should().BeEmpty();
    }

    [Fact]
    public async Task AnAnnouncementReachesEachParentOnceAndCountsItsReaders()
    {
        await using var w = await World.CreateAsync(); var s = w.S;
        await w.AddStudentAsync("Can", w.Parent);
        var father = s.Person("Parent", "Ali", "Yılmaz"); s.LinkParent(father, s.Student);
        s.LinkParent(s.Person("Parent", "Dışarıdan", "Veli"), s.Person("Student", "Kurumsuz", "Öğrenci"));
        (await w.Announcements.AudienceCountAsync(s.Admin, w.School, default)).Should().Be(2, "a parent of two children counts once");

        var id = Guid.NewGuid();
        var sent = await w.Announcements.PublishAsync(s.Admin, w.School, new(id, " Veli toplantısı ", "Cuma 18.00"), default);
        (sent.Title, sent.RecipientCount, sent.ReadCount, sent.SentByName).Should().Be(("Veli toplantısı", 2, 0, "Kurum Yönetici"));
        (await w.Announcements.PublishAsync(s.Admin, w.School, new(id, "Veli toplantısı", "Cuma 18.00"), default)).Id.Should().Be(id);
        var notice = s.Events.Messages.OfType<CoachingAnnouncementPublishedEvent>().Should().ContainSingle("a repeated request sends nothing").Subject;
        notice.ParentUserIds.Should().BeEquivalentTo([w.Parent, father]);

        (await w.Announcements.ListReceivedAsync(w.Parent, 1, 20, default)).Items.Single().Should()
            .Match<CoachingReceivedAnnouncement>(x => x.IsNew && x.Body == "Cuma 18.00" && x.InstitutionName == "Kurum yönetimi");
        (await w.Announcements.ListReceivedAsync(w.Parent, 1, 20, default)).Items.Single().IsNew.Should().BeFalse();
        (await w.Announcements.ListSentAsync(w.Colleague, w.School, 1, 20, default)).Items.Single().ReadCount.Should().Be(1);

        var late = s.Person("Parent", "Sonradan", "Gelen"); s.LinkParent(late, s.Student);
        (await w.Announcements.ListReceivedAsync(late, 1, 20, default)).Items.Should().BeEmpty();
        await Forbidden(() => w.Announcements.ListReceivedAsync(s.Student, 1, 20, default));
        await Forbidden(() => w.Announcements.PublishAsync(s.Teacher, w.School, new(Guid.NewGuid(), "Başlık", "Metin"), default));
    }

    [Fact]
    public async Task AnAnnouncementNeedsTextAndParents_IsSplitForManyAndExpires()
    {
        await using var w = await World.CreateAsync(); var s = w.S;
        await Assert.ThrowsAsync<ArgumentException>(() => w.Announcements.PublishAsync(s.Admin, w.School, new(Guid.NewGuid(), " ", "Metin"), default));
        await Assert.ThrowsAsync<ArgumentException>(() => w.Announcements.PublishAsync(s.Admin, w.School, new(Guid.NewGuid(), "Başlık", ""), default));
        await Assert.ThrowsAsync<ArgumentException>(() => w.Announcements.PublishAsync(s.Admin, w.School, new(Guid.Empty, "Başlık", "Metin"), default));
        var empty = Guid.NewGuid(); s.F.Accounts.Institutions.Add(empty);
        var emptyAdmin = s.Person("InstitutionAdmin", "Boş", "Kurum"); s.F.Accounts.Admins[emptyAdmin] = new(false, empty);
        (await Assert.ThrowsAsync<ArgumentException>(() => w.Announcements.PublishAsync(emptyAdmin, empty, new(Guid.NewGuid(), "Başlık", "Metin"), default)))
            .Message.Should().Contain("bağlı veli yok");
        s.Events.Messages.Should().BeEmpty();

        for (var i = 0; i < CoachingAnnouncementService.RecipientsPerEvent; i++) s.LinkParent(s.Person("Parent", "Veli", i.ToString()), s.Student);
        await w.Announcements.PublishAsync(s.Admin, w.School, new(Guid.NewGuid(), "Başlık", new string('a', 4000)), default);
        var notices = s.Events.Messages.OfType<CoachingAnnouncementPublishedEvent>().ToArray();
        notices.Select(x => x.ParentUserIds.Length).Should().Equal(CoachingAnnouncementService.RecipientsPerEvent, 1);
        notices.Select(x => x.NoticeId).Should().OnlyHaveUniqueItems();
        notices.Should().OnlyContain(x => x.Excerpt.Length <= 280);

        s.Clock.Advance(TimeSpan.FromDays(CoachingMessagingService.RetentionDays - 1));
        (await w.Announcements.CleanupAsync(default)).Should().Be(0);
        s.Clock.Advance(TimeSpan.FromDays(2));
        (await w.Announcements.CleanupAsync(default)).Should().Be(1);
        (await s.F.Db.Set<CoachingAnnouncementRecipient>().AnyAsync()).Should().BeFalse();
    }

    [Fact]
    public async Task ErasingAnAdminKeepsTheInstitutionsMessages_ErasingAParentRemovesTheirs()
    {
        await using var w = await World.CreateAsync(); var s = w.S;
        var conversation = await s.Messages.StartAsync(s.Admin, new(w.Parent, s.Student), default, w.School);
        var file = await s.Messages.UploadAsync(s.Admin, conversation.Id, "duyuru.pdf", "application/pdf", new MemoryStream(Pdf), default, w.School);
        await s.Messages.SendAsync(s.Admin, conversation.Id, new("Merhaba", [file.Id]), default, w.School);
        await w.Announcements.PublishAsync(s.Admin, w.School, new(Guid.NewGuid(), "Başlık", "Metin"), default);

        await EraseAsync(s, s.Admin);
        s.F.Accounts.Users.Remove(s.Admin);
        var kept = (await s.Messages.GetAsync(w.Parent, conversation.Id, null, default)).Messages.Single();
        (kept.SenderUserId, kept.SenderName, kept.Attachments.Count).Should().Be((w.School, "Kurum yönetimi", 1));
        (await s.F.Db.Set<CoachingMessageAttachment>().SingleAsync()).UploaderUserId.Should().Be(w.School);
        (await s.F.Db.Set<CoachingAnnouncement>().SingleAsync()).SentByUserId.Should().Be(w.School);
        (await s.Messages.GetAsync(w.Colleague, conversation.Id, null, default, w.School)).Messages.Single().Mine.Should().BeTrue();

        await EraseAsync(s, w.Parent);
        (await s.F.Db.Set<CoachingConversation>().AnyAsync()).Should().BeFalse();
        (await s.F.Db.Set<CoachingAnnouncementRecipient>().AnyAsync()).Should().BeFalse();
        (await s.F.Db.Set<CoachingAnnouncement>().AnyAsync()).Should().BeTrue();
    }

    [Fact]
    public async Task AnAdminOfSeveralBranchesLearnsWhichBranchAConversationBelongsTo()
    {
        await using var w = await World.CreateAsync(); var s = w.S;
        var conversation = await s.Messages.StartAsync(w.Parent, new(w.School, s.Student), default);
        var other = Guid.NewGuid(); s.F.Accounts.Institutions.Add(other);
        s.F.Accounts.Admins[s.Admin] = new(false, other) { Institutions = [new(other, "Diğer"), new(w.School, "Merkez")] };
        (await s.Messages.BranchAsync(s.Admin, conversation.Id, default)).Should().Be(new CoachingConversationBranch(w.School, "Kurum yönetimi", false));
        s.F.Accounts.Admins[s.Admin] = new(false, w.School);
        (await s.Messages.BranchAsync(s.Admin, conversation.Id, default)).IsCurrent.Should().BeTrue();

        var stranger = s.Person("InstitutionAdmin", "Diğer", "Yönetici"); s.F.Accounts.Admins[stranger] = new(false, other);
        var platform = s.Person("SystemAdmin", "Site", "Yönetici"); s.F.Accounts.Admins[platform] = new(true, null);
        await Assert.ThrowsAsync<KeyNotFoundException>(() => s.Messages.BranchAsync(stranger, conversation.Id, default));
        await Assert.ThrowsAsync<KeyNotFoundException>(() => s.Messages.BranchAsync(platform, conversation.Id, default));
        await Assert.ThrowsAsync<KeyNotFoundException>(() => s.Messages.BranchAsync(s.Admin, Guid.NewGuid(), default));
        await Forbidden(() => s.Messages.BranchAsync(w.Parent, conversation.Id, default));
    }

    // User decision 17.12.2026: the same text to several parents, each in their own conversation.
    [Fact]
    public async Task ATeacherWritesToSeveralParentsOnceEachInTheirOwnConversation()
    {
        await using var w = await World.CreateAsync(); var s = w.S;
        var father = s.Person("Parent", "Ali", "Yılmaz"); s.LinkParent(father, s.Student);
        var sibling = s.Person("Student", "Can", "Yılmaz"); s.LinkParent(w.Parent, sibling);
        s.F.Db.CoachingTeacherStudentAssignments.Add(CoachingTeacherStudentAssignment.Create(s.Teacher, sibling, w.School, null, s.Teacher));
        await s.F.Db.SaveChangesAsync();
        var stranger = s.Person("Parent", "Başka", "Veli"); s.LinkParent(stranger, s.Person("Student", "Yabancı", "Öğrenci"));
        var earlier = await s.Messages.StartAsync(w.Parent, new(s.Teacher, s.Student), default);
        await s.Messages.SendAsync(s.Teacher, earlier.Id, new("Eski mesaj", null), default);
        s.Events.Messages.Clear();

        var request = new CoachingBulkMessageSend(Guid.NewGuid(), " Cuma toplantımız var. ",
            [new(w.Parent, s.Student), new(w.Parent, sibling), new(father, s.Student), new(stranger, s.Student)]);
        (await s.Messages.SendToParentsAsync(s.Teacher, request, default)).Should().Be(new CoachingBulkMessageResult(2, 1));
        (await s.Messages.SendToParentsAsync(s.Teacher, request, default)).Should().Be(new CoachingBulkMessageResult(2, 1), "a repeated request sends nothing new");

        var sent = await s.F.Db.Set<CoachingMessage>().Where(x => x.Body == "Cuma toplantımız var.").ToListAsync();
        sent.Should().HaveCount(2).And.Contain(x => x.ConversationId == earlier.Id);
        s.Events.Messages.OfType<CoachingMessageReceivedEvent>().Should().ContainSingle("the other parent still has an unread message").Which.RecipientUserId.Should().Be(father);
        var item = (await s.Messages.ListAsync(father, 1, 20, default)).Items.Single();
        (item.Kind, item.OtherUserId, item.UnreadCount, item.CanSend).Should().Be(("TeacherParent", s.Teacher, 1, true));
        (await s.Messages.ListAsync(w.Parent, 1, 20, default)).Items.Single().UnreadCount.Should().Be(2);
    }

    [Fact]
    public async Task TheInstitutionWritesToManyParentsAndTheListIsLimited()
    {
        await using var w = await World.CreateAsync(); var s = w.S;
        for (var i = 0; i < CoachingMessagingService.BulkBatch; i++) s.LinkParent(s.Person("Parent", "Veli", i.ToString()), s.Student);
        var all = (await s.Messages.ContactsAsync(s.Admin, default, w.School)).Select(x => new CoachingBulkRecipient(x.UserId, x.StudentId)).ToArray();
        (await s.Messages.SendToParentsAsync(s.Admin, new(Guid.NewGuid(), "Merhaba", all), default, w.School)).SentCount.Should().Be(CoachingMessagingService.BulkBatch + 1);
        (await s.F.Db.Set<CoachingConversation>().CountAsync(x => x.Kind == CoachingConversationKind.InstitutionParent && x.InstitutionId == w.School && x.MessageCount == 1)).Should().Be(all.Length);
        s.Events.Messages.OfType<CoachingMessageReceivedEvent>().Should().HaveCount(all.Length).And.OnlyContain(x => x.SenderName == "Kurum yönetimi");

        Task Send(Guid actor, string? body, CoachingBulkRecipient[] to, Guid? school = null) => s.Messages.SendToParentsAsync(actor, new(Guid.NewGuid(), body, to), default, school);
        await Assert.ThrowsAsync<ArgumentException>(() => Send(s.Admin, " ", all, w.School));
        await Assert.ThrowsAsync<ArgumentException>(() => Send(s.Admin, "Merhaba", [], w.School));
        await Assert.ThrowsAsync<ArgumentException>(() => Send(s.Admin, "Merhaba", [new(s.Student, s.Student)], w.School));
        await Assert.ThrowsAsync<ArgumentException>(() => Send(s.Admin, "Merhaba", Enumerable.Range(0, CoachingMessagingService.MaxBulkRecipients + 1)
            .Select(_ => new CoachingBulkRecipient(Guid.NewGuid(), s.Student)).ToArray(), w.School));
        await Forbidden(() => Send(w.Parent, "Merhaba", all));
        await Forbidden(() => Send(s.Student, "Merhaba", all));
        await Forbidden(() => Send(s.Teacher, "Merhaba", all, w.School));
    }

    [Fact]
    public void TheInboxAndTheAnnouncementsAreForInstitutionAdmins()
    {
        foreach (var controller in new[] { typeof(CoachingInstitutionParentMessagesController), typeof(CoachingInstitutionAnnouncementsController) })
            controller.GetCustomAttributes(typeof(AuthorizeAttribute), true).Cast<AuthorizeAttribute>().Should().ContainSingle(x => x.Roles == "InstitutionAdmin,InstitutionOwner");
        typeof(CoachingParentAnnouncementsController).GetCustomAttributes(typeof(AuthorizeAttribute), true).Cast<AuthorizeAttribute>().Should().ContainSingle(x => x.Roles == "Parent");
        foreach (var write in new[] { typeof(CoachingInstitutionParentMessagesController).GetMethod("Send")!, typeof(CoachingInstitutionParentMessagesController).GetMethod("Upload")!,
            typeof(CoachingInstitutionAnnouncementsController).GetMethod("Publish")! })
            write.GetCustomAttributes(typeof(EnableRateLimitingAttribute), true).Should().ContainSingle();
    }

    [Fact]
    public async Task IdentityNamesOnlyTheActiveCoachingAdminsOfTheInstitution()
    {
        await using var db = new IdentityDbContext(new DbContextOptionsBuilder<IdentityDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        var role = Role.Create("InstitutionAdmin", "Kurum yöneticisi"); var teacherRole = Role.Create("Teacher", "Öğretmen");
        var school = Institution.Create("Merkez", InstitutionType.PrivateCourse); var other = Institution.Create("Diğer", InstitutionType.PrivateCourse);
        User Admin(string name, Institution at, Role its, PlatformProduct product = PlatformProduct.Coaching, bool access = true, bool active = true)
        {
            var user = User.Create(Guid.NewGuid(), $"{name}@example.test", name, "Yönetici");
            if (access) user.GrantProductAccess(product, UserProductAccessSource.SelfRegistration, null, DateTimeOffset.UtcNow);
            user.AddRole(new Identity.Domain.Entities.UserRole(user.Id, its.Id, product));
            var link = InstitutionAdmin.Create(user.Id, at.Id, InstitutionAdminRole.Admin, product); if (!active) link.Deactivate();
            db.AddRange(user, link); return user;
        }
        db.AddRange(role, teacherRole, school, other);
        var expected = new[] { Admin("bir", school, role).Id, Admin("iki", school, role).Id };
        Admin("baska", other, role); Admin("rolsuz", school, teacherRole); Admin("hizli", school, role, PlatformProduct.SpeedReading);
        Admin("erisimsiz", school, role, access: false); Admin("ayrilan", school, role, active: false);
        await db.SaveChangesAsync();

        (await new CoachingInstitutionAdministrators(db).GetAsync(school.Id, default)).Should().BeEquivalentTo(expected);
        school.Deactivate(); await db.SaveChangesAsync();
        (await new CoachingInstitutionAdministrators(db).GetAsync(school.Id, default)).Should().BeEmpty();
    }

    [Fact]
    public async Task TheNoticesReachTheAdminsAndTheParents()
    {
        Guid school = Guid.NewGuid(), conversation = Guid.NewGuid(), notice = Guid.NewGuid(), parent = Guid.NewGuid(), announcement = Guid.NewGuid();
        var dispatcher = new Dispatcher(); var admins = new Administrators(school);
        await using var provider = new ServiceCollection()
            .AddSingleton<ICoachingNotificationDispatcher>(dispatcher).AddSingleton<ICoachingInstitutionAdministrators>(admins)
            .AddMassTransitTestHarness(x =>
            {
                x.UseSuiteTimeouts(); x.AddConsumer<CoachingInstitutionMessageReceivedConsumer>(); x.AddConsumer<CoachingAnnouncementPublishedConsumer>();
                x.UsingInMemory((context, bus) => bus.ConfigureEndpoints(context));
            }).BuildServiceProvider();
        var harness = provider.GetRequiredService<ITestHarness>(); await harness.Start();

        await harness.Bus.Publish(new CoachingInstitutionMessageReceivedEvent(notice, conversation, school, "Ayşe Yılmaz", false));
        (await harness.Consumed.Any<CoachingInstitutionMessageReceivedEvent>(x => x.Exception is null)).Should().BeTrue();
        dispatcher.Sent.Should().ContainSingle().Which.Should().Be((notice, admins.Admin, "Veliden mesaj: Ayşe Yılmaz", "Ayşe Yılmaz kurumunuza mesaj gönderdi.",
            "CoachingInstitutionMessage", conversation.ToString()));
        dispatcher.Sent.Clear();
        await harness.Bus.Publish(new CoachingAnnouncementPublishedEvent(notice, announcement, "Merkez", "Toplantı", "Cuma 18.00", [parent]));
        (await harness.Consumed.Any<CoachingAnnouncementPublishedEvent>(x => x.Exception is null)).Should().BeTrue();
        dispatcher.Sent.Should().ContainSingle().Which.Should().Be((notice, parent, "Duyuru: Toplantı", "Merkez: Cuma 18.00", "ParentAnnouncement", announcement.ToString()));

        NotificationCategories.ForType("CoachingInstitutionMessage")!.Key.Should().Be("Messages");
        NotificationCategories.ForType("ParentAnnouncement").Should().Match<NotificationCategories.Category>(x => x.ParentOnly && !x.EmailByDefault);
    }

    [Fact]
    public async Task TheAdministratorLookupFailsLoudlyWhenIdentityCannotAnswer()
    {
        var admin = Guid.NewGuid();
        (await Client(HttpStatusCode.OK, $$"""{"userIds":["{{admin}}"]}""").GetAsync(Guid.NewGuid(), default)).Should().Equal(admin);
        await FluentActions.Awaiting(() => Client(HttpStatusCode.NotFound, "").GetAsync(Guid.NewGuid(), default)).Should().ThrowAsync<RecipientDirectoryUnavailableException>();
    }

    private static IdentityCoachingInstitutionAdministrators Client(HttpStatusCode status, string body) => new(new HttpClient(new Answer(status, body)),
        new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Services:IdentityService"] = "http://identity.test", ["INTERNAL_SERVICE_API_KEY"] = "test-key" }).Build());

    private sealed class Answer(HttpStatusCode status, string body) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            Task.FromResult(new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") });
    }

    private sealed class Dispatcher : ICoachingNotificationDispatcher
    {
        public List<(Guid Event, Guid Recipient, string Title, string Message, string Type, string? Related)> Sent { get; } = [];
        public Task SendAsync(Guid eventMessageId, IReadOnlyCollection<Guid> recipientIds, string title, string message, string type, string? relatedEntityId,
            CancellationToken cancellationToken = default)
        { Sent.AddRange(recipientIds.Select(x => (eventMessageId, x, title, message, type, relatedEntityId))); return Task.CompletedTask; }
    }

    private sealed class Administrators(Guid school) : ICoachingInstitutionAdministrators
    {
        public Guid Admin { get; } = Guid.NewGuid();
        public Task<IReadOnlyList<Guid>> GetAsync(Guid institutionId, CancellationToken ct) => Task.FromResult<IReadOnlyList<Guid>>(institutionId == school ? [Admin] : []);
    }

    private static async Task Forbidden(Func<Task> action) =>
        (await Assert.ThrowsAsync<BusinessRuleException>(action)).Code.Should().Be("Authorization.Forbidden");

    private static async Task EraseAsync(Setup s, Guid subject)
    {
        var id = Guid.NewGuid();
        var request = new PersonalDataErasureExecutionRequestedV1(id, id, subject, DateTime.UtcNow, PersonalDataScope.Coaching);
        await new CoachingErasureAssessmentService(s.F.Db, TimeProvider.System).AssessAsync(new(id, id, subject, request.AuthorizedAt, DryRun: true, request.Scope), default);
        await new CoachingErasureExecutionService(s.F.Db, new LocalAssignmentAttachmentStorage(Options.Create(new AssignmentAttachmentOptions { RootPath = s.Root })), TimeProvider.System)
            .ExecuteAsync(request, default);
    }

    private sealed class World(Setup setup) : IAsyncDisposable
    {
        public Setup S => setup;
        public Guid School => setup.Institution!.Value;
        public Guid Parent, Colleague;
        public CoachingAnnouncementService Announcements => new(setup.F.Db, setup.F.Accounts, setup.ParentLinks, setup.F.Store, setup.Clock, setup.Events);

        public static async Task<World> CreateAsync()
        {
            var w = new World(await Setup.CreateAsync(institution: true)); var s = w.S;
            w.Parent = s.Person("Parent", "Ayşe", "Yılmaz"); s.LinkParent(w.Parent, s.Student);
            w.Colleague = s.Person("InstitutionAdmin", "İkinci", "Yönetici"); s.F.Accounts.Admins[w.Colleague] = new(false, w.School);
            s.F.Db.Add(CoachingInstitutionMembership.Create(w.School, s.Student, CoachingMemberRole.Student, s.Admin));
            await s.F.Db.SaveChangesAsync();
            return w;
        }

        public async Task AddStudentAsync(string name, Guid parent)
        {
            var student = setup.Person("Student", name, "Yılmaz"); setup.LinkParent(parent, student);
            setup.F.Db.Add(CoachingInstitutionMembership.Create(School, student, CoachingMemberRole.Student, setup.Admin));
            await setup.F.Db.SaveChangesAsync();
        }

        public ValueTask DisposeAsync() => setup.DisposeAsync();
    }
}
