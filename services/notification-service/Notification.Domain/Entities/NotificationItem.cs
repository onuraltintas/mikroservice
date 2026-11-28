namespace Notification.Domain.Entities;

public class NotificationItem
{
    public Guid Id { get;  set; }
    public Guid UserId { get;  set; }
    public string Title { get;  set; } = string.Empty;
    public string Message { get;  set; } = string.Empty;
    public string Type { get;  set; } = "Info"; // Invitation, System, etc.
    public bool IsRead { get;  set; }
    public DateTime CreatedAt { get;  set; }
    public string? RelatedEntityId { get; set; } // e.g. InvitationId
    /// <summary>28.11.2026: product inbox key (e.g. "site-takip"); null = the platform's own inbox.</summary>
    public string? App { get; set; }
    /// <summary>Narrows the item inside the product (Site Takip: site id).</summary>
    public string? Scope { get; set; }
    public string? Category { get; set; }
    public string? Link { get; set; }
    /// <summary>Copies of one broadcast share it, so the sender can count reads.</summary>
    public Guid? GroupId { get; set; }
    public DateTime? ReadAt { get; set; }

    public NotificationItem() { }

    public static NotificationItem Create(
        Guid userId,
        string title,
        string message,
        string type,
        string? relatedEntityId = null,
        Guid? id = null)
        {
        return new NotificationItem
        {
            Id = id ?? Guid.NewGuid(),
            UserId = userId,
            Title = title,
            Message = message,
            Type = type,
            IsRead = false,
            CreatedAt = DateTime.UtcNow,
            RelatedEntityId = relatedEntityId
        };
    }

    public static NotificationItem ForApp(Guid id, string app, Guid userId, string category, string title, string message,
        string? link, string? scope, Guid? groupId, DateTime now) => new()
    {
        Id = id, App = app, UserId = userId, Category = category, Type = category, Title = title, Message = message, Link = link,
        Scope = scope, GroupId = groupId, CreatedAt = now
    };

    public void MarkAsRead(DateTime? now = null)
    {
        if (IsRead) return;
        IsRead = true;
        ReadAt = now ?? DateTime.UtcNow;
    }
}
