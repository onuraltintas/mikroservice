using System.Text.RegularExpressions;

namespace Notification.Domain.Entities;

/// <summary>
/// 28.11.2026: a mobile app that receives push through its own Firebase project (FCM HTTP v1), e.g. "site-takip" or
/// "maxkoc". The system admin sets it in the admin panel; the service account's private key is kept encrypted.
/// </summary>
public sealed partial class PushApp
{
    public string Key { get; private set; } = string.Empty;
    public string Name { get; private set; } = string.Empty;
    public bool Enabled { get; private set; }
    public string? ProjectId { get; private set; }
    public string? ClientEmail { get; private set; }
    public string? ProtectedPrivateKey { get; private set; }
    /// <summary>17.12.2026: an older app asks its user to update. Null: every version may be used.</summary>
    public string? MinimumAndroidVersion { get; private set; }
    public string? MinimumIosVersion { get; private set; }
    public DateTime UpdatedAt { get; private set; }
    public Guid? UpdatedByUserId { get; private set; }
    private PushApp() { }

    public bool IsComplete => !string.IsNullOrWhiteSpace(ProjectId) && !string.IsNullOrWhiteSpace(ClientEmail) && !string.IsNullOrWhiteSpace(ProtectedPrivateKey);

    public static bool IsValidKey(string? key) => key is not null && KeyPattern().IsMatch(key);

    public static PushApp Create(string key, string name, DateTime now)
    {
        if (!IsValidKey(key)) throw new ArgumentException("Uygulama anahtarı küçük harf, rakam ve tireden oluşmalı (2-40 karakter).", nameof(key));
        return new PushApp { Key = key, Name = string.IsNullOrWhiteSpace(name) ? key : name.Trim(), UpdatedAt = now };
    }

    public void Update(string name, bool enabled, string? projectId, string? clientEmail, string? protectedPrivateKey, DateTime now, Guid? actor)
    {
        if (!string.IsNullOrWhiteSpace(name)) Name = name.Trim();
        if (projectId is not null) ProjectId = projectId.Trim();
        if (clientEmail is not null) ClientEmail = clientEmail.Trim();
        if (protectedPrivateKey is not null) ProtectedPrivateKey = protectedPrivateKey;
        Enabled = enabled && IsComplete; UpdatedAt = now; UpdatedByUserId = actor;
    }

    /// <summary>Null keeps the stored version, an empty text removes the limit.</summary>
    public void SetMinimumVersions(string? android, string? ios)
    {
        if (android is not null) MinimumAndroidVersion = Clean(android);
        if (ios is not null) MinimumIosVersion = Clean(ios);

        static string? Clean(string value) => string.IsNullOrWhiteSpace(value) ? null
            : ParseVersion(value) is not null ? value.Trim()
            : throw new ArgumentException("Sürüm 1.2.0 biçiminde olmalı.");
    }

    /// <summary>An unknown version is never asked to update, so a mistake cannot lock anyone out.</summary>
    public bool RequiresUpdate(PushPlatform platform, string? version) =>
        ParseVersion(version) is { } current && ParseVersion(MinimumVersion(platform)) is { } minimum && current < minimum;

    public string? MinimumVersion(PushPlatform platform) => platform switch
    {
        PushPlatform.Android => MinimumAndroidVersion,
        PushPlatform.Ios => MinimumIosVersion,
        _ => null
    };

    private static Version? ParseVersion(string? value) =>
        value is not null && VersionPattern().IsMatch(value.Trim()) ? Version.Parse(value.Trim()) : null;

    [GeneratedRegex(@"^\d{1,5}\.\d{1,5}\.\d{1,5}$", RegexOptions.ECMAScript)]
    private static partial Regex VersionPattern();

    [GeneratedRegex("^[a-z0-9][a-z0-9-]{1,39}$")]
    private static partial Regex KeyPattern();
}

public enum PushPlatform
{
    Android = 1,
    Ios = 2,
    Web = 3
}

/// <summary>One phone (FCM registration token) of a user in one app. A token the provider rejects is switched off.</summary>
public sealed class PushDevice
{
    public Guid Id { get; private set; }
    public Guid UserId { get; private set; }
    public string App { get; private set; } = string.Empty;
    public PushPlatform Platform { get; private set; }
    public string Token { get; private set; } = string.Empty;
    public string? DeviceName { get; private set; }
    public bool IsActive { get; private set; }
    public DateTime CreatedAt { get; private set; }
    public DateTime LastSeenAt { get; private set; }
    private PushDevice() { }

