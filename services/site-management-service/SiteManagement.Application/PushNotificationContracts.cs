using System.Text.Json;
using SiteManagement.Domain;

namespace SiteManagement.Application;

public sealed record RegisterDeviceTokenRequest(
    string PushToken,
    DevicePlatform Platform = DevicePlatform.Android,
    string? DeviceName = null);

public sealed record DeviceTokenDto(
    Guid Id,
    DevicePlatform Platform,
    string? DeviceName,
    bool IsActive,
    DateTimeOffset LastSeenAtUtc);

/// <summary>
/// Admin Panel'e dönen güvenli push yapılandırma özeti (PrivateKey asla dönülmez).
/// </summary>
public sealed record PushProviderConfigDto(
    string ProviderKey,
    bool IsEnabled,
    string? ProjectId,
    string? ClientEmail,
    bool HasPrivateKey,
    int ActiveDeviceCount,
    DateTimeOffset? UpdatedAtUtc);

/// <summary>
/// Sistem Yöneticisinin Admin Panelden Firebase Service Account JSON'ı veya alanları tek tek kaydetmesi için sözleşme.
/// </summary>
public sealed record UpsertPushProviderConfigRequest(
    bool IsEnabled,
    string? ServiceAccountJson = null,
    string? ProjectId = null,
    string? ClientEmail = null,
    string? PrivateKey = null);

public sealed record SendTestPushRequest(
    string? TargetToken,
    string? Title,
    string? Body);

public sealed record PushDispatchResult(
    bool Succeeded,
    int SentCount,
    int FailedCount,
    string StatusMessage);

public sealed record PushMessagePayload(
    string Title,
    string Body,
    IReadOnlyDictionary<string, string>? Data = null);

public interface IMobilePushProvider
{
    string ProviderKey { get; }
    Task<PushDispatchResult> SendAsync(
        string projectId,
        string clientEmail,
        string privateKeyPem,
        IReadOnlyList<string> deviceTokens,
        PushMessagePayload message,
        CancellationToken ct);
}

public static class FirebaseServiceAccountParser
{
    public static (bool Ok, string? Error, string? ProjectId, string? ClientEmail, string? PrivateKey) Parse(
        UpsertPushProviderConfigRequest req)
    {
        if (!string.IsNullOrWhiteSpace(req.ServiceAccountJson))
        {
            try
            {
                using var doc = JsonDocument.Parse(req.ServiceAccountJson);
                var root = doc.RootElement;
                var projectId = root.TryGetProperty("project_id", out var p) ? p.GetString()?.Trim() : null;
                var clientEmail = root.TryGetProperty("client_email", out var c) ? c.GetString()?.Trim() : null;
                var privateKey = root.TryGetProperty("private_key", out var k) ? k.GetString()?.Trim() : null;

                if (string.IsNullOrWhiteSpace(projectId) || string.IsNullOrWhiteSpace(clientEmail) || string.IsNullOrWhiteSpace(privateKey))
                    return (false, "Firebase Service Account JSON içinde project_id, client_email ve private_key alanları zorunludur.", null, null, null);

                return (true, null, projectId, clientEmail, privateKey.Replace("\\n", "\n"));
            }
            catch (JsonException)
            {
                return (false, "Geçerli bir Firebase Service Account JSON formatı girin.", null, null, null);
            }
        }

        var pid = req.ProjectId?.Trim();
        var email = req.ClientEmail?.Trim();
        var key = req.PrivateKey?.Trim()?.Replace("\\n", "\n");

        if (req.IsEnabled && (string.IsNullOrWhiteSpace(pid) || string.IsNullOrWhiteSpace(email)))
            return (false, "Push bildirimlerini etkinleştirmek için Project ID ve Client Email zorunludur.", null, null, null);

        return (true, null, pid, email, string.IsNullOrWhiteSpace(key) ? null : key);
    }
}
