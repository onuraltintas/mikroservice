using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Notification.Application.Interfaces;
using Notification.Domain.Entities;
using Notification.Infrastructure.Persistence;

namespace Notification.Infrastructure.Services;

/// <summary>A Firebase project's service account, decrypted only for the call.</summary>
public sealed record PushAccount(string App, string ProjectId, string ClientEmail, string PrivateKeyPem);

public enum PushTokenOutcome { Sent, InvalidToken, Temporary, Failed }

public sealed record PushTokenResult(string Token, PushTokenOutcome Outcome, string? Error = null);

public interface IPushProvider
{
    /// <summary>Sends one message to each token; throws <see cref="PushAuthException"/> when the account cannot sign in.</summary>
    Task<IReadOnlyList<PushTokenResult>> SendAsync(PushAccount account, IReadOnlyList<string> tokens, string title, string body,
        IReadOnlyDictionary<string, string> data, CancellationToken ct);
}

public sealed class PushAuthException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>
/// FCM HTTP v1 without an SDK: a service-account JWT (RS256) is exchanged for a Google access token (cached 50 minutes),
/// then each token gets its own messages:send call. A token Firebase no longer knows (404 UNREGISTERED, 400 invalid
/// token, 403 sender mismatch) is reported so the device can be switched off.
/// </summary>
public sealed class FcmPushProvider(HttpClient http, IMemoryCache cache, ILogger<FcmPushProvider> logger) : IPushProvider
{
    public const string TokenEndpoint = "https://oauth2.googleapis.com/token";
    public const string SendEndpoint = "https://fcm.googleapis.com/v1/projects/{0}/messages:send";
    private static readonly JsonSerializerOptions SkipNulls = new() { DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull };

