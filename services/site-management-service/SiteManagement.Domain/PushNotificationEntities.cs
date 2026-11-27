namespace SiteManagement.Domain;

public enum DevicePlatform
{
    Android = 1,
    Ios = 2,
    Web = 3
}

/// <summary>
/// Kullanıcının mobil (Android/iOS) veya web push bildirim token kaydı.
/// </summary>
public sealed class MobileDeviceToken
{
    public Guid Id { get; set; }
    public Guid IdentityUserId { get; set; }
    public DevicePlatform Platform { get; set; } = DevicePlatform.Android;
    public string PushToken { get; set; } = string.Empty;
    public string? DeviceName { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTimeOffset LastSeenAtUtc { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; }
}

/// <summary>
/// Sistem Yöneticisinin Admin Panelden girdiği şifreli Push sağlayıcı (Firebase FCM v1) yapılandırması.
/// PrivateKey hiçbir zaman düz metin olarak saklanmaz veya istemciye geri döndürülmez.
/// </summary>
public sealed class PushProviderConfig
{
    public Guid Id { get; set; }
    public string ProviderKey { get; set; } = "fcm";
    public bool IsEnabled { get; set; }
    public string? ProjectId { get; set; }
    public string? ClientEmail { get; set; }
    public string? ProtectedPrivateKey { get; set; }
    public Guid? UpdatedByUserId { get; set; }
    public DateTimeOffset UpdatedAtUtc { get; set; }
}
