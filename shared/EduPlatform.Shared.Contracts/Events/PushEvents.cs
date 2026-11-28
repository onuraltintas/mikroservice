namespace EduPlatform.Shared.Contracts.Events;

/// <summary>
/// A phone notification for some users of one app (28.11.2026: push lives in notification-service for every product).
/// <paramref name="App"/> names the mobile app and so the Firebase project it goes through (e.g. "site-takip").
/// The product decides who, what and when: <paramref name="NotBeforeUtc"/> holds a message back (quiet hours).
/// <paramref name="Link"/> is the in-app address opened on tap (sent in the data as "link").
/// </summary>
public sealed record PushNotificationRequestedV1(
    Guid PushId,
    string App,
    IReadOnlyList<Guid> UserIds,
    string Title,
    string Body,
    string? Link = null,
    IReadOnlyDictionary<string, string>? Data = null,
    DateTimeOffset? NotBeforeUtc = null);