    public async Task<IReadOnlyList<PushTokenResult>> SendAsync(PushAccount account, IReadOnlyList<string> tokens, string title, string body,
        IReadOnlyDictionary<string, string> data, CancellationToken ct)
    {
        if (tokens.Count == 0) return [];
        var accessToken = await AccessTokenAsync(account, ct);
        var endpoint = string.Format(SendEndpoint, Uri.EscapeDataString(account.ProjectId));
        var results = new List<PushTokenResult>(tokens.Count);
        foreach (var token in tokens)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, endpoint)
            {
                Content = JsonContent.Create(new { message = Message(token, title, body, data) }, options: SkipNulls)
            };
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
            try
            {
                using var response = await http.SendAsync(request, ct);
                if (response.IsSuccessStatusCode) { results.Add(new(token, PushTokenOutcome.Sent)); continue; }
                var text = await response.Content.ReadAsStringAsync(ct);
                results.Add(new(token, Classify(response.StatusCode, text), $"FCM {(int)response.StatusCode}: {Short(text)}"));
                if (response.StatusCode == HttpStatusCode.Unauthorized) cache.Remove(CacheKey(account));
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested)
            {
                results.Add(new(token, PushTokenOutcome.Temporary, $"FCM'e ulaşılamadı: {ex.GetType().Name}"));
            }
        }
        return results;
    }

    /// <summary>
    /// 15.12.2026: the message rings and vibrates. Android gets high priority, the default sound and the app's channel
    /// from data["channel"] (the app creates its channels: each can be muted on its own in the phone's settings);
    /// iOS gets the default sound. The data map (with "link") goes along for the tap.
    /// </summary>
    public static object Message(string token, string title, string body, IReadOnlyDictionary<string, string> data)
    {
        var channel = data.TryGetValue("channel", out var c) && !string.IsNullOrWhiteSpace(c) ? c : null;
        return new
        {
            token,
            notification = new { title, body },
            data,
            android = new
            {
                priority = "HIGH",
                notification = new { channel_id = channel, sound = "default", default_vibrate_timings = true, notification_priority = "PRIORITY_HIGH" }
            },
            apns = new { headers = new Dictionary<string, string> { ["apns-priority"] = "10" }, payload = new { aps = new { sound = "default" } } }
        };
    }

    public static PushTokenOutcome Classify(HttpStatusCode status, string body) => status switch
    {
        HttpStatusCode.NotFound => PushTokenOutcome.InvalidToken,
        HttpStatusCode.BadRequest when body.Contains("registration token", StringComparison.OrdinalIgnoreCase)
            || body.Contains("INVALID_ARGUMENT", StringComparison.Ordinal) && body.Contains("token", StringComparison.OrdinalIgnoreCase) => PushTokenOutcome.InvalidToken,
        HttpStatusCode.Forbidden when body.Contains("SENDER_ID_MISMATCH", StringComparison.Ordinal) => PushTokenOutcome.InvalidToken,
        HttpStatusCode.Unauthorized or HttpStatusCode.TooManyRequests or HttpStatusCode.InternalServerError
            or HttpStatusCode.BadGateway or HttpStatusCode.ServiceUnavailable or HttpStatusCode.GatewayTimeout => PushTokenOutcome.Temporary,
        _ => PushTokenOutcome.Failed
    };

    private async Task<string> AccessTokenAsync(PushAccount account, CancellationToken ct)
    {
        if (cache.TryGetValue<string>(CacheKey(account), out var cached) && !string.IsNullOrWhiteSpace(cached)) return cached;
        string assertion;
        try { assertion = Assertion(account, DateTimeOffset.UtcNow); }
        catch (Exception ex) when (ex is CryptographicException or ArgumentException) { throw new PushAuthException("Firebase özel anahtarı okunamadı.", ex); }
        using var request = new HttpRequestMessage(HttpMethod.Post, TokenEndpoint)
        {
            Content = new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["grant_type"] = "urn:ietf:params:oauth:grant-type:jwt-bearer", ["assertion"] = assertion
            })
        };
        HttpResponseMessage response;
        try { response = await http.SendAsync(request, ct); }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested)
        {
            throw new PushAuthException($"Google'a ulaşılamadı: {ex.GetType().Name}", ex);
        }
        using (response)
        {
            if (!response.IsSuccessStatusCode)
            {
                var text = await response.Content.ReadAsStringAsync(ct);
                logger.LogWarning("Google token refused for app {App}: {Status}", account.App, (int)response.StatusCode);
                throw new PushAuthException($"Firebase hesabı doğrulanamadı (HTTP {(int)response.StatusCode}): {Short(text)}");
            }
            var json = await response.Content.ReadFromJsonAsync<JsonElement>(cancellationToken: ct);
            var token = json.TryGetProperty("access_token", out var t) ? t.GetString() : null;
            if (string.IsNullOrWhiteSpace(token)) throw new PushAuthException("Google erişim belirteci boş döndü.");
            cache.Set(CacheKey(account), token, TimeSpan.FromMinutes(50));
            return token;
        }
    }

    public static string Assertion(PushAccount account, DateTimeOffset now)
    {
        var header = Base64Url(Encoding.UTF8.GetBytes("""{"alg":"RS256","typ":"JWT"}"""));
        var claims = Base64Url(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new
        {
            iss = account.ClientEmail, scope = "https://www.googleapis.com/auth/firebase.messaging", aud = TokenEndpoint,
            iat = now.ToUnixTimeSeconds(), exp = now.AddMinutes(55).ToUnixTimeSeconds()
        })));
        using var rsa = RSA.Create();
        rsa.ImportFromPem(account.PrivateKeyPem);
        var signature = rsa.SignData(Encoding.UTF8.GetBytes($"{header}.{claims}"), HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        return $"{header}.{claims}.{Base64Url(signature)}";
    }

    private static string CacheKey(PushAccount account) => $"fcm-token:{account.ProjectId}:{account.ClientEmail}";
    private static string Base64Url(byte[] bytes) => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    private static string Short(string text) => text.Length <= 300 ? text : text[..300];
}

public sealed record PushAppView(string Key, string Name, bool Enabled, string? ProjectId, string? ClientEmail, bool PrivateKeySet,
    int ActiveDevices, int SentLast7Days, int FailedLast7Days, DateTime? UpdatedAt,
    string? MinimumAndroidVersion = null, string? MinimumIosVersion = null);

