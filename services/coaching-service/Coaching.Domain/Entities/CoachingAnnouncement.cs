using EduPlatform.Shared.Kernel.Primitives;

namespace Coaching.Domain.Entities;

/// <summary>
/// User decision 17.12.2026: an institution's one-way announcement to the parents of its students. The recipients are the
/// parents linked when it was sent; a parent who joins later does not receive older announcements.
/// </summary>
public sealed class CoachingAnnouncement : Entity
{
    public const int MaxTitleLength = 120;
    public const int MaxBodyLength = 4000;
    public Guid InstitutionId { get; private set; }
    /// <summary>The admin who sent it; the institution's id once that admin was erased.</summary>
    public Guid SentByUserId { get; private set; }
    public string Title { get; private set; } = string.Empty;
    public string Body { get; private set; } = string.Empty;
    public DateTime SentAt { get; private set; }
    public int RecipientCount { get; private set; }

    private CoachingAnnouncement() { }

    /// <param name="id">Chosen by the sender's screen, so a repeated request cannot send it twice.</param>
    public static CoachingAnnouncement Create(Guid id, Guid institutionId, Guid sentByUserId, string? title, string? body, int recipientCount, DateTime now)
    {
        var heading = (title ?? string.Empty).Trim(); var text = (body ?? string.Empty).Trim();
        if (heading.Length == 0) throw new ArgumentException("Duyuru başlığı yazın.");
        if (heading.Length > MaxTitleLength) throw new ArgumentException($"Başlık en fazla {MaxTitleLength} karakter olabilir.");
        if (text.Length == 0) throw new ArgumentException("Duyuru metni yazın.");
        if (text.Length > MaxBodyLength) throw new ArgumentException($"Duyuru en fazla {MaxBodyLength} karakter olabilir.");
        if (heading.Any(char.IsControl) || text.Any(c => char.IsControl(c) && c is not ('\n' or '\r' or '\t'))) throw new ArgumentException("Duyuruda geçersiz karakter var.");
        if (id == Guid.Empty || institutionId == Guid.Empty || sentByUserId == Guid.Empty || recipientCount < 1 || now.Kind != DateTimeKind.Utc)
            throw new ArgumentException("Geçersiz duyuru.");
        return new() { Id = id, InstitutionId = institutionId, SentByUserId = sentByUserId, Title = heading, Body = text, RecipientCount = recipientCount,
            SentAt = now, CreatedAt = now };
    }

    public void ReplaceSender() => SentByUserId = InstitutionId;
}

public sealed class CoachingAnnouncementRecipient
{
    public Guid AnnouncementId { get; private set; }
    public Guid ParentUserId { get; private set; }
    public DateTime? ReadAt { get; private set; }

    private CoachingAnnouncementRecipient() { }

    public static CoachingAnnouncementRecipient Create(Guid announcementId, Guid parentUserId) =>
        new() { AnnouncementId = announcementId, ParentUserId = parentUserId };

    public void MarkRead(DateTime now) => ReadAt ??= now;
}
