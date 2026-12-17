using System.Text;
using Coaching.Application.Attachments;
using Coaching.Application.Interfaces;
using Coaching.Application.Profiles;
using Coaching.Domain.Entities;
using Coaching.Domain.Profiles;
using Coaching.Infrastructure.Attachments;
using Coaching.Infrastructure.Management;
using Coaching.Infrastructure.Privacy;
using Coaching.Infrastructure.Profiles;
using Coaching.Infrastructure.Repositories;
using EduPlatform.Shared.Contracts.Coaching;
using EduPlatform.Shared.Contracts.Events.Privacy;
using EduPlatform.Shared.Kernel.Exceptions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Coaching.Curriculum.IntegrationTests;

// Roadmap O3: the messaging queries (last message per conversation, unread counts, institution list, retention and erasure)
// run on PostgreSQL with the migration's constraints.
public sealed class CoachingMessagingPostgresTests
{
    [CoachingPostgres.LocalPostgresFact]
    public async Task MessagingRunsOnPostgresWithItsConstraints()
    {
        await using var f = await CoachingPostgres.Pg.Create();
        var root = Path.Combine(Path.GetTempPath(), "coaching-messages-pg-" + Guid.NewGuid().ToString("N"));
        try
        {
            var institution = Guid.NewGuid();
            var accounts = new Accounts(institution);
            var teacher = accounts.Add("Teacher", "Can"); var student = accounts.Add("Student", "Ada"); var parent = accounts.Add("Parent", "Ayşe");
            var admin = accounts.Add("InstitutionAdmin", "Kurum");
            accounts.Representatives.Add((parent, student));
            var parents = new Parents([new(parent, "Ayşe Test", student, "Ada Test", "Mother")]);
            var store = new CoachingProfileStore(f.Db, accounts);
            await store.ProvisionAsync(teacher, "Teacher", default); await store.ProvisionAsync(student, "Student", default, new DateOnly(2010, 5, 1));
            f.Db.CoachingTeacherStudentAssignments.Add(CoachingTeacherStudentAssignment.Create(teacher, student, institution, null, teacher));
            await f.Db.SaveChangesAsync();
            var clock = new Clock();
            CoachingMessagingService Service() => new(f.Db, accounts, parents, new CoachingProfileStore(f.Db, accounts),
                new LocalAssignmentAttachmentStorage(Options.Create(new AssignmentAttachmentOptions { RootPath = root })), new DevelopmentAttachmentScanner(), clock);

            var withStudent = await Service().StartAsync(student, new(teacher, student), default);
            await Service().SendAsync(student, withStudent.Id, new("Birinci", null), default);
            clock.Advance(TimeSpan.FromMinutes(1));
            await Service().SendAsync(student, withStudent.Id, new("İkinci", null), default);
            var withParent = await Service().StartAsync(parent, new(teacher, student), default);
            await Service().SendAsync(parent, withParent.Id, new("Veliden", null), default);
            f.Db.ChangeTracker.Clear();

            var list = await Service().ListAsync(teacher, 1, 20, default);
            Assert.Equal(2, list.TotalCount);
            var studentItem = list.Items.Single(x => x.Id == withStudent.Id);
            Assert.Equal((2, "İkinci", true), (studentItem.UnreadCount, studentItem.LastMessagePreview, studentItem.CanSend));
            Assert.True(list.Items.Single(x => x.Id == withParent.Id).CanSend);
            Assert.Equal(2, await Service().UnreadCountAsync(teacher, default));
            Assert.Equal(2, (await Service().ContactsAsync(teacher, default)).Count); // the student and the parent

            Assert.Equal(["Birinci", "İkinci"], (await Service().GetAsync(teacher, withStudent.Id, null, default)).Messages.Select(x => x.Body));
            Assert.Equal(1, await Service().UnreadCountAsync(teacher, default));
            var file = await Service().UploadAsync(teacher, withStudent.Id, "cevap.pdf", "application/pdf", new MemoryStream(Encoding.ASCII.GetBytes("%PDF-1.4 cevap")), default);
            await Service().SendAsync(teacher, withStudent.Id, new(null, [file.Id]), default);
            f.Db.ChangeTracker.Clear();
            var studentView = await Service().GetAsync(student, withStudent.Id, null, default);
            Assert.Equal(["Birinci", "İkinci", ""], studentView.Messages.Select(x => x.Body));
            Assert.All(studentView.Messages.Take(2), x => Assert.True(x.ReadByOther));
            Assert.Equal("cevap.pdf", studentView.Messages[2].Attachments.Single().FileName);

            var institutionList = await Service().ListInstitutionAsync(admin, institution, 1, 20, default);
            Assert.Equal(2, institutionList.TotalCount);
            await Service().ReviewAsync(admin, institution, withStudent.Id, "Velinin talebiyle inceleme", default);
            f.Db.ChangeTracker.Clear();
            Assert.NotNull((await Service().ListInstitutionAsync(admin, institution, 1, 20, default)).Items.Single(x => x.Id == withStudent.Id).LastReviewedAt);
            await using (var opened = await Service().OpenAttachmentAsync(admin, withStudent.Id, file.Id, default)) Assert.Equal("cevap.pdf", opened.FileName);

            var export = await new CoachingDataExportRepository(f.Db).ExportStudentDataAsync(student, DateTimeOffset.UtcNow, default);
            Assert.Equal(3, Assert.Single(export.Conversations!).Messages.Count);

            await Assert.ThrowsAsync<DbUpdateException>(async () =>
            {
                f.Db.Add(CoachingConversation.Create(teacher, student, student, CoachingConversationKind.TeacherStudent, institution, DateTime.UtcNow));
                await f.Db.SaveChangesAsync();
            });
            f.Db.ChangeTracker.Clear();

            var requestId = Guid.NewGuid();
            var request = new PersonalDataErasureExecutionRequestedV1(requestId, requestId, student, DateTime.UtcNow, PersonalDataScope.Coaching);
            await new CoachingErasureAssessmentService(f.Db, TimeProvider.System).AssessAsync(new(request.EventId, request.RequestId, student, request.AuthorizedAt, DryRun: true, request.Scope), default);
            await new CoachingErasureExecutionService(f.Db, new LocalAssignmentAttachmentStorage(Options.Create(new AssignmentAttachmentOptions { RootPath = root })), TimeProvider.System)
                .ExecuteAsync(request, default);
            f.Db.ChangeTracker.Clear();
            // Coaching audit K1: the teacher–parent conversation about the erased student goes with the student.
            Assert.Empty(await f.Db.Set<CoachingConversation>().Where(x => x.Id == withParent.Id).ToListAsync());
            Assert.Empty(await f.Db.Set<CoachingConversation>().ToListAsync());
            Assert.False(Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories).Any());

            clock.Advance(TimeSpan.FromDays(CoachingMessagingService.RetentionDays + 1));
            Assert.Equal(0, await Service().CleanupAsync(default));
            Assert.False(await f.Db.Set<CoachingMessage>().AnyAsync());
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }

