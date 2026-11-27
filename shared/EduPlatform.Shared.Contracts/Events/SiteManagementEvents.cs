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
    string PreferencesUrl);
