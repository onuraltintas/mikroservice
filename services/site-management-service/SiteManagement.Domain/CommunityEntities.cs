namespace SiteManagement.Domain;

public enum TicketStatus
{
    Open = 1,
    InProgress = 2,
    Resolved = 3,
    Closed = 4
}

public sealed class Announcement
{
    public Guid Id { get; set; }
    public Guid PropertyId { get; set; }
    public string Title { get; set; } = string.Empty;
    public string Content { get; set; } = string.Empty;
    public bool IsPinned { get; set; }
    public Guid CreatedByUserId { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; }
    /// <summary>Set on the one announcement that publishes a general meeting's decisions.</summary>
    public Guid? GeneralMeetingId { get; set; }
}

public sealed class MaintenanceTicket
{
    public Guid Id { get; set; }
    public Guid PropertyId { get; set; }
    public Guid? UnitId { get; set; }
    public Guid CreatedByUserId { get; set; }
    public string Category { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public bool HasPhotoAttachment { get; set; }
    public TicketStatus Status { get; set; } = TicketStatus.Open;
    public string? ManagerNote { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; }
    public DateTimeOffset UpdatedAtUtc { get; set; }
}

/// <summary>15.12.2026: a message on a request, from the resident who opened it or from the site's management or staff.</summary>
public sealed class TicketComment
{
    public Guid Id { get; set; }
    public Guid PropertyId { get; set; }
    public Guid TicketId { get; set; }
    public Guid AuthorUserId { get; set; }
    public string AuthorName { get; set; } = string.Empty;
    public bool FromManagement { get; set; }
    public string Body { get; set; } = string.Empty;
    public DateTimeOffset CreatedAtUtc { get; set; }
}

/// <summary>15.12.2026: a photo on a request (JPEG or PNG, scanned before it is stored).</summary>
public sealed class TicketPhoto
{
    public Guid Id { get; set; }
    public Guid PropertyId { get; set; }
    public Guid TicketId { get; set; }
    public string ContentType { get; set; } = string.Empty;
    public long SizeBytes { get; set; }
    public string StorageRelativePath { get; set; } = string.Empty;
    public string Sha256Hex { get; set; } = string.Empty;
    public Guid UploadedByUserId { get; set; }
    public DateTimeOffset UploadedAtUtc { get; set; }
}
