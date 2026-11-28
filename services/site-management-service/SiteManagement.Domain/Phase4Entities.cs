namespace SiteManagement.Domain;

public sealed class PaymentWebhookLog
{
    public Guid Id { get; set; }
    public string ProviderKey { get; set; } = string.Empty;
    public string ExternalEventId { get; set; } = string.Empty;
    public Guid? PaymentIntentId { get; set; }
    public string Status { get; set; } = string.Empty;
    public DateTimeOffset ProcessedAtUtc { get; set; }
}

public sealed class ReminderDispatchLog
{
    public Guid Id { get; set; }
    public Guid PropertyId { get; set; }
    public Guid LedgerEntryId { get; set; }
    public string ReminderKind { get; set; } = string.Empty; // "BeforeDue3Days", "OnDueDate", "Overdue"
    public DateTimeOffset DispatchedAtUtc { get; set; }
}
