namespace SiteManagement.Domain;

public sealed class CmsPageContent
{
    public Guid Id { get; set; }
    public string SectionKey { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string? Subtitle { get; set; }
    public string PayloadJson { get; set; } = "{}";
    public bool IsPublished { get; set; } = true;
    public int DisplayOrder { get; set; }
    public DateTimeOffset UpdatedAtUtc { get; set; }
}

public sealed class ContactInquiry
{
    public Guid Id { get; set; }
    public string FullName { get; set; } = string.Empty;
    public string Email { get; set; } = string.Empty;
    public string? PhoneNumber { get; set; }
    public string? PropertyName { get; set; }
    public int? EstimatedUnitCount { get; set; }
    public string Message { get; set; } = string.Empty;
    public bool IsReviewed { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; }
}
