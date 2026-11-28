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
