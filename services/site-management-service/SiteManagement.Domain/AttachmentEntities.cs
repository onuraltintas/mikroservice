namespace SiteManagement.Domain;

public sealed class ExpenseAttachment
{
    public Guid Id { get; set; }
    public Guid PropertyId { get; set; }
    public Guid ExpenseRecordId { get; set; }
    public string OriginalFileName { get; set; } = string.Empty;
    public string ContentType { get; set; } = string.Empty;
    public long SizeBytes { get; set; }
    public string StorageRelativePath { get; set; } = string.Empty;
    public string Sha256Hex { get; set; } = string.Empty;
    public Guid UploadedByUserId { get; set; }
    public DateTimeOffset UploadedAtUtc { get; set; }
}

/// <summary>
/// 15.12.2026: a bank receipt (dekont) the manager attached to a payment taken by hand or by transfer. The bank keeps the
/// original, so the copy here is removed after the retention period.
/// </summary>
public sealed class PaymentReceiptFile
{
    public Guid Id { get; set; }
    public Guid PropertyId { get; set; }
    public Guid LedgerEntryId { get; set; }
    public string OriginalFileName { get; set; } = string.Empty;
    public string ContentType { get; set; } = string.Empty;
    public long SizeBytes { get; set; }
    public string StorageRelativePath { get; set; } = string.Empty;
    public Guid UploadedByUserId { get; set; }
    public DateTimeOffset UploadedAtUtc { get; set; }
}