    // V6a (user decision 01.11.2026): messaging is not a Coaching progress read. A parent whose child hid Coaching progress
    // (Identity's authorize-read says no) keeps the TeacherParent conversation while the representative link is valid; once
    // the link is revoked the parent can neither start nor send.
    [CoachingPostgres.LocalPostgresFact]
    public async Task AParentKeepsMessagingTheTeacherWhileCoachingIsHiddenButNotAfterTheLinkIsRevoked()
    {
        await using var f = await CoachingPostgres.Pg.Create();
        var root = Path.Combine(Path.GetTempPath(), "coaching-messages-pg-" + Guid.NewGuid().ToString("N"));
        try
        {
            var institution = Guid.NewGuid();
            var accounts = new Accounts(institution);
            var teacher = accounts.Add("Teacher", "Can"); var student = accounts.Add("Student", "Ada"); var parent = accounts.Add("Parent", "Ayşe");
            accounts.Representatives.Add((parent, student));
            var links = new List<CoachingParentLink> { new(parent, "Ayşe Test", student, "Ada Test", "Mother") };
            var store = new CoachingProfileStore(f.Db, accounts);
            await store.ProvisionAsync(teacher, "Teacher", default); await store.ProvisionAsync(student, "Student", default, new DateOnly(2010, 5, 1));
            f.Db.CoachingTeacherStudentAssignments.Add(CoachingTeacherStudentAssignment.Create(teacher, student, institution, null, teacher));
            await f.Db.SaveChangesAsync();
            CoachingMessagingService Service() => new(f.Db, accounts, new Parents(links), new CoachingProfileStore(f.Db, accounts),
                new LocalAssignmentAttachmentStorage(Options.Create(new AssignmentAttachmentOptions { RootPath = root })), new DevelopmentAttachmentScanner(), new Clock());

            Assert.Null(await accounts.AuthorizeParentReadAsync(parent, student, default)); // Coaching hidden: authorize-read 403
            Assert.Contains(await Service().ContactsAsync(parent, default), x => x.UserId == teacher && x.StudentId == student);
            var conversation = await Service().StartAsync(parent, new(teacher, student), default);
            Assert.Equal("TeacherParent", conversation.Kind);
            await Service().SendAsync(parent, conversation.Id, new("Merhaba hocam", null), default);
            f.Db.ChangeTracker.Clear();
            Assert.Equal(["Merhaba hocam"], (await Service().GetAsync(parent, conversation.Id, null, default)).Messages.Select(x => x.Body));
            Assert.True((await Service().ListAsync(parent, 1, 20, default)).Items.Single().CanSend);
            Assert.Equal(1, accounts.ParentReadCalls); // only the check above: messaging never asks authorize-read

            accounts.Representatives.Remove((parent, student)); links.Clear(); // the link is revoked
            f.Db.ChangeTracker.Clear();
            var closed = await Assert.ThrowsAsync<BusinessRuleException>(() => Service().SendAsync(parent, conversation.Id, new("Bir şey daha", null), default));
            Assert.Equal("Messaging.Closed", closed.Code);
            var forbidden = await Assert.ThrowsAsync<BusinessRuleException>(() => Service().StartAsync(parent, new(teacher, student), default));
            Assert.Equal("Authorization.Forbidden", forbidden.Code);
            Assert.False((await Service().ListAsync(parent, 1, 20, default)).Items.Single().CanSend);
            Assert.DoesNotContain(await Service().ContactsAsync(parent, default), x => x.UserId == teacher);
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }

    // User decision 17.12.2026: the institution's inbox with the parents and its announcements, on the real constraints.
    [CoachingPostgres.LocalPostgresFact]
    public async Task TheInstitutionWritesToParentsAndAnnouncesOnPostgres()
    {
        await using var f = await CoachingPostgres.Pg.Create();
        var root = Path.Combine(Path.GetTempPath(), "coaching-messages-pg-" + Guid.NewGuid().ToString("N"));
        try
        {
            var institution = Guid.NewGuid();
            var accounts = new Accounts(institution);
            var student = accounts.Add("Student", "Ada"); var parent = accounts.Add("Parent", "Ayşe");
            var admin = accounts.Add("InstitutionAdmin", "Kurum"); var colleague = accounts.Add("InstitutionAdmin", "İkinci");
            accounts.Representatives.Add((parent, student));
            var parents = new Parents([new(parent, "Ayşe Test", student, "Ada Test", "Mother")]);
            var store = new CoachingProfileStore(f.Db, accounts);
            await store.ProvisionAsync(student, "Student", default, new DateOnly(2010, 5, 1));
            f.Db.Add(CoachingInstitutionMembership.Create(institution, student, CoachingMemberRole.Student, admin));
            await f.Db.SaveChangesAsync();
            var clock = new Clock();
            var storage = new LocalAssignmentAttachmentStorage(Options.Create(new AssignmentAttachmentOptions { RootPath = root }));
            CoachingMessagingService Messages() => new(f.Db, accounts, parents, new CoachingProfileStore(f.Db, accounts), storage, new DevelopmentAttachmentScanner(), clock);
            CoachingAnnouncementService Announcements() => new(f.Db, accounts, parents, new CoachingProfileStore(f.Db, accounts), clock);

            Assert.Equal(parent, Assert.Single(await Messages().ContactsAsync(admin, default, institution)).UserId);
            Assert.Equal(institution, Assert.Single(await Messages().ContactsAsync(parent, default)).UserId);
            var conversation = await Messages().StartAsync(parent, new(institution, student), default);
            await Messages().SendAsync(parent, conversation.Id, new("Merhaba", null), default);
            clock.Advance(TimeSpan.FromMinutes(1));
            f.Db.ChangeTracker.Clear();
            Assert.Equal(1, await Messages().UnreadCountAsync(colleague, default, institution));
            var item = Assert.Single((await Messages().ListAsync(admin, 1, 20, default, institution)).Items);
            Assert.Equal(("InstitutionParent", 1, true), (item.Kind, item.UnreadCount, item.CanSend));
            await Messages().GetAsync(admin, conversation.Id, null, default, institution);
            clock.Advance(TimeSpan.FromMinutes(1));
            await Messages().SendAsync(admin, conversation.Id, new("Buyurun", null), default, institution);
            await Messages().SendAsync(colleague, conversation.Id, new("Ben de buradayım", null), default, institution);
            f.Db.ChangeTracker.Clear();
            Assert.Equal(2, Assert.Single((await Messages().ListAsync(parent, 1, 20, default)).Items).UnreadCount);
            Assert.Equal(["Ayşe Test", "Kurum Test", "İkinci Test"], (await Messages().GetAsync(parent, conversation.Id, null, default)).Messages.Select(x => x.SenderName));
            Assert.Empty((await Messages().ListInstitutionAsync(admin, institution, 1, 20, default)).Items);

            // The same text to several parents: the ids come from the request, a repeat adds nothing, the grade is listed.
            var contact = Assert.Single(await Messages().ContactsAsync(admin, default, institution));
            Assert.NotNull(contact.EducationStatus);
            var bulk = new CoachingBulkMessageSend(Guid.NewGuid(), "Toplu mesaj", [new(parent, student)]);
            clock.Advance(TimeSpan.FromMinutes(1));
            Assert.Equal(new CoachingBulkMessageResult(1, 0), await Messages().SendToParentsAsync(admin, bulk, default, institution));
            Assert.Equal(new CoachingBulkMessageResult(1, 0), await Messages().SendToParentsAsync(admin, bulk, default, institution));
            f.Db.ChangeTracker.Clear();
            Assert.Equal(conversation.Id, (await f.Db.Set<CoachingMessage>().SingleAsync(x => x.Body == "Toplu mesaj")).ConversationId);
            Assert.Equal(4, (await f.Db.Set<CoachingConversation>().AsNoTracking().SingleAsync()).MessageCount);

            // The constraint: the staff side of such a conversation is its institution.
            var violated = await Assert.ThrowsAnyAsync<Exception>(() => f.Db.Database.ExecuteSqlInterpolatedAsync(
                $"UPDATE coaching.coaching_conversations SET \"InstitutionId\" = {Guid.NewGuid()} WHERE \"Id\" = {conversation.Id}"));
            Assert.Contains("ck_coaching_conversation_kind", violated.ToString());

            var id = Guid.NewGuid();
            Assert.Equal(1, (await Announcements().PublishAsync(admin, institution, new(id, "Toplantı", "Cuma 18.00"), default)).RecipientCount);
            f.Db.ChangeTracker.Clear();
            Assert.Equal(id, (await Announcements().PublishAsync(admin, institution, new(id, "Toplantı", "Cuma 18.00"), default)).Id);
            Assert.True(Assert.Single((await Announcements().ListReceivedAsync(parent, 1, 20, default)).Items).IsNew);
            f.Db.ChangeTracker.Clear();
            Assert.Equal(1, Assert.Single((await Announcements().ListSentAsync(admin, institution, 1, 20, default)).Items).ReadCount);

            foreach (var subject in new[] { admin, parent })
            {
                var requestId = Guid.NewGuid();
                var request = new PersonalDataErasureExecutionRequestedV1(requestId, requestId, subject, DateTime.UtcNow, PersonalDataScope.Coaching);
                await new CoachingErasureAssessmentService(f.Db, TimeProvider.System).AssessAsync(new(requestId, requestId, subject, request.AuthorizedAt, DryRun: true, request.Scope), default);
                await new CoachingErasureExecutionService(f.Db, storage, TimeProvider.System).ExecuteAsync(request, default);
                f.Db.ChangeTracker.Clear();
                if (subject == admin)
                    Assert.Equal([parent, institution, colleague, institution], await f.Db.Set<CoachingMessage>().OrderBy(x => x.SentAt).Select(x => x.SenderUserId).ToListAsync());
            }
            Assert.False(await f.Db.Set<CoachingConversation>().AnyAsync());
            Assert.False(await f.Db.Set<CoachingAnnouncementRecipient>().AnyAsync());

            clock.Advance(TimeSpan.FromDays(CoachingMessagingService.RetentionDays + 1));
            Assert.Equal(1, await Announcements().CleanupAsync(default));
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }

    private sealed class Clock : TimeProvider
    {
        private DateTimeOffset now = DateTimeOffset.UtcNow;
        public override DateTimeOffset GetUtcNow() => now;
        public void Advance(TimeSpan by) => now += by;
    }

    private sealed class Accounts(Guid institution) : ICoachingAccountDirectory
    {
        private readonly Dictionary<Guid, CoachingAccount> users = [];
        public HashSet<(Guid Parent, Guid Student)> Representatives { get; } = [];
        public Guid Add(string role, string name)
        {
            var id = Guid.NewGuid(); users[id] = new(id, name, "Test", $"{id:N}@example.test", true, true, [role], null); return id;
        }
        public Task<IReadOnlyList<CoachingAccount>> GetAccountsAsync(IReadOnlyCollection<Guid> ids, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<CoachingAccount>>(ids.Where(users.ContainsKey).Select(x => users[x]).ToArray());
        public Task<CoachingAccount?> FindByEmailAsync(string email, CancellationToken ct) => throw new NotSupportedException();
        public Task<CoachingAdminAccessScope?> AuthorizeAdminAsync(Guid id, CancellationToken ct) =>
            Task.FromResult<CoachingAdminAccessScope?>(users.TryGetValue(id, out var user) && user.HasRole("InstitutionAdmin") ? new(false, institution) : null);
        public Task<bool> IsActiveInstitutionAsync(Guid id, CancellationToken ct) => Task.FromResult(id == institution);
        public Task<CoachingAgreementRepresentativeAuthorization?> AuthorizeRepresentativeAsync(Guid viewer, Guid target, CancellationToken ct) =>
            Task.FromResult(Representatives.Contains((viewer, target)) ? new CoachingAgreementRepresentativeAuthorization(Guid.NewGuid(), "Mother") : null);
        /// <summary>The child hid Coaching progress from the parent: Identity's authorize-read (product Coaching) always says no here.</summary>
        public int ParentReadCalls { get; private set; }
        public Task<CoachingParentReadAuthorization?> AuthorizeParentReadAsync(Guid parentUserId, Guid studentUserId, CancellationToken ct)
        { ParentReadCalls++; return Task.FromResult<CoachingParentReadAuthorization?>(null); }
    }

    private sealed class Parents(IReadOnlyList<CoachingParentLink> links) : ICoachingParentDirectory
    {
        public Task<CoachingParentSummaryRecipientPage> GetWeeklySummaryRecipientsAsync(int pageNumber, int pageSize, CancellationToken ct) => throw new NotSupportedException();
        public Task<IReadOnlyList<CoachingParentLink>> GetParentLinksAsync(IReadOnlyCollection<Guid> studentUserIds, Guid? parentUserId, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<CoachingParentLink>>(links.Where(x => studentUserIds.Contains(x.StudentUserId) || x.ParentUserId == parentUserId).ToArray());
    }
}
