using System.Text;
using Ai.Domain;
using Microsoft.Extensions.Logging;

namespace Ai.Application;

// ----- Conversations (ADR-005 A4): a student talks with a model; ai-service keeps, guards and forgets the words -----

public sealed record StartConversationRequest(string? UseKey, Guid SubjectUserId, Guid? InstitutionId);

/// <param name="Variables">The job's own variables (topic, level…); "history" and "message" are filled here.</param>
/// <param name="MaskTerms">What only the caller knows to be personal: the student's name, school, city.</param>
public sealed record ConversationMessageRequest(string? Text, Dictionary<string, string>? Variables, IReadOnlyList<string>? MaskTerms, RouteMode? Route);

/// <param name="Blocked">True when moderation stopped the message: <paramref name="Reply"/> is the safe text, no model was asked.</param>
/// <param name="SentMasked">True when a cloud model answered, from the masked text.</param>
public sealed record ConversationReply(Guid ConversationId, Guid MessageId, string Reply, bool Blocked, IReadOnlyList<string> Categories, string? Model,
    ProviderHosting? Hosting, bool SentMasked);

/// <param name="Subject">The account id for the admin; the pseudonym for an editor.</param>
public sealed record ConversationSummary(Guid Id, string UseKey, string CallerService, string Subject, Guid? InstitutionId, DateTimeOffset StartedAt, DateTimeOffset LastMessageAt,
    int MessageCount, bool Flagged, DateTimeOffset DeleteAfter, int PostponeCount);

public sealed record ConversationMessageView(Guid Id, int Order, MessageRole Role, string Text, DateTimeOffset At, string? Model, ProviderHosting? Hosting, bool SentMasked,
    IReadOnlyList<string> Categories);

public sealed record ConversationDetail(ConversationSummary Conversation, IReadOnlyList<ConversationMessageView> Messages);

public sealed record AlertView(Guid Id, AlertKind Kind, Guid? ConversationId, string Summary, DateTimeOffset At, bool Open, DateTimeOffset? ReviewedAt, string? ReviewNote);

public sealed record AccessLogView(DateTimeOffset At, Guid? UserId, string Role, string Action, string? Target, string? Reason);

/// <param name="DueThisWeek">Conversations that will be deleted within seven days.</param>
public sealed record RetentionView(bool Enabled, int RawDays, int FlaggedDays, int Conversations, int DueThisWeek, DateTimeOffset? LastDigestAt);

/// <param name="ConversationIds">Left out: every conversation due within seven days.</param>
public sealed record PostponeRequest(IReadOnlyList<Guid>? ConversationIds, string? Reason);

public sealed record RetentionSwitchRequest(bool Enabled, string? Reason);

public sealed record ReviewAlertRequest(string? Note);

public sealed record ConversationSettingsView(bool StudentTextToCloud, bool DeploymentAllowsCloud, IReadOnlyList<string> AlertEmails, string SafeReply);

public sealed record ConversationSettingsRequest(bool StudentTextToCloud, string? AlertEmails, string? SafeReply);

public sealed record InstitutionSettingView(Guid InstitutionId, string Name, bool StudentTextToCloud, DateTimeOffset? UpdatedAt);

public sealed record InstitutionSettingRequest(string? Name, bool StudentTextToCloud, string? Reason);

/// <summary>A student's message as an evaluation example: the use it belongs to and the prompt's variables, masked.</summary>
public sealed record ConversationSample(Guid UseId, Dictionary<string, string> Variables);

public sealed record SampleRequest(string? Name, string? MustContain, string? MustNotContain);

/// <summary>The signed-in admin or editor.</summary>
public sealed record Viewer(Guid? UserId, bool IsAdmin);