    public static PushDevice Register(Guid userId, string app, PushPlatform platform, string token, string? deviceName, DateTime now) => new()
    {
        Id = Guid.NewGuid(), UserId = userId, App = app, Platform = platform, Token = token, DeviceName = Name(deviceName),
        IsActive = true, CreatedAt = now, LastSeenAt = now
    };

    /// <summary>The same phone signing in as another user moves to that user (a phone has one owner at a time).</summary>
    public void Refresh(Guid userId, PushPlatform platform, string? deviceName, DateTime now)
    {
        UserId = userId; Platform = platform; DeviceName = Name(deviceName) ?? DeviceName; IsActive = true; LastSeenAt = now;
    }

    public void Deactivate() => IsActive = false;

    private static string? Name(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim()[..Math.Min(value.Trim().Length, 100)];
}

public enum PushDeliveryStatus
{
    Pending = 0,
    Processing = 1,
    Sent = 2,
    /// <summary>Not sent and not tried again: the app is off, the user has no phone, or every try failed.</summary>
    Failed = 3,
    /// <summary>The user has no active phone in this app.</summary>
    NoDevice = 4
}

/// <summary>One push message to one user; the unique push/user key makes a redelivered event queue it once.</summary>
public sealed class PushDelivery
{
    public Guid Id { get; private set; }
    public Guid PushId { get; private set; }
    public string App { get; private set; } = string.Empty;
    public Guid UserId { get; private set; }
    public string Title { get; private set; } = string.Empty;
    public string Body { get; private set; } = string.Empty;
    public string DataJson { get; private set; } = "{}";
    public PushDeliveryStatus Status { get; private set; }
    public int AttemptCount { get; private set; }
    public int SentCount { get; private set; }
    public DateTime CreatedAt { get; private set; }
    public DateTime NextAttemptAt { get; private set; }
    public DateTime? SentAt { get; private set; }
    public DateTime? LeaseUntil { get; private set; }
    public Guid? LeaseToken { get; private set; }
    public string? LastError { get; private set; }
    private PushDelivery() { }

    public static PushDelivery Create(Guid pushId, string app, Guid userId, string title, string body, string dataJson, DateTime now, DateTime notBefore) => new()
    {
        Id = Guid.NewGuid(), PushId = pushId, App = app, UserId = userId, Title = Cut(title, 200), Body = Cut(body, 1000), DataJson = dataJson,
        Status = PushDeliveryStatus.Pending, CreatedAt = now, NextAttemptAt = notBefore < now ? now : notBefore
    };

    public Guid Claim(DateTime leaseUntil)
    {
        if (Status is not (PushDeliveryStatus.Pending or PushDeliveryStatus.Processing)) throw new InvalidOperationException("Only a waiting push can be claimed.");
        Status = PushDeliveryStatus.Processing; LeaseUntil = leaseUntil; LeaseToken = Guid.NewGuid();
        return LeaseToken.Value;
    }

    public void MarkSent(DateTime now, int devices) => Finish(PushDeliveryStatus.Sent, null, now, devices);
    public void MarkNoDevice(DateTime now) => Finish(PushDeliveryStatus.NoDevice, null, now, 0);
    public void MarkFailed(string error) => Finish(PushDeliveryStatus.Failed, error, null, 0);

    public void MarkRetry(string error, DateTime nextAttemptAt)
    {
        Status = PushDeliveryStatus.Pending; AttemptCount++; LastError = Cut(error, 500); NextAttemptAt = nextAttemptAt; LeaseUntil = null; LeaseToken = null;
    }

    private void Finish(PushDeliveryStatus status, string? error, DateTime? sentAt, int devices)
    {
        Status = status; AttemptCount++; LastError = error is null ? null : Cut(error, 500); SentAt = sentAt; SentCount = devices;
        LeaseUntil = null; LeaseToken = null;
        // The text is not needed once the message is done.
        Title = string.Empty; Body = string.Empty; DataJson = "{}";
    }

    private static string Cut(string value, int max) => value.Length <= max ? value : value[..max];
}
