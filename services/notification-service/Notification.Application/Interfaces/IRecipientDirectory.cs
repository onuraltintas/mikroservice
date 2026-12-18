namespace Notification.Application.Interfaces;

/// <summary>Roadmap O8: names and e-mail addresses of notification recipients, from Identity.</summary>
public sealed record RecipientContact(Guid UserId, string? Email, string FirstName, string LastName)
{
    /// <summary>Roadmap O9: a confirmed mobile number in E.164 form, when the user has one.</summary>
    public string? Phone { get; init; }
    public string DisplayName => $"{FirstName} {LastName}".Trim();
}

/// <summary>
/// Coaching audit K3: Identity could not be asked (down, timing out or answering 5xx). Callers keep the in-app notice and
/// defer the contact lookup instead of failing the whole message.
/// </summary>
public sealed class RecipientDirectoryUnavailableException(string message, Exception? inner = null) : Exception(message, inner);

public interface IRecipientDirectory
{
    Task<IReadOnlyDictionary<Guid, RecipientContact>> GetAsync(IReadOnlyCollection<Guid> userIds, CancellationToken ct);
}

/// <summary>A parent who may see the child's Coaching data now (verified link, Coaching in use and left visible by the child).</summary>
public sealed record CoachingParentRecipient(Guid ParentUserId, Guid StudentUserId, string StudentName);

public interface ICoachingParentRecipients
{
    /// <summary>Throws <see cref="RecipientDirectoryUnavailableException"/> when Identity cannot be asked: nobody is told on a guess.</summary>
    Task<IReadOnlyList<CoachingParentRecipient>> GetAsync(IReadOnlyCollection<Guid> studentUserIds, CancellationToken ct);
}

public interface ICoachingInstitutionAdministrators
{
    /// <summary>Throws <see cref="RecipientDirectoryUnavailableException"/> when Identity cannot be asked, so the notice is retried.</summary>
    Task<IReadOnlyList<Guid>> GetAsync(Guid institutionId, CancellationToken ct);
}

public sealed record NotificationChannels(bool InApp, bool Email, bool Sms = false, bool WhatsApp = false, bool Push = false);

/// <summary>Roadmap O8: which channels each recipient chose for a notification type, and the e-mail channel itself.</summary>
public interface INotificationChannelPolicy
{
    Task<IReadOnlyDictionary<Guid, NotificationChannels>> PlanAsync(IReadOnlyCollection<Guid> userIds, string type, CancellationToken ct);
    Task EmailAsync(Guid eventMessageId, IReadOnlyCollection<Guid> userIds, string title, string message, string type, CancellationToken ct);
    /// <summary>Roadmap O9: SMS / WhatsApp copies for the users who opted in (channel per user from PlanAsync).</summary>
    Task TextAsync(Guid eventMessageId, IReadOnlyDictionary<Guid, NotificationChannels> plan, string title, string message, string type, CancellationToken ct) => Task.CompletedTask;
    /// <summary>17.12.2026: a notice on the phones of these users. It names only what happened (and who wrote), never the content.</summary>
    Task PushAsync(Guid eventMessageId, IReadOnlyCollection<Guid> userIds, string type, string message, string? relatedEntityId, CancellationToken ct) => Task.CompletedTask;
}

/// <summary>28.11.2026: the push outbox shared by every product (one row per user; sent by PushDeliveryWorker).</summary>
public interface IPushQueue
{
    Task<int> QueueAsync(Guid pushId, string app, IReadOnlyCollection<Guid> userIds, string title, string body,
        IReadOnlyDictionary<string, string> data, DateTimeOffset? notBeforeUtc, CancellationToken ct);
}

/// <summary>Roadmap O9: the SMS / WhatsApp outbox.</summary>
public interface ITextMessageQueue
{
    Task QueueAsync(Guid messageId, string channel, string consumerType, string recipient, string body, Guid? subjectUserId, CancellationToken ct);
}

public sealed record CommercialConsentView(string Channel, string Label, bool Granted, string IysStatus, DateTime? ChangedAt);
public sealed record CommercialConsentUpdate(string Channel, bool Granted);

public interface ICommercialConsentService
{
    Task<IReadOnlyList<CommercialConsentView>> GetAsync(Guid userId, CancellationToken ct);
    Task<IReadOnlyList<CommercialConsentView>> SaveAsync(Guid userId, IReadOnlyList<CommercialConsentUpdate> updates, CancellationToken ct);
}

public sealed record NotificationPreferenceView(string Category, string Label, bool InApp, bool Email, bool EmailEditable = true, bool TextAvailable = false, bool Sms = false, bool WhatsApp = false,
    bool PushAvailable = false, bool Push = true);
public sealed record NotificationPreferenceUpdate(string Category, bool InApp, bool Email)
{
    public bool Sms { get; init; }
    public bool WhatsApp { get; init; }
    /// <summary>Null keeps the stored choice.</summary>
    public bool? Push { get; init; }
}

public interface INotificationPreferenceService
{
    Task<IReadOnlyList<NotificationPreferenceView>> GetAsync(Guid userId, CancellationToken ct);
    Task<IReadOnlyList<NotificationPreferenceView>> SaveAsync(Guid userId, IReadOnlyList<NotificationPreferenceUpdate> updates, CancellationToken ct);
}

public interface IInboxWriter
{
    Task<int> AddAsync(Guid batchId, string app, IReadOnlyCollection<Guid> userIds, string category, string title, string body,
        string? link, string? scope, Guid? groupId, CancellationToken ct);
}