public interface IAiConversationStore
{
    void Add(AiConversation conversation);
    void Add(AiConversationMessage message);
    void Add(AiAlert alert);
    void Add(AiAccessLogEntry entry);
    void Add(AiInstitutionSetting setting);
    void Add(AiSettings settings);
    Task<AiConversation?> FindAsync(Guid id, CancellationToken cancellationToken);
    Task<IReadOnlyList<AiConversationMessage>> MessagesAsync(Guid conversationId, int? last, CancellationToken cancellationToken);
    Task<IReadOnlyList<AiConversation>> ListAsync(bool? flagged, DateTimeOffset? before, int take, CancellationToken cancellationToken);
    Task<IReadOnlyList<AiConversation>> DueAsync(DateTimeOffset until, int take, CancellationToken cancellationToken);
    Task<int> CountAsync(DateTimeOffset? dueUntil, CancellationToken cancellationToken);
    Task<IReadOnlyList<AiConversation>> OfSubjectAsync(Guid subjectUserId, CancellationToken cancellationToken);
    /// <summary>Removes the conversations with their messages; their alerts stay as a record without the words.</summary>
    Task<int> DeleteAsync(IReadOnlyList<Guid> conversationIds, CancellationToken cancellationToken);
    Task<IReadOnlyList<AiAlert>> AlertsAsync(bool? open, int take, CancellationToken cancellationToken);
    Task<AiAlert?> FindAlertAsync(Guid id, CancellationToken cancellationToken);
    Task<int> OpenAlertCountAsync(CancellationToken cancellationToken);
    Task<IReadOnlyList<AiAlert>> UnmailedAlertsAsync(int take, CancellationToken cancellationToken);
    Task<IReadOnlyList<AiAccessLogEntry>> AccessLogAsync(int take, CancellationToken cancellationToken);
    Task<AiInstitutionSetting?> InstitutionAsync(Guid institutionId, CancellationToken cancellationToken);
    Task<IReadOnlyList<AiInstitutionSetting>> InstitutionsAsync(CancellationToken cancellationToken);
    /// <summary>The settings row, tracked for a change; null until it is saved for the first time.</summary>
    Task<AiSettings?> SettingsForUpdateAsync(CancellationToken cancellationToken);
    /// <summary>Usage rows older than the moment (decision 6: two years).</summary>
    Task<int> DeleteUsageBeforeAsync(DateTimeOffset before, CancellationToken cancellationToken);
    Task SaveAsync(CancellationToken cancellationToken);
}

/// <summary>Tells the people in the settings by e-mail (notification-service sends it); the panel shows the alert either way.</summary>
public interface IStaffMail
{
    Task SendAsync(Guid alertId, string recipient, string subject, string title, IReadOnlyList<string> paragraphs, CancellationToken cancellationToken);
}

public sealed class NoStaffMail : IStaffMail
{
    public Task SendAsync(Guid alertId, string recipient, string subject, string title, IReadOnlyList<string> paragraphs, CancellationToken cancellationToken) => Task.CompletedTask;
}

public interface IAiConversations
{
    Task<Guid> StartAsync(string callerService, StartConversationRequest request, CancellationToken cancellationToken);
    /// <param name="onText">The reply piece by piece as the model writes it; a stopped message has no pieces, only the safe reply.</param>
    Task<ConversationReply> SayAsync(string callerService, Guid conversationId, ConversationMessageRequest request, string? traceId, CancellationToken cancellationToken,
        Func<string, ValueTask>? onText = null);

    Task<IReadOnlyList<ConversationSummary>> ListAsync(Viewer viewer, bool? flagged, DateTimeOffset? before, int take, CancellationToken cancellationToken);
    Task<ConversationDetail> OpenAsync(Viewer viewer, Guid id, CancellationToken cancellationToken);
    Task<IReadOnlyList<AlertView>> AlertsAsync(bool? open, int take, CancellationToken cancellationToken);
    Task<int> OpenAlertCountAsync(CancellationToken cancellationToken);
    Task<AlertView> ReviewAlertAsync(Viewer viewer, Guid id, string? note, CancellationToken cancellationToken);
    Task<IReadOnlyList<AccessLogView>> AccessLogAsync(int take, CancellationToken cancellationToken);
    /// <summary>
    /// Decision 6: an example kept for the evaluation set has no end date, so it is anonymous: the masked message and
    /// the masked history before it, no account and no institution. A stopped message is never kept this way.
    /// </summary>
    Task<ConversationSample> SampleAsync(Viewer viewer, Guid conversationId, Guid messageId, CancellationToken cancellationToken);

