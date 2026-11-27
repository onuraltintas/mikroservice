namespace SiteManagement.Domain;

public enum PaymentNoticeStatus
{
    Pending = 1,
    Approved = 2,
    Rejected = 3
}

/// <summary>Plan 2.6b: a resident's "I paid by bank transfer" notice, with an optional receipt (dekont).</summary>
public sealed class PaymentNotice
{
    public Guid Id { get; set; }
    public Guid PropertyId { get; set; }
    public Guid UnitId { get; set; }
    public Guid SubmittedByUserId { get; set; }
    public Guid FinancialAccountId { get; set; }
    public long AmountMinorUnits { get; set; }
    public DateOnly TransferDate { get; set; }
    public string SenderName { get; set; } = string.Empty;
    public string? Note { get; set; }
    public string ChargeIdsJson { get; set; } = "[]";
    public string? ReceiptPath { get; set; }
    public string? ReceiptContentType { get; set; }
    public string? ReceiptFileName { get; set; }
    public PaymentNoticeStatus Status { get; set; } = PaymentNoticeStatus.Pending;
    public string? RejectionReason { get; set; }
    public Guid? PaymentLedgerEntryId { get; set; }
    public Guid? StatementLineId { get; set; }
    public Guid? ReviewedByUserId { get; set; }
    public DateTimeOffset? ReviewedAtUtc { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; }
}
