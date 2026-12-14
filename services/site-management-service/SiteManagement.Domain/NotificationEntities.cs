namespace SiteManagement.Domain;

/// <summary>Plan section 3: the in-app notification box (bell) of a user.</summary>
public sealed class NotificationPreference
{
    public Guid Id { get; set; }
    public Guid UserId { get; set; }
    /// <summary>Categories the user turned push off for, e.g. ["duyuru","kargo"]. Mandatory finance messages ignore it.</summary>
    public string PushOffJson { get; set; } = "[]";
    public string EmailOffJson { get; set; } = "[]";
    /// <summary>Categories the user does not want by SMS. SMS is an extra channel, so even finance messages can be turned off.</summary>
    public string SmsOffJson { get; set; } = "[]";
    public bool QuietHours { get; set; } = true;
    public DateTimeOffset UpdatedAtUtc { get; set; }
}

public enum BroadcastTarget
{
    Everyone = 1,
    Blocks = 2,
    Units = 3,
    Debtors = 4,
    Owners = 5,
    Tenants = 6,
    Staff = 7
}

/// <summary>Plan section 3: a manager's message to residents, sent now or at a time.</summary>
public sealed class Broadcast
{
    public Guid Id { get; set; }
    public Guid PropertyId { get; set; }
    public BroadcastTarget Target { get; set; }
    public string TargetIdsJson { get; set; } = "[]";
    public string Title { get; set; } = string.Empty;
    public string Body { get; set; } = string.Empty;
    public bool Push { get; set; } = true;
    public bool Email { get; set; }
    public bool Sms { get; set; }
    public bool AlsoAnnouncement { get; set; }
    public DateTimeOffset ScheduledAtUtc { get; set; }
    public DateTimeOffset? SentAtUtc { get; set; }
    public int RecipientCount { get; set; }
    public Guid CreatedByUserId { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; }
}

public enum NotificationEventKind
{
    ChargesPublished = 1,
    PaymentRecorded = 2,
    NoticeCreated = 3,
    NoticeRejected = 4,
    InvitationCreated = 5
}

/// <summary>
/// A notification to send, written in the same transaction as the finance change that causes it, so nothing is lost
/// if the process stops; the dispatcher sends and deletes it.
/// </summary>
public sealed class NotificationOutboxItem
{
    public Guid Id { get; set; }
    public Guid PropertyId { get; set; }
    public NotificationEventKind Kind { get; set; }
    public Guid RefId { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; }
    public int Attempts { get; set; }
}

public enum BudgetLineKind
{
    Income = 1,
    Expense = 2
}

/// <summary>Plan section 6: the yearly budget the general assembly approves; actuals are compared with it.</summary>
public sealed class BudgetLine
{
    public Guid Id { get; set; }
    public Guid PropertyId { get; set; }
    public int Year { get; set; }
    public BudgetLineKind Kind { get; set; }
    /// <summary>Income: a charge type code (AIDAT, ISINMA...). Expense: an expense category as written on expenses.</summary>
    public string Category { get; set; } = string.Empty;
    public long PlannedMinorUnits { get; set; }
    public DateTimeOffset UpdatedAtUtc { get; set; }
}

/// <summary>One SMS handed to notification-service; counts against the site's monthly allowance (Istanbul calendar month).</summary>
public sealed class SmsDispatch
{
    public Guid Id { get; set; }
    public Guid PropertyId { get; set; }
    public Guid UserId { get; set; }
    /// <summary>before, overdue, payment or broadcast.</summary>
    public string Kind { get; set; } = string.Empty;
    /// <summary>yyyyMM in Europe/Istanbul, e.g. 202611.</summary>
    public int Month { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; }
}

/// <summary>
/// 14.12.2026: every message the site sent to a resident (push, e-mail or SMS), shown on the unit card. The address is
/// kept masked; the text itself is not stored.
/// </summary>
public sealed class MessageLog
{
    public Guid Id { get; set; }
    public Guid PropertyId { get; set; }
    public Guid? UnitId { get; set; }
    public Guid? OccupancyId { get; set; }
    public Guid? UserId { get; set; }
    /// <summary>push, email or sms.</summary>
    public string Channel { get; set; } = string.Empty;
    /// <summary>Masked phone or e-mail ("0532 *** ** 45", "a***@ornek.com"); empty for push.</summary>
    public string Recipient { get; set; } = string.Empty;
    public string Category { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public DateTimeOffset CreatedAtUtc { get; set; }
}

/// <summary>
/// 14.12.2026: a personal payment link for one resident, sent in a reminder. Whoever holds it sees that resident's open
/// charges and can pay them by card or see the site's IBAN; only its hash is stored and it expires.
/// </summary>
public sealed class PaymentLink
{
    public Guid Id { get; set; }
    public Guid PropertyId { get; set; }
    public Guid OccupancyId { get; set; }
    public string TokenHash { get; set; } = string.Empty;
    public DateTimeOffset ExpiresAtUtc { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; }
    public DateTimeOffset? LastOpenedAtUtc { get; set; }
}