    Task<RetentionView> RetentionAsync(CancellationToken cancellationToken);
    Task<int> PostponeAsync(Viewer viewer, PostponeRequest request, CancellationToken cancellationToken);
    Task<RetentionView> SwitchRetentionAsync(Viewer viewer, RetentionSwitchRequest request, CancellationToken cancellationToken);
    /// <summary>The daily sweep: deletes what is due (when deletion is on), old usage rows, and writes the weekly summary.</summary>
    Task<(int Deleted, bool Digest)> SweepAsync(CancellationToken cancellationToken);
    Task<int> MailAlertsAsync(CancellationToken cancellationToken);

    Task<ConversationSettingsView> SettingsAsync(CancellationToken cancellationToken);
    Task<ConversationSettingsView> UpdateSettingsAsync(Viewer viewer, ConversationSettingsRequest request, CancellationToken cancellationToken);
    Task<IReadOnlyList<InstitutionSettingView>> InstitutionsAsync(CancellationToken cancellationToken);
    Task<InstitutionSettingView> InstitutionAsync(Guid institutionId, CancellationToken cancellationToken);
    Task<InstitutionSettingView> SetInstitutionAsync(Viewer viewer, Guid institutionId, InstitutionSettingRequest request, CancellationToken cancellationToken);

    /// <summary>Account erasure and KVKK requests: counted, then deleted at once whatever the deletion switch says.</summary>
    Task<int> CountOfSubjectAsync(Guid subjectUserId, CancellationToken cancellationToken);
    Task<int> EraseSubjectAsync(Guid subjectUserId, CancellationToken cancellationToken);
}

