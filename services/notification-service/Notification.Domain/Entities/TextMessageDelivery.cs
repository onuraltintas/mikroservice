namespace Notification.Domain.Entities;

public enum TextMessageStatus
{
    Pending = 0,
    Sent = 1,
    Failed = 2,
    /// <summary>Text messaging is switched off: nothing was sent and no body or full number is kept.</summary>
    Suppressed = 3,
    /// <summary>Claimed by the sender under a lease (28.11.2026).</summary>
    Processing = 4
}

/// <summary>
/// Roadmap O9: one SMS or WhatsApp message. The unique message/channel key makes a redelivered event queue it once.
/// </summary>
public sealed class TextMessageDelivery
{
    public Guid Id { get; private set; }
    public Guid MessageId { get; private set; }
    public string Channel { get; private set; } = string.Empty;
    public string ConsumerType { get; private set; } = string.Empty;
    public Guid? SubjectUserId { get; private set; }
    public string Recipient { get; private set; } = string.Empty;
    public string Body { get; private set; } = string.Empty;
    public TextMessageStatus Status { get; private set; }
    public int AttemptCount { get; private set; }
    public DateTime CreatedAt { get; private set; }
    public DateTime? SentAt { get; private set; }
    public string? Provider { get; private set; }
    public string? LastError { get; private set; }
    /// <summary>When the sender may try (again); a failed try waits with exponential backoff.</summary>
    public DateTime NextAttemptAt { get; private set; }
    public DateTime? LeaseUntil { get; private set; }
    public Guid? LeaseToken { get; private set; }
    /// <summary>The provider's id for the sent message (Netgsm jobid), for support questions and delivery reports.</summary>
    public string? ProviderMessageId { get; private set; }
    private TextMessageDelivery() { }

    public static readonly IReadOnlySet<string> Channels = new HashSet<string>(StringComparer.Ordinal) { "Sms", "WhatsApp" };

    public static TextMessageDelivery Create(Guid messageId, string channel, string consumerType, string recipient, string body,
        Guid? subjectUserId, bool suppressed, DateTime now, string? provider)
    {
        if (messageId == Guid.Empty || !Channels.Contains(channel) || string.IsNullOrWhiteSpace(recipient))
            throw new ArgumentException("Metin mesajı için kimlik, kanal ve alıcı gerekli.");
        return new TextMessageDelivery
        {
            Id = Guid.NewGuid(), MessageId = messageId, Channel = channel, ConsumerType = consumerType, SubjectUserId = subjectUserId,
            Recipient = recipient, Body = suppressed ? string.Empty : body,
            Status = suppressed ? TextMessageStatus.Suppressed : TextMessageStatus.Pending, CreatedAt = now, NextAttemptAt = now, Provider = provider
        };
    }

    /// <summary>Takes the message for one send attempt; the token guards the status updates that follow.</summary>
    public Guid Claim(DateTime leaseUntil)
    {
        if (Status is not (TextMessageStatus.Pending or TextMessageStatus.Processing)) throw new InvalidOperationException("Only a waiting message can be claimed.");
        Status = TextMessageStatus.Processing; LeaseUntil = leaseUntil; LeaseToken = Guid.NewGuid();
        return LeaseToken.Value;
    }

    public void MarkSent(DateTime now, string? providerMessageId = null)
    {
        Status = TextMessageStatus.Sent; SentAt = now; AttemptCount++; Body = string.Empty; LastError = null;
        ProviderMessageId = providerMessageId is { Length: > 64 } ? providerMessageId[..64] : providerMessageId; LeaseUntil = null; LeaseToken = null;
    }

    /// <summary>A temporary failure (network, provider busy, account limit): try again at <paramref name="nextAttemptAt"/>.</summary>
    public void MarkRetry(string error, DateTime nextAttemptAt)
    {
        Status = TextMessageStatus.Pending; AttemptCount++; LastError = Cut(error); NextAttemptAt = nextAttemptAt; LeaseUntil = null; LeaseToken = null;
    }

    /// <summary>A permanent failure (wrong number, rejected text, too old, out of attempts): the text is dropped.</summary>
    public void MarkFailed(string error)
    {
        Status = TextMessageStatus.Failed; AttemptCount++; LastError = Cut(error); Body = string.Empty; LeaseUntil = null; LeaseToken = null;
    }

    private static string Cut(string error) => error.Length > 500 ? error[..500] : error;
}

/// <summary>
/// Roadmap O9: consent to commercial electronic messages per channel (İYS types MESAJ, EPOSTA, ARAMA).
/// The İYS integration is not connected yet, so a change waits as "Pending".
/// </summary>
public sealed class CommercialMessageConsent
{
    public Guid UserId { get; private set; }
    public string Channel { get; private set; } = string.Empty;
    public bool Granted { get; private set; }
    public DateTime ChangedAt { get; private set; }
    public string Source { get; private set; } = string.Empty;
    public string IysStatus { get; private set; } = "Pending";
    private CommercialMessageConsent() { }

    public static readonly IReadOnlyList<string> Channels = ["Sms", "Email", "Call"];

    public static CommercialMessageConsent Create(Guid userId, string channel, bool granted, DateTime now, string source)
    {
        if (userId == Guid.Empty || !Channels.Contains(channel)) throw new ArgumentException("Geçersiz ileti izni kanalı.");
        return new CommercialMessageConsent { UserId = userId, Channel = channel, Granted = granted, ChangedAt = now, Source = source, IysStatus = "Pending" };
    }

    public void Change(bool granted, DateTime now, string source)
    {
        if (Granted == granted) return;
        Granted = granted; ChangedAt = now; Source = source; IysStatus = "Pending";
    }
}

/// <summary>
/// The platform's SMS account (28.11.2026: one OnAl Netgsm account for every product, set in the admin panel). One row.
/// The API password is kept encrypted with Data Protection; the admin sees only whether it is set.
/// </summary>
public sealed class TextMessagingSettings
{
    public const int SingletonId = 1;
    public const string NetgsmProvider = "Netgsm";
    public int Id { get; private set; } = SingletonId;
    public bool Enabled { get; private set; }
    public string Provider { get; private set; } = NetgsmProvider;
    /// <summary>Netgsm subscriber number (usercode), e.g. 850xxxxxxx.</summary>
    public string UserCode { get; private set; } = string.Empty;
    public string? ProtectedPassword { get; private set; }
    /// <summary>The approved sender name (msgheader), e.g. ONALSITE.</summary>
    public string SenderName { get; private set; } = string.Empty;
    public DateTime UpdatedAt { get; private set; }
    public Guid? UpdatedByUserId { get; private set; }

    public bool IsComplete => !string.IsNullOrWhiteSpace(UserCode) && !string.IsNullOrWhiteSpace(ProtectedPassword) && !string.IsNullOrWhiteSpace(SenderName);

    public static TextMessagingSettings CreateEmpty() => new();

    public void Update(bool enabled, string userCode, string senderName, string? protectedPassword, DateTime now, Guid? actor)
    {
        UserCode = userCode.Trim(); SenderName = senderName.Trim().ToUpperInvariant();
        if (protectedPassword is not null) ProtectedPassword = protectedPassword;
        Enabled = enabled && IsComplete; UpdatedAt = now; UpdatedByUserId = actor;
    }
}
