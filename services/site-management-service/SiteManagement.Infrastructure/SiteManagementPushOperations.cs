using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;
using SiteManagement.Application;
using SiteManagement.Domain;

namespace SiteManagement.Infrastructure;

public interface ISiteManagementPushOperations
{
    Task<DeviceTokenDto> RegisterDeviceAsync(Guid identityUserId, RegisterDeviceTokenRequest req, CancellationToken ct);
    Task<bool> UnregisterDeviceAsync(Guid identityUserId, string pushToken, CancellationToken ct);
    Task<PushProviderConfigDto> GetAdminPushConfigAsync(CancellationToken ct);
    Task<(bool Succeeded, string? Error, PushProviderConfigDto? Config)> UpsertAdminPushConfigAsync(
        UpsertPushProviderConfigRequest req, Guid adminUserId, CancellationToken ct);
    Task<PushDispatchResult> SendPushToUserAsync(Guid targetIdentityUserId, PushMessagePayload payload, CancellationToken ct);
    Task<PushDispatchResult> SendTestPushAsync(Guid adminUserId, SendTestPushRequest req, CancellationToken ct);
}

/// <summary>
/// Ekstra ağır SDK gerektirmeyen modern FCM HTTP v1 API push göndericisi.
/// RS256 Service Account JWT -> Google OAuth2 Access Token -> FCM v1 messages:send.
/// </summary>
public sealed class FcmMobilePushProvider(
    HttpClient httpClient,
    IMemoryCache cache,
    ILogger<FcmMobilePushProvider> logger) : IMobilePushProvider
{
    public string ProviderKey => "fcm";

    public async Task<PushDispatchResult> SendAsync(
        string projectId,
        string clientEmail,
        string privateKeyPem,
        IReadOnlyList<string> deviceTokens,
        PushMessagePayload message,
        CancellationToken ct)
    {
        if (deviceTokens.Count == 0)
            return new PushDispatchResult(true, 0, 0, "Gönderilecek aktif cihaz bulunamadı.");

        string accessToken;
        try
        {
            accessToken = await GetGoogleAccessTokenAsync(projectId, clientEmail, privateKeyPem, ct);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "FCM OAuth2 token acquisition failed for project {ProjectId}.", projectId);
            return new PushDispatchResult(false, 0, deviceTokens.Count, $"Firebase kimlik doğrulaması başarısız: {ex.Message}");
        }

        var endpoint = $"https://fcm.googleapis.com/v1/projects/{Uri.EscapeDataString(projectId)}/messages:send";
        var sent = 0;
        var failed = 0;

        foreach (var token in deviceTokens)
        {
            using var req = new HttpRequestMessage(HttpMethod.Post, endpoint);
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
            req.Content = JsonContent.Create(new
            {
                message = new
                {
                    token,
                    notification = new { title = message.Title, body = message.Body },
                    data = message.Data ?? new Dictionary<string, string>()
                }
            });

            try
            {
                using var resp = await httpClient.SendAsync(req, ct);
                if (resp.IsSuccessStatusCode) sent++;
                else failed++;
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "FCM send failed for one device token.");
                failed++;
            }
        }

        return new PushDispatchResult(
            failed == 0,
            sent,
            failed,
            failed == 0 ? $"{sent} cihaza push bildirimi gönderildi." : $"{sent} başarılı, {failed} başarısız.");
    }

    private async Task<string> GetGoogleAccessTokenAsync(
        string projectId, string clientEmail, string privateKeyPem, CancellationToken ct)
    {
        var cacheKey = $"fcm_oauth_token:{projectId}:{clientEmail}";
        if (cache.TryGetValue<string>(cacheKey, out var cached) && !string.IsNullOrWhiteSpace(cached))
            return cached;

        var now = DateTimeOffset.UtcNow;
        var header = Base64Url(Encoding.UTF8.GetBytes("{\"alg\":\"RS256\",\"typ\":\"JWT\"}"));
        var claimsJson = JsonSerializer.Serialize(new
        {
            iss = clientEmail,
            scope = "https://www.googleapis.com/auth/firebase.messaging",
            aud = "https://oauth2.googleapis.com/token",
            iat = now.ToUnixTimeSeconds(),
            exp = now.AddMinutes(55).ToUnixTimeSeconds()
        });
        var payload = Base64Url(Encoding.UTF8.GetBytes(claimsJson));
        var signingInput = $"{header}.{payload}";

        using var rsa = RSA.Create();
        rsa.ImportFromPem(privateKeyPem.AsSpan());
        var sig = rsa.SignData(Encoding.UTF8.GetBytes(signingInput), HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        var assertion = $"{signingInput}.{Base64Url(sig)}";

        using var tokenReq = new HttpRequestMessage(HttpMethod.Post, "https://oauth2.googleapis.com/token")
        {
            Content = new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["grant_type"] = "urn:ietf:params:oauth:grant-type:jwt-bearer",
                ["assertion"] = assertion
            })
        };

        using var tokenResp = await httpClient.SendAsync(tokenReq, ct);
        tokenResp.EnsureSuccessStatusCode();
        var body = await tokenResp.Content.ReadFromJsonAsync<JsonElement>(cancellationToken: ct);
        var token = body.GetProperty("access_token").GetString()
            ?? throw new InvalidOperationException("Google OAuth2 access_token boş döndü.");

        cache.Set(cacheKey, token, TimeSpan.FromMinutes(50));
        return token;
    }

    private static string Base64Url(byte[] bytes) =>
        Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}

