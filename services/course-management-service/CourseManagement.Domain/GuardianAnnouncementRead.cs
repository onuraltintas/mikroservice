namespace CourseManagement.Domain;

/// <summary>
/// A guardian opened an announcement in their panel (veli planı Aşama 4, 18.12.2026). One row per account and
/// announcement; the panel shows what is still unread. The e-mail itself is unaffected.
/// </summary>
public sealed class GuardianAnnouncementRead
{
    private GuardianAnnouncementRead() { }

    public Guid WorkspaceId { get; private set; }
    public Guid AnnouncementId { get; private set; }
    public Guid UserId { get; private set; }
    public DateTimeOffset ReadAt { get; private set; }

    public static GuardianAnnouncementRead Create(Guid workspaceId, Guid announcementId, Guid userId, DateTimeOffset now)
    {
        if (workspaceId == Guid.Empty || announcementId == Guid.Empty || userId == Guid.Empty)
            throw new ArgumentException("Workspace, announcement and user are required.");
        return new GuardianAnnouncementRead { WorkspaceId = workspaceId, AnnouncementId = announcementId, UserId = userId, ReadAt = now };
    }
}
