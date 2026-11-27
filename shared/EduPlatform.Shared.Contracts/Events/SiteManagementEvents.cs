namespace EduPlatform.Shared.Contracts.Events;

/// <summary>
/// KVKK uyumlu: bildirim olayında tutar veya komşu borcu taşınmaz.
/// </summary>
public sealed record SiteManagementDueReminderEvent(
    Guid PropertyId,
    Guid? UnitId,
    Guid LedgerEntryId,
    string ReminderKind,
    DateOnly DueDate,
    DateTimeOffset OccurredAtUtc);

public sealed record SiteManagementOnlinePaymentSucceededEvent(
    Guid PropertyId,
    Guid UnitId,
    Guid PaymentIntentId,
    long AmountMinorUnits,
    string ProviderKey,
    DateTimeOffset OccurredAtUtc);