public sealed class SiteManagementPushOperations(
    SiteManagementDbContext db,
    IDataProtectionProvider dataProtectionProvider,
    IMobilePushProvider pushProvider,
    TimeProvider timeProvider) : ISiteManagementPushOperations
{
    private readonly IDataProtector _protector = dataProtectionProvider.CreateProtector("SiteManagement.PushConfig.PrivateKey.v1");

    public async Task<DeviceTokenDto> RegisterDeviceAsync(Guid identityUserId, RegisterDeviceTokenRequest req, CancellationToken ct)
    {
        var now = timeProvider.GetUtcNow();
        var token = req.PushToken.Trim();
        var existing = await db.MobileDeviceTokens.FirstOrDefaultAsync(x => x.PushToken == token, ct);

        if (existing is null)
        {
            existing = new MobileDeviceToken
            {
                Id = Guid.NewGuid(),
                IdentityUserId = identityUserId,
                Platform = req.Platform,
                PushToken = token,
                DeviceName = req.DeviceName?.Trim(),
                IsActive = true,
                LastSeenAtUtc = now,
                CreatedAtUtc = now
            };
            db.MobileDeviceTokens.Add(existing);
        }
        else
        {
            existing.IdentityUserId = identityUserId;
            existing.Platform = req.Platform;
            existing.DeviceName = req.DeviceName?.Trim() ?? existing.DeviceName;
            existing.IsActive = true;
            existing.LastSeenAtUtc = now;
        }

        await db.SaveChangesAsync(ct);
        return new DeviceTokenDto(existing.Id, existing.Platform, existing.DeviceName, existing.IsActive, existing.LastSeenAtUtc);
    }

    public async Task<bool> UnregisterDeviceAsync(Guid identityUserId, string pushToken, CancellationToken ct)
    {
        var token = pushToken.Trim();
        var existing = await db.MobileDeviceTokens.FirstOrDefaultAsync(
            x => x.IdentityUserId == identityUserId && x.PushToken == token, ct);
        if (existing is null) return false;

        existing.IsActive = false;
        await db.SaveChangesAsync(ct);
        return true;
    }

    public async Task<PushProviderConfigDto> GetAdminPushConfigAsync(CancellationToken ct)
    {
        var cfg = await db.PushProviderConfigs.AsNoTracking().FirstOrDefaultAsync(x => x.ProviderKey == "fcm", ct);
        var activeDevices = await db.MobileDeviceTokens.CountAsync(x => x.IsActive, ct);

        if (cfg is null)
            return new PushProviderConfigDto("fcm", false, null, null, false, activeDevices, null);

        return new PushProviderConfigDto(
            cfg.ProviderKey,
            cfg.IsEnabled,
            cfg.ProjectId,
            cfg.ClientEmail,
            HasPrivateKey: !string.IsNullOrWhiteSpace(cfg.ProtectedPrivateKey),
            activeDevices,
            cfg.UpdatedAtUtc);
    }

    public async Task<(bool Succeeded, string? Error, PushProviderConfigDto? Config)> UpsertAdminPushConfigAsync(
        UpsertPushProviderConfigRequest req, Guid adminUserId, CancellationToken ct)
    {
        var parsed = FirebaseServiceAccountParser.Parse(req);
        if (!parsed.Ok)
            return (false, parsed.Error, null);

        var now = timeProvider.GetUtcNow();
        var cfg = await db.PushProviderConfigs.FirstOrDefaultAsync(x => x.ProviderKey == "fcm", ct);
        if (cfg is null)
        {
            cfg = new PushProviderConfig
            {
                Id = Guid.NewGuid(),
                ProviderKey = "fcm",
                IsEnabled = req.IsEnabled,
                ProjectId = parsed.ProjectId,
                ClientEmail = parsed.ClientEmail,
                ProtectedPrivateKey = parsed.PrivateKey is not null ? _protector.Protect(parsed.PrivateKey) : null,
                UpdatedByUserId = adminUserId,
                UpdatedAtUtc = now
            };
            db.PushProviderConfigs.Add(cfg);
        }
        else
        {
            cfg.IsEnabled = req.IsEnabled;
            if (!string.IsNullOrWhiteSpace(parsed.ProjectId)) cfg.ProjectId = parsed.ProjectId;
            if (!string.IsNullOrWhiteSpace(parsed.ClientEmail)) cfg.ClientEmail = parsed.ClientEmail;
            if (!string.IsNullOrWhiteSpace(parsed.PrivateKey)) cfg.ProtectedPrivateKey = _protector.Protect(parsed.PrivateKey);
            cfg.UpdatedByUserId = adminUserId;
            cfg.UpdatedAtUtc = now;
        }

        if (cfg.IsEnabled && (string.IsNullOrWhiteSpace(cfg.ProjectId) || string.IsNullOrWhiteSpace(cfg.ClientEmail) || string.IsNullOrWhiteSpace(cfg.ProtectedPrivateKey)))
            return (false, "FCM push bildirimlerini açmak için geçerli bir Firebase Service Account anahtarı kayıtlı olmalıdır.", null);

        db.AuditLogEntries.Add(new AuditLogEntry
        {
            Id = Guid.NewGuid(),
            ActorUserId = adminUserId,
            Action = cfg.IsEnabled ? "PushProviderEnabled:fcm" : "PushProviderDisabled:fcm",
            EntityType = nameof(PushProviderConfig),
            EntityId = cfg.Id.ToString(),
            DetailsJson = JsonSerializer.Serialize(new { provider = "fcm", projectId = cfg.ProjectId, isEnabled = cfg.IsEnabled }),
            CreatedAtUtc = now
        });

        await db.SaveChangesAsync(ct);
        return (true, null, await GetAdminPushConfigAsync(ct));
    }

    public async Task<PushDispatchResult> SendPushToUserAsync(Guid targetIdentityUserId, PushMessagePayload payload, CancellationToken ct)
    {
        var cfg = await db.PushProviderConfigs.AsNoTracking().FirstOrDefaultAsync(x => x.ProviderKey == "fcm" && x.IsEnabled, ct);
        if (cfg is null || string.IsNullOrWhiteSpace(cfg.ProjectId) || string.IsNullOrWhiteSpace(cfg.ClientEmail) || string.IsNullOrWhiteSpace(cfg.ProtectedPrivateKey))
            return new PushDispatchResult(true, 0, 0, "Push sağlayıcı (FCM) henüz etkin değil; atlandı.");

        var tokens = await db.MobileDeviceTokens.AsNoTracking()
            .Where(x => x.IdentityUserId == targetIdentityUserId && x.IsActive)
            .Select(x => x.PushToken)
            .ToListAsync(ct);

        if (tokens.Count == 0)
            return new PushDispatchResult(true, 0, 0, "Kullanıcının kayıtlı mobil cihazı yok.");

        var privateKey = _protector.Unprotect(cfg.ProtectedPrivateKey);
        return await pushProvider.SendAsync(cfg.ProjectId, cfg.ClientEmail, privateKey, tokens, payload, ct);
    }

    public async Task<PushDispatchResult> SendTestPushAsync(Guid adminUserId, SendTestPushRequest req, CancellationToken ct)
    {
        var cfg = await db.PushProviderConfigs.AsNoTracking().FirstOrDefaultAsync(x => x.ProviderKey == "fcm", ct);
        if (cfg is null || !cfg.IsEnabled || string.IsNullOrWhiteSpace(cfg.ProjectId) || string.IsNullOrWhiteSpace(cfg.ClientEmail) || string.IsNullOrWhiteSpace(cfg.ProtectedPrivateKey))
            return new PushDispatchResult(false, 0, 0, "Önce Firebase FCM yapılandırmasını kaydedip etkinleştirin.");

        var tokens = !string.IsNullOrWhiteSpace(req.TargetToken)
            ? new List<string> { req.TargetToken.Trim() }
            : await db.MobileDeviceTokens.AsNoTracking()
                .Where(x => x.IdentityUserId == adminUserId && x.IsActive)
                .Select(x => x.PushToken)
                .ToListAsync(ct);

        if (tokens.Count == 0)
            return new PushDispatchResult(false, 0, 0, "Test için hedef cihaz token'ı girin veya mobil uygulamadan giriş yapın.");

        var privateKey = _protector.Unprotect(cfg.ProtectedPrivateKey);
        return await pushProvider.SendAsync(
            cfg.ProjectId,
            cfg.ClientEmail,
            privateKey,
            tokens,
            new PushMessagePayload(
                string.IsNullOrWhiteSpace(req.Title) ? "Site Yönetimi Test Bildirimi" : req.Title.Trim(),
                string.IsNullOrWhiteSpace(req.Body) ? "Firebase FCM bağlantınız başarıyla çalışıyor!" : req.Body.Trim()),
            ct);
    }
}
