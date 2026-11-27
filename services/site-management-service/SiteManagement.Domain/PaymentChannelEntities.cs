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

/// <summary>Plan 2.6a: the site's own card acquirer (iyzico or PayTR). Secrets are stored encrypted.</summary>
public sealed class PropertyCardSettings
{
    public Guid Id { get; set; }
    public Guid PropertyId { get; set; }
    public string ProviderKey { get; set; } = "iyzico";
    public bool IsEnabled { get; set; }
    public bool TestMode { get; set; } = true;
    /// <summary>iyzico API key / PayTR merchant id.</summary>
    public string? MerchantIdOrApiKey { get; set; }
    /// <summary>iyzico secret key / PayTR merchant key (protected).</summary>
    public string? ProtectedSecret { get; set; }
    /// <summary>PayTR merchant salt (protected); unused for iyzico.</summary>
    public string? ProtectedSalt { get; set; }
    public decimal CommissionPercent { get; set; }
    public bool PassCommissionToResident { get; set; }
    public long MinAmountMinorUnits { get; set; } = 100;
    public Guid? SettlementAccountId { get; set; }
    public Guid? UpdatedByUserId { get; set; }
    public DateTimeOffset UpdatedAtUtc { get; set; }
}