public sealed class AiConversations(IAiConversationStore store, IAiStore uses, IAiCompletions completions, IAiModeration moderation, IStaffMail mail, AiOptions options, TimeProvider clock,
    ILogger<AiConversations> logger) : IAiConversations
{
    public const int HistoryMessages = 20;
    public const int UsageDays = 730;
    /// <summary>These stop the message: a model is not the right one to answer them.</summary>
    public static readonly IReadOnlySet<string> Stopping = new HashSet<string> { "kendine-zarar", "siddet", "istismar" };

    // ----- The student's side -----

    public async Task<Guid> StartAsync(string callerService, StartConversationRequest request, CancellationToken cancellationToken)
    {
        var use = await OwnUseAsync(callerService, request.UseKey, cancellationToken);
        var conversation = AiConversation.Start(callerService, use.Key, request.SubjectUserId, request.InstitutionId, clock.GetUtcNow());
        store.Add(conversation);
        await store.SaveAsync(cancellationToken);
        return conversation.Id;
    }

    public async Task<ConversationReply> SayAsync(string callerService, Guid conversationId, ConversationMessageRequest request, string? traceId, CancellationToken cancellationToken,
        Func<string, ValueTask>? onText = null)
    {
        var conversation = await store.FindAsync(conversationId, cancellationToken);
        if (conversation is null || !string.Equals(conversation.CallerService, callerService, StringComparison.OrdinalIgnoreCase))
            throw AiProblem.NotFound("Ai.ConversationUnknown", "Konuşma bulunamadı.");
        var text = (request.Text ?? "").Trim();
        if (text.Length is 0 or > AiConversationMessage.MaxLength) throw AiProblem.Invalid("Ai.MessageText", $"İleti 1–{AiConversationMessage.MaxLength} karakter olmalı.");
        var now = clock.GetUtcNow();
        var masked = PiiMasker.Mask(text, request.MaskTerms);

        // The rules always run; the local model adds what word lists miss (it is asked on our own server only).
        var categories = (await moderation.CheckAsync(callerService, new ModerationRequest(text), traceId, cancellationToken)).Categories.ToList();
        var history = await store.MessagesAsync(conversation.Id, HistoryMessages, cancellationToken);
        var said = conversation.Add(MessageRole.User, text, masked, now, categories: categories.Count > 0 ? string.Join(",", categories) : null);
        store.Add(said);
        var stopping = categories.Where(Stopping.Contains).ToList();
        if (stopping.Count > 0)
        {
            conversation.Flag(now);
            store.Add(AiAlert.Moderation(conversation.Id, said.Id, stopping, now));
            var safe = (await uses.SettingsAsync(cancellationToken))?.SafeReplyText ?? AiSettings.DefaultSafeReply;
            var answer = conversation.Add(MessageRole.Assistant, safe, safe, now);
            store.Add(answer);
            await store.SaveAsync(cancellationToken);
            return new ConversationReply(conversation.Id, answer.Id, safe, true, categories, null, null, false);
        }

        var cloudAllowed = await CloudAllowedAsync(conversation.InstitutionId, cancellationToken);
        CompleteResponse response;
        bool sentMasked;
        try
        {
            (response, sentMasked) = await AskAsync(conversation, request, history, text, masked, cloudAllowed, traceId, onText, cancellationToken);
        }
        catch (AiProblem)
        {
            // The student's message is kept even when no model could answer; the caller shows its own "try again".
            await store.SaveAsync(cancellationToken);
            throw;
        }
        var reply = conversation.Add(MessageRole.Assistant, response.Text, PiiMasker.Mask(response.Text, request.MaskTerms), clock.GetUtcNow(), response.Model, response.Hosting, sentMasked);
        store.Add(reply);
        await store.SaveAsync(cancellationToken);
        return new ConversationReply(conversation.Id, reply.Id, response.Text, false, categories, response.Model, response.Hosting, sentMasked);
    }

    /// <summary>
    /// Our own server gets the words as they are. A cloud model, where the three switches allow one at all, gets the masked
    /// text and the masked history, and only when our server could not answer or the request asked for the cloud.
    /// </summary>
    private async Task<(CompleteResponse Response, bool SentMasked)> AskAsync(AiConversation conversation, ConversationMessageRequest request,
        IReadOnlyList<AiConversationMessage> history, string text, string masked, bool cloudAllowed, string? traceId, Func<string, ValueTask>? onText,
        CancellationToken cancellationToken)
    {
        CompleteRequest Build(bool useMasked, RouteMode route)
        {
            var variables = new Dictionary<string, string>(request.Variables ?? [])
            {
                ["history"] = History(history, useMasked),
                ["message"] = useMasked ? masked : text
            };
            if (useMasked)
                foreach (var key in variables.Keys.Where(key => key is not ("history" or "message")).ToList()) variables[key] = PiiMasker.Mask(variables[key], request.MaskTerms);
            return new CompleteRequest(variables, route, null, DataClass.D2, conversation.InstitutionId, conversation.Pseudonym, null);
        }
        var wanted = request.Route ?? RouteMode.Auto;
        if (wanted == RouteMode.Api)
        {
            if (!cloudAllowed) throw AiProblem.Forbidden("Ai.CloudNotAllowed", "Öğrencinin yazdığı metin bu kurulumda yalnız kendi sunucumuzda işlenir.");
            return (await completions.CompleteAsync(conversation.CallerService, conversation.UseKey, Build(true, RouteMode.Api), traceId, cancellationToken,
                new CompletionOptions(PersonalDataToCloud: true, OnText: onText)), true);
        }
        try
        {
            return (await completions.CompleteAsync(conversation.CallerService, conversation.UseKey, Build(false, RouteMode.Local), traceId, cancellationToken,
                new CompletionOptions(PersonalDataToCloud: false, OnText: onText)), false);
        }
        catch (AiProblem problem) when (wanted == RouteMode.Auto && cloudAllowed && problem.Code is "Ai.NoLocalModel" or "Ai.AllModelsFailed")
        {
            logger.LogInformation("Conversation {Conversation}: our own server could not answer ({Code}); the masked text goes to a cloud model", conversation.Id, problem.Code);
            return (await completions.CompleteAsync(conversation.CallerService, conversation.UseKey, Build(true, RouteMode.Api), traceId, cancellationToken,
                new CompletionOptions(PersonalDataToCloud: true, OnText: onText)), true);
        }
    }

    private static string History(IReadOnlyList<AiConversationMessage> messages, bool masked)
    {
        var lines = new StringBuilder();
        foreach (var message in messages.OrderBy(message => message.Order))
            lines.Append(message.Role == MessageRole.User ? "Öğrenci: " : "Yardımcı: ").AppendLine(masked ? message.MaskedText : message.Text);
        return lines.ToString().TrimEnd();
    }

    /// <summary>Decision 3: the deployment (legal package), then the institution's setting, or the platform's for a student on their own.</summary>
    private async Task<bool> CloudAllowedAsync(Guid? institutionId, CancellationToken cancellationToken)
    {
        if (!options.PersonalDataToCloud) return false;
        if (institutionId is { } id) return (await store.InstitutionAsync(id, cancellationToken))?.StudentTextToCloud ?? false;
        return (await uses.SettingsAsync(cancellationToken))?.StudentTextToCloud ?? false;
    }

    private async Task<AiUse> OwnUseAsync(string callerService, string? useKey, CancellationToken cancellationToken)
    {
        var use = await uses.FindUseAsync((useKey ?? "").Trim().ToLowerInvariant(), cancellationToken) ?? throw AiProblem.NotFound("Ai.UseUnknown", "Bu kullanım alanı kayıtlı değil.");
        if (!string.Equals(use.OwnerService, callerService, StringComparison.OrdinalIgnoreCase)) throw AiProblem.Forbidden("Ai.UseOwner", "Bu kullanım alanı başka bir servise ait.");
        if (use.DataClass < DataClass.D2) throw AiProblem.Invalid("Ai.ConversationUse", "Konuşma, öğrenci metni (D2) taşıyan bir kullanım alanı ister.");
        return use;
    }

    // ----- The panel's side -----

    public async Task<IReadOnlyList<ConversationSummary>> ListAsync(Viewer viewer, bool? flagged, DateTimeOffset? before, int take, CancellationToken cancellationToken) =>
        (await store.ListAsync(flagged, before, Math.Clamp(take, 1, 100), cancellationToken)).Select(conversation => Summary(conversation, viewer)).ToList();

    public async Task<ConversationDetail> OpenAsync(Viewer viewer, Guid id, CancellationToken cancellationToken)
    {
        var conversation = await store.FindAsync(id, cancellationToken) ?? throw AiProblem.NotFound("Ai.ConversationUnknown", "Konuşma bulunamadı.");
        var messages = await store.MessagesAsync(id, null, cancellationToken);
        // Decision 5: every look is written down before the words are shown.
        store.Add(AiAccessLogEntry.Of(viewer.UserId, viewer.IsAdmin, "conversation.view", id.ToString(), null, clock.GetUtcNow()));
        await store.SaveAsync(cancellationToken);
        return new ConversationDetail(Summary(conversation, viewer), [.. messages.OrderBy(message => message.Order).Select(message => new ConversationMessageView(message.Id, message.Order,
            message.Role, viewer.IsAdmin ? message.Text : message.MaskedText, message.At, message.ModelName, message.Hosting, message.SentMasked,
            (message.Categories ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries)))]);
    }

    public async Task<IReadOnlyList<AlertView>> AlertsAsync(bool? open, int take, CancellationToken cancellationToken) =>
        (await store.AlertsAsync(open, Math.Clamp(take, 1, 200), cancellationToken)).Select(View).ToList();

    public Task<int> OpenAlertCountAsync(CancellationToken cancellationToken) => store.OpenAlertCountAsync(cancellationToken);

    public async Task<AlertView> ReviewAlertAsync(Viewer viewer, Guid id, string? note, CancellationToken cancellationToken)
    {
        var alert = await store.FindAlertAsync(id, cancellationToken) ?? throw AiProblem.NotFound("Ai.AlertUnknown", "Uyarı bulunamadı.");
        alert.Review(viewer.UserId, note, clock.GetUtcNow());
        await store.SaveAsync(cancellationToken);
        return View(alert);
    }

    public async Task<IReadOnlyList<AccessLogView>> AccessLogAsync(int take, CancellationToken cancellationToken) =>
        (await store.AccessLogAsync(Math.Clamp(take, 1, 500), cancellationToken)).Select(entry => new AccessLogView(entry.At, entry.UserId, entry.Role, entry.Action, entry.Target, entry.Reason)).ToList();

    public async Task<ConversationSample> SampleAsync(Viewer viewer, Guid conversationId, Guid messageId, CancellationToken cancellationToken)
    {
        var conversation = await store.FindAsync(conversationId, cancellationToken) ?? throw AiProblem.NotFound("Ai.ConversationUnknown", "Konuşma bulunamadı.");
        var messages = (await store.MessagesAsync(conversationId, null, cancellationToken)).OrderBy(message => message.Order).ToList();
        var chosen = messages.FirstOrDefault(message => message.Id == messageId && message.Role == MessageRole.User)
            ?? throw AiProblem.NotFound("Ai.MessageUnknown", "Öğrencinin iletisi bulunamadı.");
        if ((chosen.Categories ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Any(Stopping.Contains))
            throw AiProblem.Invalid("Ai.SampleStopped", "İnceleme gerektiren bir ileti ölçüm örneği olarak saklanmaz.");
        var use = await uses.FindUseAsync(conversation.UseKey, cancellationToken) ?? throw AiProblem.NotFound("Ai.UseUnknown", "Bu kullanım alanı kayıtlı değil.");
        var variables = new Dictionary<string, string>();
        // What the caller sent with the message (the topic…) is not kept; the editor fills it in on the example.
        if (await uses.PublishedPromptAsync(use.Id, cancellationToken) is { } prompt)
            foreach (var name in PromptTemplate.Variables(prompt.SystemText).Concat(PromptTemplate.Variables(prompt.UserTemplate))) variables[name] = "";
        variables["history"] = History([.. messages.Where(message => message.Order < chosen.Order).TakeLast(HistoryMessages)], masked: true);
        variables["message"] = chosen.MaskedText;
        store.Add(AiAccessLogEntry.Of(viewer.UserId, viewer.IsAdmin, "conversation.sample", conversationId.ToString(), null, clock.GetUtcNow()));
        await store.SaveAsync(cancellationToken);
        return new ConversationSample(use.Id, variables);
    }

    // ----- Keeping and deleting -----

    public async Task<RetentionView> RetentionAsync(CancellationToken cancellationToken)
    {
        var settings = await uses.SettingsAsync(cancellationToken);
        return new RetentionView(settings?.RetentionEnabled ?? true, AiConversation.RawDays, AiConversation.FlaggedDays, await store.CountAsync(null, cancellationToken),
            await store.CountAsync(clock.GetUtcNow().AddDays(7), cancellationToken), settings?.LastDigestAt);
    }

    public async Task<int> PostponeAsync(Viewer viewer, PostponeRequest request, CancellationToken cancellationToken)
    {
        var reason = AiAccessLogEntry.RequireReason(request.Reason);
        var now = clock.GetUtcNow();
        List<AiConversation> chosen = [];
        if (request.ConversationIds is { Count: > 0 } ids)
        {
            if (ids.Count > 500) throw AiProblem.Invalid("Ai.PostponeTooMany", "Bir seferde en çok 500 konuşma ertelenir.");
            foreach (var id in ids.Distinct())
                chosen.Add(await store.FindAsync(id, cancellationToken) ?? throw AiProblem.NotFound("Ai.ConversationUnknown", "Konuşma bulunamadı."));
        }
        else
        {
            chosen.AddRange(await store.DueAsync(now.AddDays(7), 5000, cancellationToken));
        }
        foreach (var conversation in chosen)
        {
            conversation.Postpone(now);
            // Who, what, why and how many times (decision 6).
            store.Add(AiAccessLogEntry.Of(viewer.UserId, viewer.IsAdmin, "retention.postpone", $"{conversation.Id} ({conversation.PostponeCount}. kez)", reason, now));
        }
        await store.SaveAsync(cancellationToken);
        return chosen.Count;
    }

    public async Task<RetentionView> SwitchRetentionAsync(Viewer viewer, RetentionSwitchRequest request, CancellationToken cancellationToken)
    {
        var reason = AiAccessLogEntry.RequireReason(request.Reason);
        var settings = await TrackedSettingsAsync(cancellationToken);
        settings.SwitchRetention(request.Enabled, viewer.UserId, clock.GetUtcNow());
        store.Add(AiAccessLogEntry.Of(viewer.UserId, true, "retention.switch", request.Enabled ? "açık" : "kapalı", reason, clock.GetUtcNow()));
        await store.SaveAsync(cancellationToken);
        return await RetentionAsync(cancellationToken);
    }

    public async Task<(int Deleted, bool Digest)> SweepAsync(CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        var settings = await uses.SettingsAsync(cancellationToken);
        var deleted = 0;
        if (settings?.RetentionEnabled ?? true)
            for (var round = 0; round < 20; round++)
            {
                var due = await store.DueAsync(now, 500, cancellationToken);
                if (due.Count == 0) break;
                deleted += await store.DeleteAsync([.. due.Select(conversation => conversation.Id)], cancellationToken);
            }
        // The usage record holds no words and no names; it goes after two years whatever the switch says.
        await store.DeleteUsageBeforeAsync(now.AddDays(-UsageDays), cancellationToken);

        // Once a week: what the coming week will delete, so someone can postpone in time.
        var digest = false;
        if (settings?.LastDigestAt is not { } last || now - last >= TimeSpan.FromDays(7))
        {
            var dueSoon = await store.CountAsync(now.AddDays(7), cancellationToken);
            var tracked = await TrackedSettingsAsync(cancellationToken);
            if (dueSoon > 0 && tracked.RetentionEnabled)
            {
                store.Add(AiAlert.Digest(dueSoon, now, now.AddDays(7), now));
                digest = true;
            }
            tracked.DigestSent(now);
            await store.SaveAsync(cancellationToken);
        }
        if (deleted > 0) logger.LogInformation("Retention: {Deleted} conversations deleted", deleted);
        return (deleted, digest);
    }

    public async Task<int> MailAlertsAsync(CancellationToken cancellationToken)
    {
        var recipients = (await uses.SettingsAsync(cancellationToken))?.AlertEmailList ?? [];
        var pending = await store.UnmailedAlertsAsync(50, cancellationToken);
        foreach (var alert in pending)
        {
            // The e-mail says that something needs a look, never what the student wrote.
            var (subject, title, paragraphs) = alert.Kind == AlertKind.Moderation
                ? ("Yapay zekâ: inceleme gerektiren bir konuşma", "Bir konuşma incelemenizi bekliyor",
                    new[] { $"Bir öğrenci iletisi şu başlıkta işaretlendi: {alert.Summary}.", "Ayrıntılar yönetim panelinde, Yapay Zekâ › Konuşmalar ve uyarılar bölümündedir. İletinin kendisi e-postada yer almaz." })
                : ("Yapay zekâ: bu hafta silinecek konuşmalar", "Haftalık silme özeti",
                    new[] { alert.Summary, "Silinmesini ertelemek istediğiniz konuşmalar için yönetim panelinde Yapay Zekâ › Konuşmalar ve uyarılar bölümünü açın. Erteleme bir hafta sürer ve gerekçe ister." });
            foreach (var recipient in recipients) await mail.SendAsync(alert.Id, recipient, subject, title, paragraphs, cancellationToken);
            alert.Emailed(clock.GetUtcNow());
        }
        if (pending.Count > 0) await store.SaveAsync(cancellationToken);
        return pending.Count;
    }

    // ----- Settings -----

    public async Task<ConversationSettingsView> SettingsAsync(CancellationToken cancellationToken)
    {
        var settings = await uses.SettingsAsync(cancellationToken);
        return new ConversationSettingsView(settings?.StudentTextToCloud ?? false, options.PersonalDataToCloud, settings?.AlertEmailList ?? [], settings?.SafeReplyText ?? AiSettings.DefaultSafeReply);
    }

    public async Task<ConversationSettingsView> UpdateSettingsAsync(Viewer viewer, ConversationSettingsRequest request, CancellationToken cancellationToken)
    {
        var settings = await TrackedSettingsAsync(cancellationToken);
        var changedCloud = settings.StudentTextToCloud != request.StudentTextToCloud;
        settings.ChangeConversations(request.StudentTextToCloud, request.AlertEmails, request.SafeReply ?? settings.SafeReplyText, viewer.UserId, clock.GetUtcNow());
        if (changedCloud) store.Add(AiAccessLogEntry.Of(viewer.UserId, true, "platform.setting", request.StudentTextToCloud ? "öğrenci metni: bulut açık" : "öğrenci metni: yalnız yerel", null, clock.GetUtcNow()));
        await store.SaveAsync(cancellationToken);
        return new ConversationSettingsView(settings.StudentTextToCloud, options.PersonalDataToCloud, settings.AlertEmailList, settings.SafeReplyText);
    }

    public async Task<IReadOnlyList<InstitutionSettingView>> InstitutionsAsync(CancellationToken cancellationToken) =>
        (await store.InstitutionsAsync(cancellationToken)).Select(View).ToList();

    public async Task<InstitutionSettingView> InstitutionAsync(Guid institutionId, CancellationToken cancellationToken) =>
        await store.InstitutionAsync(institutionId, cancellationToken) is { } setting ? View(setting) : new InstitutionSettingView(institutionId, "", false, null);

    public async Task<InstitutionSettingView> SetInstitutionAsync(Viewer viewer, Guid institutionId, InstitutionSettingRequest request, CancellationToken cancellationToken)
    {
        var reason = AiAccessLogEntry.RequireReason(request.Reason);
        var now = clock.GetUtcNow();
        var setting = await store.InstitutionAsync(institutionId, cancellationToken);
        if (setting is null) store.Add(setting = AiInstitutionSetting.Create(institutionId, request.Name, request.StudentTextToCloud, viewer.UserId, now));
        else setting.Change(request.Name, request.StudentTextToCloud, viewer.UserId, now);
        store.Add(AiAccessLogEntry.Of(viewer.UserId, true, "institution.setting", $"{institutionId}: {(request.StudentTextToCloud ? "bulut açık" : "yalnız yerel")}", reason, now));
        await store.SaveAsync(cancellationToken);
        return View(setting);
    }

    // ----- Erasure -----

    public async Task<int> CountOfSubjectAsync(Guid subjectUserId, CancellationToken cancellationToken) => (await store.OfSubjectAsync(subjectUserId, cancellationToken)).Count;

    public async Task<int> EraseSubjectAsync(Guid subjectUserId, CancellationToken cancellationToken)
    {
        var own = await store.OfSubjectAsync(subjectUserId, cancellationToken);
        return own.Count == 0 ? 0 : await store.DeleteAsync([.. own.Select(conversation => conversation.Id)], cancellationToken);
    }

    private async Task<AiSettings> TrackedSettingsAsync(CancellationToken cancellationToken)
    {
        var settings = await store.SettingsForUpdateAsync(cancellationToken);
        if (settings is null) store.Add(settings = AiSettings.Default(options.MonthlyApiBudget));
        return settings;
    }

    private static ConversationSummary Summary(AiConversation conversation, Viewer viewer) => new(conversation.Id, conversation.UseKey, conversation.CallerService,
        viewer.IsAdmin ? conversation.SubjectUserId.ToString() : conversation.Pseudonym, viewer.IsAdmin ? conversation.InstitutionId : null, conversation.StartedAt,
        conversation.LastMessageAt, conversation.MessageCount, conversation.Flagged, conversation.DeleteAfter, conversation.PostponeCount);

    private static AlertView View(AiAlert alert) => new(alert.Id, alert.Kind, alert.ConversationId, alert.Summary, alert.At, alert.Open, alert.ReviewedAt, alert.ReviewNote);

    private static InstitutionSettingView View(AiInstitutionSetting setting) => new(setting.InstitutionId, setting.Name, setting.StudentTextToCloud, setting.UpdatedAt);
}
