namespace EduPlatform.Shared.Contracts.Events;

/// <summary>
/// OnAl Site Takip (plan section 3): an e-mail to a resident, manager or invitee. Site Takip decides whether, to whom and
/// what; notification-service lays it out and sends it with the site's name as sender.
/// </summary>
public sealed record SiteManagementEmailRequestedV1(
    Guid EmailId,
    Guid? PropertyId,
    string SiteName,
    string RecipientEmail,
    string Subject,
    string Title,
    IReadOnlyList<string> Paragraphs,
    string? ActionUrl,
    string? ActionText,
    string PreferencesUrl,
    /// <summary>28.11.2026: answers to contact messages reply to the company address. Null: the platform's own.</summary>
    string? ReplyTo = null);

/// <summary>
/// OnAl Site Takip (28.11.2026): an SMS to a resident. Site Takip has already applied the site's SMS switches, its
/// monthly allowance and the user's choice, and keeps <paramref name="Body"/> to one message (at most 155 characters).
/// notification-service sends it through the platform's Netgsm account as an informational (non-commercial) message.
/// </summary>
public sealed record SiteManagementTextRequestedV1(
    Guid TextId,
    Guid PropertyId,
    Guid RecipientUserId,
    string RecipientPhone,
    string Body);
