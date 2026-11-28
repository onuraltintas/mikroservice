namespace Notification.Application.Configuration;

/// <summary>
/// Roadmap O9: SMS / WhatsApp sending. Off until a provider (e.g. Netgsm, WhatsApp Business) is chosen and connected;
/// while off, opted-in messages are only recorded as suppressed (masked number, no text).
/// </summary>
public sealed class TextMessagingOptions
{
    public const string SectionName = "TextMessaging";
    public bool Enabled { get; set; }
    public string? Provider { get; set; }
    /// <summary>
    /// 28.11.2026: the consumer types whose texts may really go out (e.g. ["SiteManagementText"]); empty means all.
    /// Products whose users opted in while sending was off stay suppressed until they are listed here.
    /// </summary>
    public string[] Consumers { get; set; } = [];
    /// <summary>A text not sent within this time is dropped: a reminder that arrives a day late does more harm than good.</summary>
    public int MaxAgeHours { get; set; } = 24;

    public bool Sends(string consumerType) => Enabled && (Consumers.Length == 0 || Consumers.Contains(consumerType, StringComparer.Ordinal));
}