/// <summary>What a starting app asks: must this version be updated first?</summary>
public sealed record AppVersionView(bool UpdateRequired, string? MinimumVersion);

/// <summary>Admin form: a service account JSON, or the fields one by one; empty fields keep what is stored.</summary>
public sealed record PushAppUpdate(string? Name, bool Enabled, string? ServiceAccountJson = null, string? ProjectId = null,
    string? ClientEmail = null, string? PrivateKey = null, string? MinimumAndroidVersion = null, string? MinimumIosVersion = null);

public sealed record PushDeviceRegistration(string App, string Token, PushPlatform Platform = PushPlatform.Android, string? DeviceName = null);

public sealed class PushSettingsException(string message) : Exception(message);

/// <summary>
/// 28.11.2026: push for every product — apps (one Firebase project each), phones, the outbox. Products publish
/// PushNotificationRequestedV1; phones register here with the app's key.
/// </summary>
public sealed class PushOperations(NotificationDbContext db, IDataProtectionProvider protection, IPushProvider provider, TimeProvider clock) : IPushQueue
{
    private readonly IDataProtector _protector = protection.CreateProtector("EduPlatform.Notification.Push.PrivateKey.v1");
    private DateTime Now => clock.GetUtcNow().UtcDateTime;

    // ---------------- Phones ----------------

    public async Task RegisterDeviceAsync(Guid userId, PushDeviceRegistration request, CancellationToken ct)
    {
        var app = request.App?.Trim() ?? "";
        var token = request.Token?.Trim() ?? "";
        if (!PushApp.IsValidKey(app)) throw new PushSettingsException("Uygulama anahtarı geçersiz.");
        if (token.Length is < 20 or > 512) throw new PushSettingsException("Cihaz anahtarı geçersiz.");
        if (!Enum.IsDefined(request.Platform)) throw new PushSettingsException("Platform geçersiz.");
        var device = await db.PushDevices.FirstOrDefaultAsync(d => d.App == app && d.Token == token, ct);
        if (device is null) db.PushDevices.Add(PushDevice.Register(userId, app, request.Platform, token, request.DeviceName, Now));
        else device.Refresh(userId, request.Platform, request.DeviceName, Now);
        await db.SaveChangesAsync(ct);
    }

    public async Task<bool> UnregisterDeviceAsync(Guid userId, string app, string token, CancellationToken ct)
    {
        var device = await db.PushDevices.FirstOrDefaultAsync(d => d.App == app && d.Token == token.Trim() && d.UserId == userId, ct);
        if (device is null) return false;
        device.Deactivate();
        await db.SaveChangesAsync(ct);
        return true;
    }

    // ---------------- Outbox ----------------

    public async Task<int> QueueAsync(Guid pushId, string app, IReadOnlyCollection<Guid> userIds, string title, string body,
        IReadOnlyDictionary<string, string> data, DateTimeOffset? notBeforeUtc, CancellationToken ct)
    {
        if (!PushApp.IsValidKey(app) || string.IsNullOrWhiteSpace(title)) return 0;
        var users = userIds.Where(u => u != Guid.Empty).Distinct().ToArray();
        if (users.Length == 0) return 0;
        var erased = await db.ErasedRecipients.Where(e => users.Contains(e.UserId)).Select(e => e.UserId).ToListAsync(ct);
        var queued = await db.PushDeliveries.Where(d => d.PushId == pushId).Select(d => d.UserId).ToListAsync(ct);
        var json = JsonSerializer.Serialize(data);
        var notBefore = notBeforeUtc?.UtcDateTime ?? Now;
        var count = 0;
        foreach (var user in users.Except(erased).Except(queued))
        {
            db.PushDeliveries.Add(PushDelivery.Create(pushId, app, user, title.Trim(), body.Trim(), json, Now, notBefore));
            count++;
        }
        await db.SaveChangesAsync(ct);
        return count;
    }

    // ---------------- Apps (admin) ----------------

