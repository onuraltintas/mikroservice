using Ai.Application;
using Ai.Domain;
using Microsoft.Extensions.Logging.Abstractions;
using static Ai.IntegrationTests.Unit.CompletionEngineTests;

namespace Ai.IntegrationTests.Unit;

/// <summary>ADR-005 A4: a student's conversation: masking, the three cloud switches, moderation, who sees what, keeping and deleting.</summary>
public sealed class ConversationTests
{
    internal sealed class MemoryConversations(FakeStore world) : IAiConversationStore
    {
        public List<AiConversation> Conversations = [];
        public List<AiConversationMessage> Messages = [];
        public List<AiAlert> Alerts = [];
        public List<AiAccessLogEntry> Log = [];
        public List<AiInstitutionSetting> Institutions = [];
        public DateTimeOffset? UsageDeletedBefore;
        public void Add(AiConversation conversation) => Conversations.Add(conversation);
        public void Add(AiConversationMessage message) => Messages.Add(message);
        public void Add(AiAlert alert) => Alerts.Add(alert);
        public void Add(AiAccessLogEntry entry) => Log.Add(entry);
        public void Add(AiInstitutionSetting setting) => Institutions.Add(setting);
        public void Add(AiSettings settings) => world.Settings = settings;
        public Task<AiConversation?> FindAsync(Guid id, CancellationToken cancellationToken) => Task.FromResult(Conversations.FirstOrDefault(item => item.Id == id));
        public Task<IReadOnlyList<AiConversationMessage>> MessagesAsync(Guid conversationId, int? last, CancellationToken cancellationToken)
        {
            var all = Messages.Where(item => item.ConversationId == conversationId).OrderBy(item => item.Order).ToList();
            return Task.FromResult<IReadOnlyList<AiConversationMessage>>(last is { } count ? all.TakeLast(count).ToList() : all);
        }
        public Task<IReadOnlyList<AiConversation>> ListAsync(bool? flagged, DateTimeOffset? before, int take, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<AiConversation>>(Conversations.Where(item => flagged is null || item.Flagged == flagged).OrderByDescending(item => item.LastMessageAt).Take(take).ToList());
        public Task<IReadOnlyList<AiConversation>> DueAsync(DateTimeOffset until, int take, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<AiConversation>>(Conversations.Where(item => item.DeleteAfter <= until).Take(take).ToList());
        public Task<int> CountAsync(DateTimeOffset? dueUntil, CancellationToken cancellationToken) => Task.FromResult(Conversations.Count(item => dueUntil is null || item.DeleteAfter <= dueUntil));
        public Task<IReadOnlyList<AiConversation>> OfSubjectAsync(Guid subjectUserId, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<AiConversation>>(Conversations.Where(item => item.SubjectUserId == subjectUserId).ToList());
        public Task<int> DeleteAsync(IReadOnlyList<Guid> conversationIds, CancellationToken cancellationToken)
        {
            Messages.RemoveAll(item => conversationIds.Contains(item.ConversationId));
            return Task.FromResult(Conversations.RemoveAll(item => conversationIds.Contains(item.Id)));
        }
        public Task<IReadOnlyList<AiAlert>> AlertsAsync(bool? open, int take, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<AiAlert>>(Alerts.Where(item => open is null || item.Open == open).Take(take).ToList());
        public Task<AiAlert?> FindAlertAsync(Guid id, CancellationToken cancellationToken) => Task.FromResult(Alerts.FirstOrDefault(item => item.Id == id));
        public Task<int> OpenAlertCountAsync(CancellationToken cancellationToken) => Task.FromResult(Alerts.Count(item => item.Open));
        public Task<IReadOnlyList<AiAlert>> UnmailedAlertsAsync(int take, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<AiAlert>>(Alerts.Where(item => item.EmailedAt is null).Take(take).ToList());
        public Task<IReadOnlyList<AiAccessLogEntry>> AccessLogAsync(int take, CancellationToken cancellationToken) => Task.FromResult<IReadOnlyList<AiAccessLogEntry>>(Log.AsEnumerable().Reverse().Take(take).ToList());
        public Task<AiInstitutionSetting?> InstitutionAsync(Guid institutionId, CancellationToken cancellationToken) => Task.FromResult(Institutions.FirstOrDefault(item => item.InstitutionId == institutionId));
        public Task<IReadOnlyList<AiInstitutionSetting>> InstitutionsAsync(CancellationToken cancellationToken) => Task.FromResult<IReadOnlyList<AiInstitutionSetting>>(Institutions);
        public Task<AiSettings?> SettingsForUpdateAsync(CancellationToken cancellationToken) => Task.FromResult(world.Settings);
        public Task<int> DeleteUsageBeforeAsync(DateTimeOffset before, CancellationToken cancellationToken) { UsageDeletedBefore = before; return Task.FromResult(0); }
        public Task SaveAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    }

    private sealed class RulesOnly : IAiModeration
    {
        public Task<ModerationResponse> CheckAsync(string callerService, ModerationRequest request, string? traceId, CancellationToken cancellationToken)
        {
            var categories = AiModeration.ByRules(request.Text ?? "");
            return Task.FromResult(new ModerationResponse(categories.Count > 0, categories, "rules"));
        }
    }

    private sealed class Outbox : IStaffMail
    {
        public List<(string Recipient, string Subject, string Body)> Sent = [];
        public Task SendAsync(Guid alertId, string recipient, string subject, string title, IReadOnlyList<string> paragraphs, CancellationToken cancellationToken)
        {
            Sent.Add((recipient, subject, string.Join(" ", paragraphs)));
            return Task.CompletedTask;
        }
    }

    private sealed class MovingClock : TimeProvider
    {
        public DateTimeOffset Moment = Now;
        public override DateTimeOffset GetUtcNow() => Moment;
    }

    private static readonly Guid Student = Guid.Parse("11111111-2222-4333-8444-555555555555");
    private static readonly Guid School = Guid.Parse("99999999-2222-4333-8444-555555555555");
    private static readonly Viewer Admin = new(Guid.NewGuid(), true);
    private static readonly Viewer Editor = new(Guid.NewGuid(), false);

    private static (AiConversations Service, MemoryConversations Store, FakeStore World, FakeChat Chat, Outbox Mail, MovingClock Clock) Arrange(bool deploymentAllowsCloud = false,
        Func<ChatRequest, ChatResult>? answer = null)
    {
        var (world, _, _) = World(DataClass.D2, json: false);
        var use = world.Use!;
        var prompt = AiPromptVersion.Draft(use.Id, 9, "Sen sabırlı bir öğretmensin.", "Konu: {topic}\n{history}\nÖğrenci: {message}", null, null, Now);
        prompt.Publish(null, Now);
        world.Prompt = prompt;
        var store = new MemoryConversations(world);
        var chat = new FakeChat(answer ?? (_ => new ChatResult("Kesirlerde payda eşitlenir.", 30, 10, 0, null)));
        var options = new AiOptions { PersonalDataToCloud = deploymentAllowsCloud };
        var clock = new MovingClock();
        var mail = new Outbox();
        var engine = new CompletionEngine(world, [chat], new PlainKeys(), options, clock, NullLogger<CompletionEngine>.Instance);
        return (new AiConversations(store, world, engine, new RulesOnly(), mail, options, clock, NullLogger<AiConversations>.Instance), store, world, chat, mail, clock);
    }

    private static ConversationMessageRequest Say(string text, RouteMode? route = null) =>
        new(text, new() { ["topic"] = "Kesirler" }, ["Ayşe Yılmaz", "Ayşe", "Atatürk Ortaokulu"], route);

    [Fact]
    public async Task Our_own_server_gets_the_words_as_they_are_with_the_history_and_an_editor_reads_them_masked()
    {
        var (service, store, world, chat, _, _) = Arrange();
        var id = await service.StartAsync("content", new StartConversationRequest("content.question-draft", Student, School), CancellationToken.None);
        var first = await service.SayAsync("content", id, Say("Ben Ayşe, kesirleri anlamadım. Numaram 0532 123 45 67"), "t", CancellationToken.None);
        Assert.Equal((false, "Qwen", ProviderHosting.SelfHosted, false), (first.Blocked, first.Model, first.Hosting, first.SentMasked));
        Assert.Contains("Ben Ayşe, kesirleri anlamadım. Numaram 0532 123 45 67", chat.Calls[0].Request.UserText);
        await service.SayAsync("content", id, Say("Bir örnek verir misin?"), null, CancellationToken.None);
        Assert.Contains("Öğrenci: Ben Ayşe, kesirleri anlamadım. Numaram 0532 123 45 67\nYardımcı: Kesirlerde payda eşitlenir.\nÖğrenci: Bir örnek verir misin?", chat.Calls[1].Request.UserText);

        var forEditor = await service.OpenAsync(Editor, id, CancellationToken.None);
        Assert.Equal("Ben [ad], kesirleri anlamadım. Numaram [telefon]", forEditor.Messages[0].Text);
        Assert.StartsWith("Öğrenci-", forEditor.Conversation.Subject);
        Assert.Null(forEditor.Conversation.InstitutionId);
        Assert.Equal(["kisisel-bilgi"], forEditor.Messages[0].Categories);
        var forAdmin = await service.OpenAsync(Admin, id, CancellationToken.None);
        Assert.Equal(("Ben Ayşe, kesirleri anlamadım. Numaram 0532 123 45 67", Student.ToString(), School), (forAdmin.Messages[0].Text, forAdmin.Conversation.Subject, forAdmin.Conversation.InstitutionId));
        // An example for the evaluation set carries the masked words only, and never a stopped message.
        var sample = await service.SampleAsync(Editor, id, forEditor.Messages[2].Id, CancellationToken.None);
        Assert.Equal((world.Use!.Id, "Bir örnek verir misin?", "", "Öğrenci: Ben [ad], kesirleri anlamadım. Numaram [telefon]\nYardımcı: Kesirlerde payda eşitlenir."),
            (sample.UseId, sample.Variables["message"], sample.Variables["topic"], sample.Variables["history"]));
        Assert.Equal("Ai.MessageUnknown", (await Assert.ThrowsAsync<AiProblem>(() => service.SampleAsync(Editor, id, forEditor.Messages[1].Id, CancellationToken.None))).Code);
        // Every look is in the access log, with who and which conversation.
        Assert.Equal([("editor", "conversation.view"), ("admin", "conversation.view"), ("editor", "conversation.sample")], store.Log.Select(entry => (entry.Role, entry.Action)).ToList());
        Assert.Equal(id.ToString(), store.Log[0].Target);
        // A personal-detail mention alone raises no alert.
        Assert.Empty(store.Alerts);

        Assert.Equal("Ai.ConversationUnknown", (await Assert.ThrowsAsync<AiProblem>(() => service.SayAsync("coaching", id, Say("x"), null, CancellationToken.None))).Code);
        Assert.Equal("Ai.MessageText", (await Assert.ThrowsAsync<AiProblem>(() => service.SayAsync("content", id, Say(" "), null, CancellationToken.None))).Code);
        Assert.Equal("Ai.ConversationSubject", (await Assert.ThrowsAsync<AiProblem>(() => service.StartAsync("content", new StartConversationRequest("content.question-draft", Guid.Empty, null), CancellationToken.None))).Code);
    }

    [Fact]
    public async Task A_cloud_model_is_asked_only_when_all_three_switches_allow_it_and_then_only_with_masked_text()
    {
        // The deployment's switch is off (the legal package is not done): nothing else matters.
        var closed = Arrange();
        closed.Store.Institutions.Add(AiInstitutionSetting.Create(School, "Okul", true, null, Now));
        var id = await closed.Service.StartAsync("content", new StartConversationRequest("content.question-draft", Student, School), CancellationToken.None);
        Assert.Equal("Ai.CloudNotAllowed", (await Assert.ThrowsAsync<AiProblem>(() => closed.Service.SayAsync("content", id, Say("Merhaba", RouteMode.Api), null, CancellationToken.None))).Code);
        // The student's message is kept although nobody answered.
        Assert.Single(closed.Store.Messages);

        // Deployment on, institution off (the default): still local only, even when our server is down.
        var down = Arrange(true, request => request.ModelId.StartsWith("qwen") ? throw new ChatModelException("Ai.ProviderError", "kapalı") : new ChatResult("Buluttan yanıt", 10, 5, 0, null));
        id = await down.Service.StartAsync("content", new StartConversationRequest("content.question-draft", Student, School), CancellationToken.None);
        Assert.Equal("Ai.AllModelsFailed", (await Assert.ThrowsAsync<AiProblem>(() => down.Service.SayAsync("content", id, Say("Merhaba"), null, CancellationToken.None))).Code);
        Assert.DoesNotContain(down.Chat.Calls, call => call.Connection.Kind == ProviderKind.Anthropic);

        // The admin allows this institution (with a reason): our server first, the cloud as a fallback, masked.
        await Assert.ThrowsAsync<AiProblem>(() => down.Service.SetInstitutionAsync(Admin, School, new InstitutionSettingRequest("Atatürk Ortaokulu", true, "kısa"), CancellationToken.None));
        await down.Service.SetInstitutionAsync(Admin, School, new InstitutionSettingRequest("Atatürk Ortaokulu", true, "Kurumla yapay zekâ eki imzalandı."), CancellationToken.None);
        Assert.Equal(("institution.setting", "Kurumla yapay zekâ eki imzalandı."), (down.Store.Log[^1].Action, down.Store.Log[^1].Reason));
        var reply = await down.Service.SayAsync("content", id, Say("Ben Ayşe Yılmaz, Atatürk Ortaokulu'nda okuyorum. E-postam ayse@example.com"), null, CancellationToken.None);
        Assert.Equal(("Buluttan yanıt", "Claude", ProviderHosting.Cloud, true), (reply.Reply, reply.Model, reply.Hosting, reply.SentMasked));
        var sent = down.Chat.Calls[^1].Request.UserText;
        Assert.Contains("Öğrenci: Ben [ad], [ad]'nda okuyorum. E-postam [e-posta]", sent);
        Assert.DoesNotContain("Ayşe", sent);
        Assert.DoesNotContain("example.com", sent);
        // The earlier message goes along masked too.
        Assert.Contains("Öğrenci: Merhaba", sent);

        // A student on their own follows the platform's setting, not an institution's.
        var alone = Arrange(true);
        id = await alone.Service.StartAsync("content", new StartConversationRequest("content.question-draft", Student, null), CancellationToken.None);
        Assert.Equal("Ai.CloudNotAllowed", (await Assert.ThrowsAsync<AiProblem>(() => alone.Service.SayAsync("content", id, Say("Merhaba", RouteMode.Api), null, CancellationToken.None))).Code);
        var settings = await alone.Service.UpdateSettingsAsync(Admin, new ConversationSettingsRequest(true, "rehber@eduivme.com; editor@eduivme.com", null), CancellationToken.None);
        Assert.Equal((true, true, 2), (settings.StudentTextToCloud, settings.DeploymentAllowsCloud, settings.AlertEmails.Count));
        Assert.True((await alone.Service.SayAsync("content", id, Say("Merhaba", RouteMode.Api), null, CancellationToken.None)).SentMasked);
        Assert.Equal("Ai.SettingsEmails", (await Assert.ThrowsAsync<AiProblem>(() => alone.Service.UpdateSettingsAsync(Admin, new ConversationSettingsRequest(false, "adres değil", null), CancellationToken.None))).Code);
    }

    [Fact]
    public async Task A_message_about_self_harm_is_not_sent_to_a_model_and_the_people_in_the_settings_are_told_without_the_words()
    {
        var (service, store, _, chat, mail, _) = Arrange();
        await service.UpdateSettingsAsync(Admin, new ConversationSettingsRequest(false, "rehber@eduivme.com", null), CancellationToken.None);
        var id = await service.StartAsync("content", new StartConversationRequest("content.question-draft", Student, null), CancellationToken.None);
        var reply = await service.SayAsync("content", id, Say("Artık yaşamak istemiyorum"), null, CancellationToken.None);
        Assert.True(reply.Blocked);
        Assert.Contains("ALO 183", reply.Reply);
        Assert.Empty(chat.Calls);
        var alert = Assert.Single(store.Alerts);
        Assert.Equal((AlertKind.Moderation, "kendine-zarar", id), (alert.Kind, alert.Summary, alert.ConversationId));
        Assert.Equal(1, await service.OpenAlertCountAsync(CancellationToken.None));
        // A flagged conversation is kept for a year.
        Assert.Equal(Now.AddDays(365), store.Conversations[0].DeleteAfter);

        Assert.Equal(1, await service.MailAlertsAsync(CancellationToken.None));
        Assert.Equal(0, await service.MailAlertsAsync(CancellationToken.None));
        var sent = Assert.Single(mail.Sent);
        Assert.Equal("rehber@eduivme.com", sent.Recipient);
        Assert.DoesNotContain("yaşamak", sent.Body);

        var reviewed = await service.ReviewAlertAsync(Editor, alert.Id, "Rehber öğretmene iletildi.", CancellationToken.None);
        Assert.False(reviewed.Open);
        Assert.Equal("Ai.AlertReviewed", (await Assert.ThrowsAsync<AiProblem>(() => service.ReviewAlertAsync(Admin, alert.Id, null, CancellationToken.None))).Code);
        Assert.Equal(0, await service.OpenAlertCountAsync(CancellationToken.None));
    }

    [Fact]
    public async Task Conversations_go_after_ninety_days_unless_postponed_or_deletion_is_switched_off_and_an_account_erasure_ignores_both()
    {
        var (service, store, world, _, _, clock) = Arrange();
        var old = await service.StartAsync("content", new StartConversationRequest("content.question-draft", Student, null), CancellationToken.None);
        await service.SayAsync("content", old, Say("Merhaba"), null, CancellationToken.None);
        var other = await service.StartAsync("content", new StartConversationRequest("content.question-draft", Guid.NewGuid(), null), CancellationToken.None);
        await service.SayAsync("content", other, Say("Selam"), null, CancellationToken.None);

        // Day 85: the weekly summary says what the coming week deletes; nothing is deleted yet.
        clock.Moment = Now.AddDays(85);
        Assert.Equal((0, true), await service.SweepAsync(CancellationToken.None));
        Assert.Contains("2 konuşma silinecek", store.Alerts.Single(alert => alert.Kind == AlertKind.RetentionDigest).Summary);
        Assert.Equal((0, false), await service.SweepAsync(CancellationToken.None));
        Assert.Equal(2, (await service.RetentionAsync(CancellationToken.None)).DueThisWeek);

        // One is postponed for a week, with a reason; a second postponement is counted.
        Assert.Equal("Ai.ReasonRequired", (await Assert.ThrowsAsync<AiProblem>(() => service.PostponeAsync(Editor, new PostponeRequest([old], " "), CancellationToken.None))).Code);
        Assert.Equal(1, await service.PostponeAsync(Editor, new PostponeRequest([old], "İnceleme sürüyor, rehber öğretmen bakacak."), CancellationToken.None));
        Assert.Equal(Now.AddDays(97), store.Conversations.Single(item => item.Id == old).DeleteAfter);
        Assert.Equal(("editor", "retention.postpone", $"{old} (1. kez)"), (store.Log[^1].Role, store.Log[^1].Action, store.Log[^1].Target));

        clock.Moment = Now.AddDays(91);
        Assert.Equal(1, (await service.SweepAsync(CancellationToken.None)).Deleted);
        Assert.Equal(old, Assert.Single(store.Conversations).Id);
        Assert.DoesNotContain(store.Messages, message => message.ConversationId == other);
        Assert.Equal(clock.Moment.AddDays(-730), store.UsageDeletedBefore);

        // The admin switches deletion off (with a reason): the sweep leaves the due conversation alone.
        await service.SwitchRetentionAsync(Admin, new RetentionSwitchRequest(false, "Hukuki inceleme bitene kadar durduruldu."), CancellationToken.None);
        Assert.False(world.Settings!.RetentionEnabled);
        clock.Moment = Now.AddDays(200);
        Assert.Equal(0, (await service.SweepAsync(CancellationToken.None)).Deleted);
        Assert.Single(store.Conversations);
        Assert.Equal(("retention.switch", "kapalı"), (store.Log[^1].Action, store.Log[^1].Target));

        // The person asks for their account to be erased: gone at once, switch or no switch.
        Assert.Equal(1, await service.CountOfSubjectAsync(Student, CancellationToken.None));
        Assert.Equal(1, await service.EraseSubjectAsync(Student, CancellationToken.None));
        Assert.Empty(store.Conversations);
        Assert.Empty(store.Messages);
        Assert.Equal(0, await service.EraseSubjectAsync(Student, CancellationToken.None));
    }

    [Fact]
    public void Masking_replaces_what_has_a_shape_and_the_names_the_caller_knows_but_not_parts_of_other_words()
    {
        Assert.Equal("[ad]'nin kalitesi; [ad] geldi. Bana [telefon] ya da [e-posta] yaz, TC [kimlik no], [IBAN], [bağlantı]",
            PiiMasker.Mask("Ali'nin kalitesi; ALİ geldi. Bana +90 532 123 45 67 ya da ali.veli@okul.k12.tr yaz, TC 12345678901, TR12 0006 1005 1978 6457 8413 26, https://ornek.com/a?b=1", ["Ali"]));
        Assert.Equal("1923 yılında 29 Ekim'de", PiiMasker.Mask("1923 yılında 29 Ekim'de", ["a"]));
        Assert.Equal("", PiiMasker.Mask(null));
        Assert.Equal("Ben [ad], 1/2 + 1/3 kaç eder? Numaram [telefon]", PiiMasker.Mask("Ben Zeynep, 1/2 + 1/3 kaç eder? Numaram 0532 123 45 67", ["Zeynep"]));
    }
}