    public async Task<IReadOnlyList<PushAppView>> AppsAsync(CancellationToken ct)
    {
        var since = Now.AddDays(-7);
        var apps = await db.PushApps.AsNoTracking().OrderBy(a => a.Key).ToListAsync(ct);
        var devices = await db.PushDevices.AsNoTracking().Where(d => d.IsActive).GroupBy(d => d.App).Select(g => new { g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.Key, x => x.Count, ct);
        var stats = await db.PushDeliveries.AsNoTracking().Where(d => d.CreatedAt >= since)
            .GroupBy(d => new { d.App, d.Status }).Select(g => new { g.Key.App, g.Key.Status, Count = g.Count() }).ToListAsync(ct);
        int Stat(string app, PushDeliveryStatus status) => stats.Where(s => s.App == app && s.Status == status).Sum(s => s.Count);
        return apps.Select(a => new PushAppView(a.Key, a.Name, a.Enabled, a.ProjectId, a.ClientEmail, a.ProtectedPrivateKey is not null,
            devices.GetValueOrDefault(a.Key), Stat(a.Key, PushDeliveryStatus.Sent), Stat(a.Key, PushDeliveryStatus.Failed), a.UpdatedAt,
            a.MinimumAndroidVersion, a.MinimumIosVersion)).ToList();
    }

    public async Task<PushAppView> SaveAppAsync(string key, PushAppUpdate update, Guid? actor, CancellationToken ct)
    {
        if (!PushApp.IsValidKey(key)) throw new PushSettingsException("Uygulama anahtarı küçük harf, rakam ve tireden oluşmalı (ör. site-takip).");
        string? projectId = update.ProjectId, clientEmail = update.ClientEmail, privateKey = update.PrivateKey;
        if (!string.IsNullOrWhiteSpace(update.ServiceAccountJson))
        {
            try
            {
                using var doc = JsonDocument.Parse(update.ServiceAccountJson);
                var root = doc.RootElement;
                projectId = root.TryGetProperty("project_id", out var p) ? p.GetString() : null;
                clientEmail = root.TryGetProperty("client_email", out var c) ? c.GetString() : null;
                privateKey = root.TryGetProperty("private_key", out var k) ? k.GetString() : null;
            }
            catch (JsonException) { throw new PushSettingsException("Geçerli bir Firebase hizmet hesabı JSON'ı yapıştırın."); }
            if (string.IsNullOrWhiteSpace(projectId) || string.IsNullOrWhiteSpace(clientEmail) || string.IsNullOrWhiteSpace(privateKey))
                throw new PushSettingsException("Hizmet hesabı JSON'ında project_id, client_email ve private_key olmalı.");
        }
        privateKey = string.IsNullOrWhiteSpace(privateKey) ? null : privateKey.Replace("\\n", "\n").Trim();
        if (privateKey is not null)
        {
            try { using var rsa = RSA.Create(); rsa.ImportFromPem(privateKey); }
            catch (Exception ex) when (ex is CryptographicException or ArgumentException) { throw new PushSettingsException("Özel anahtar PEM biçiminde okunamadı."); }
        }
        var existing = await db.PushApps.FirstOrDefaultAsync(a => a.Key == key, ct);
        var app = existing ?? PushApp.Create(key, update.Name ?? key, Now);
        app.Update(update.Name ?? app.Name, update.Enabled, string.IsNullOrWhiteSpace(projectId) ? null : projectId,
            string.IsNullOrWhiteSpace(clientEmail) ? null : clientEmail, privateKey is null ? null : _protector.Protect(privateKey), Now, actor);
        try { app.SetMinimumVersions(update.MinimumAndroidVersion, update.MinimumIosVersion); }
        catch (ArgumentException ex) { throw new PushSettingsException(ex.Message); }
        if (update.Enabled && !app.IsComplete) throw new PushSettingsException("Açmak için proje kimliği, hizmet hesabı e-postası ve özel anahtar gerekli.");
        if (existing is null) db.PushApps.Add(app);
        await db.SaveChangesAsync(ct);
        return (await AppsAsync(ct)).First(a => a.Key == key);
    }

    public async Task<AppVersionView> VersionAsync(string key, PushPlatform platform, string? version, CancellationToken ct)
    {
        var app = await db.PushApps.AsNoTracking().FirstOrDefaultAsync(a => a.Key == key, ct);
        return app is null ? new(false, null) : new(app.RequiresUpdate(platform, version), app.MinimumVersion(platform));
    }

    public async Task<PushAccount?> AccountAsync(string app, CancellationToken ct)
    {
        var row = await db.PushApps.AsNoTracking().FirstOrDefaultAsync(a => a.Key == app, ct);
        return row is { Enabled: true, IsComplete: true } ? new PushAccount(row.Key, row.ProjectId!, row.ClientEmail!, _protector.Unprotect(row.ProtectedPrivateKey!)) : null;
    }

    /// <summary>Sends a test straight away to one token, or to the admin's own phones in that app.</summary>
    public async Task<(int Sent, int Failed, string? Error)> TestAsync(string app, Guid adminUserId, string? token, CancellationToken ct)
    {
        var account = await AccountAsync(app, ct) ?? throw new PushSettingsException("Önce uygulamanın Firebase ayarını kaydedip açın.");
        var tokens = string.IsNullOrWhiteSpace(token)
            ? await db.PushDevices.AsNoTracking().Where(d => d.App == app && d.UserId == adminUserId && d.IsActive).Select(d => d.Token).ToListAsync(ct)
            : [token.Trim()];
        if (tokens.Count == 0) throw new PushSettingsException("Bu uygulamada kayıtlı telefonunuz yok; bir cihaz anahtarı yazın.");
        try
        {
            var results = await provider.SendAsync(account, tokens, "Test bildirimi", "Push bağlantısı çalışıyor.", new Dictionary<string, string>(), ct);
            return (results.Count(r => r.Outcome == PushTokenOutcome.Sent), results.Count(r => r.Outcome != PushTokenOutcome.Sent),
                results.FirstOrDefault(r => r.Outcome != PushTokenOutcome.Sent)?.Error);
        }
        catch (PushAuthException ex) { throw new PushSettingsException(ex.Message); }
    }
}

/// <summary>
/// 28.11.2026: sends the push outbox (lease pattern as for e-mail and SMS). A message waits for its NotBefore time;
/// an app that is off or not set up, or a user without a phone, ends the message; temporary failures retry with
/// backoff (at most 6 tries) and a message older than 12 hours is dropped.
/// </summary>
public sealed class PushDeliveryWorker(IServiceScopeFactory scopeFactory, ILogger<PushDeliveryWorker> logger)
    : LeasedDeliveryWorker<PushDeliveryWorker.WorkItem>(scopeFactory, logger)
{
    public const int MaxPushAttempts = 6;
    public static readonly TimeSpan MaxAge = TimeSpan.FromHours(12);

    public sealed record WorkItem(Guid Id, string App, Guid UserId, string Title, string Body, string DataJson, int AttemptCount, Guid LeaseToken, DateTime CreatedAt);

    protected override async Task<WorkItem?> ClaimNextAsync(CancellationToken ct)
    {
        await using var scope = ScopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<NotificationDbContext>();
        var now = DateTime.UtcNow;
        PushDelivery? row;
        if (db.Database.IsRelational())
        {
            await using var transaction = await db.Database.BeginTransactionAsync(ct);
            var pending = (int)PushDeliveryStatus.Pending;
            var processing = (int)PushDeliveryStatus.Processing;
            row = await db.PushDeliveries.FromSqlInterpolated($"""
                    SELECT * FROM "PushDeliveries"
                    WHERE (("Status" = {pending} AND "NextAttemptAt" <= {now}) OR ("Status" = {processing} AND "LeaseUntil" <= {now}))
                    ORDER BY "NextAttemptAt", "CreatedAt"
                    LIMIT 1
                    FOR UPDATE SKIP LOCKED
                    """).AsTracking().SingleOrDefaultAsync(ct);
            if (row is null) { await transaction.RollbackAsync(ct); return null; }
            var token = row.Claim(now.Add(LeaseDuration));
            await db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
            return Item(row, token);
        }
        row = await db.PushDeliveries.Where(x => (x.Status == PushDeliveryStatus.Pending && x.NextAttemptAt <= now)
                || (x.Status == PushDeliveryStatus.Processing && x.LeaseUntil <= now))
            .OrderBy(x => x.NextAttemptAt).ThenBy(x => x.CreatedAt).FirstOrDefaultAsync(ct);
        if (row is null) return null;
        var leaseToken = row.Claim(now.Add(LeaseDuration));
        await db.SaveChangesAsync(ct);
        return Item(row, leaseToken);
    }

    private static WorkItem Item(PushDelivery row, Guid token) =>
        new(row.Id, row.App, row.UserId, row.Title, row.Body, row.DataJson, row.AttemptCount, token, row.CreatedAt);

    protected override async Task DeliverAsync(WorkItem item, CancellationToken ct)
    {
        await using var scope = ScopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<NotificationDbContext>();
        var push = scope.ServiceProvider.GetRequiredService<PushOperations>();
        var provider = scope.ServiceProvider.GetRequiredService<IPushProvider>();
        var now = DateTime.UtcNow;
        async Task FinishAsync(Action<PushDelivery> mark)
        {
            var owned = await db.PushDeliveries.FirstOrDefaultAsync(x => x.Id == item.Id && x.Status == PushDeliveryStatus.Processing && x.LeaseToken == item.LeaseToken, ct);
            if (owned is null) { Logger.LogWarning("Push {Id} lost its lease.", item.Id); return; }
            mark(owned);
            await db.SaveChangesAsync(ct);
        }

        if (now - item.CreatedAt > MaxAge) { await FinishAsync(d => d.MarkFailed("Süresi geçti: zamanında gönderilemedi.")); return; }
        if (await db.ErasedRecipients.AnyAsync(e => e.UserId == item.UserId, ct)) { await FinishAsync(d => d.MarkFailed("Alıcının verileri silindi.")); return; }
        var account = await push.AccountAsync(item.App, ct);
        if (account is null) { await FinishAsync(d => d.MarkFailed($"\"{item.App}\" uygulaması için push kapalı ya da ayarlanmamış.")); return; }
        var devices = await db.PushDevices.Where(d => d.App == item.App && d.UserId == item.UserId && d.IsActive).ToListAsync(ct);
        if (devices.Count == 0) { await FinishAsync(d => d.MarkNoDevice(now)); return; }

        var data = JsonSerializer.Deserialize<Dictionary<string, string>>(item.DataJson) ?? [];
        IReadOnlyList<PushTokenResult> results;
        try { results = await provider.SendAsync(account, devices.Select(d => d.Token).ToList(), item.Title, item.Body, data, ct); }
        catch (PushAuthException ex)
        {
            await FinishAsync(d => Retry(d, item, ex.Message));
            return;
        }
        foreach (var invalid in results.Where(r => r.Outcome == PushTokenOutcome.InvalidToken))
            devices.First(d => d.Token == invalid.Token).Deactivate();
        var sent = results.Count(r => r.Outcome == PushTokenOutcome.Sent);
        var temporary = results.FirstOrDefault(r => r.Outcome == PushTokenOutcome.Temporary);
        if (sent > 0) await FinishAsync(d => d.MarkSent(now, sent));
        else if (temporary is not null) await FinishAsync(d => Retry(d, item, temporary.Error ?? "Geçici hata."));
        else if (results.All(r => r.Outcome == PushTokenOutcome.InvalidToken)) await FinishAsync(d => d.MarkNoDevice(now));
        else await FinishAsync(d => d.MarkFailed(results.First(r => r.Outcome != PushTokenOutcome.Sent).Error ?? "Gönderilemedi."));
    }

    private static void Retry(PushDelivery delivery, WorkItem item, string error)
    {
        if (item.AttemptCount + 1 >= MaxPushAttempts) delivery.MarkFailed(error);
        else delivery.MarkRetry(error, RetryAt(DateTime.UtcNow, item.AttemptCount + 1));
    }
}
