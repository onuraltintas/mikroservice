using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Notification.Application.Configuration;
using Notification.Domain.Entities;
using Notification.Infrastructure.Persistence;

namespace Notification.Infrastructure.Services;

public sealed record TextMessagingSettingsView(
    bool Enabled, string Provider, string UserCode, string SenderName, bool PasswordSet, DateTime? UpdatedAt,
    bool SendingSwitchedOn, IReadOnlyList<string> Products);

public sealed record TextMessagingSettingsUpdate(bool Enabled, string? UserCode, string? SenderName, string? Password);

public sealed record TextMessagingStats(int Days, int Sent, int Waiting, int Failed, int Suppressed, IReadOnlyList<TextMessagingFailure> RecentFailures);

public sealed record TextMessagingFailure(DateTime CreatedAt, string Recipient, string? Error);

public sealed class TextMessagingSettingsException(string message) : Exception(message);

/// <summary>
/// 28.11.2026: the platform's single Netgsm account, set by the system admin. The password is encrypted at rest;
/// saving with sending on checks the account and the sender name against Netgsm first (costs no credit).
/// </summary>
public sealed class TextMessagingSettingsService(
    NotificationDbContext db,
    IDataProtectionProvider protection,
    ITextMessageProvider provider,
    IOptions<TextMessagingOptions> options,
    TimeProvider clock)
{
    private readonly IDataProtector _protector = protection.CreateProtector("EduPlatform.Notification.TextMessaging.Password.v1");

    public async Task<TextMessagingSettingsView> GetAsync(CancellationToken ct)
    {
        var row = await db.TextMessagingSettings.AsNoTracking().FirstOrDefaultAsync(ct) ?? TextMessagingSettings.CreateEmpty();
        var o = options.Value;
        return new TextMessagingSettingsView(row.Enabled, row.Provider, row.UserCode, row.SenderName, row.ProtectedPassword is not null,
            row.UpdatedAt == default ? null : row.UpdatedAt, o.Enabled, o.Consumers);
    }

    public async Task<TextMessagingSettingsView> SaveAsync(TextMessagingSettingsUpdate update, Guid? actor, CancellationToken ct)
    {
        var existing = await db.TextMessagingSettings.FirstOrDefaultAsync(ct);
        var row = existing ?? TextMessagingSettings.CreateEmpty();
        var userCode = (update.UserCode ?? row.UserCode).Trim();
        var sender = (update.SenderName ?? row.SenderName).Trim().ToUpperInvariant();
        if (userCode.Length is > 0 and (< 8 or > 20) || userCode.Any(c => !char.IsDigit(c)))
            throw new TextMessagingSettingsException("Netgsm kullanıcı adı abone numarasıdır (ör. 850xxxxxxx).");
        if (sender.Length > 11) throw new TextMessagingSettingsException("Gönderici adı en çok 11 karakter olabilir.");
        var password = string.IsNullOrWhiteSpace(update.Password) ? null : update.Password.Trim();
        var protectedPassword = password is null ? null : _protector.Protect(password);
        if (update.Enabled)
        {
            var plain = password ?? (row.ProtectedPassword is { } stored ? _protector.Unprotect(stored) : null);
            if (userCode.Length == 0 || sender.Length == 0 || plain is null)
                throw new TextMessagingSettingsException("SMS'i açmak için kullanıcı adı, API şifresi ve gönderici adı gerekli.");
            var check = await provider.SenderNamesAsync(new TextProviderAccount(userCode, plain, sender), ct);
            if (!check.Ok) throw new TextMessagingSettingsException(check.Error ?? "Netgsm hesabı doğrulanamadı.");
            if (!check.SenderNames.Contains(sender, StringComparer.OrdinalIgnoreCase))
                throw new TextMessagingSettingsException(check.SenderNames.Count == 0
                    ? "Netgsm hesabında onaylı gönderici adı yok."
                    : $"\"{sender}\" bu hesapta onaylı değil. Onaylı adlar: {string.Join(", ", check.SenderNames)}.");
        }
        // Added only once every check passed, so a rejected save leaves nothing behind in this context.
        row.Update(update.Enabled, userCode, sender, protectedPassword, clock.GetUtcNow().UtcDateTime, actor);
        if (existing is null) db.TextMessagingSettings.Add(row);
        await db.SaveChangesAsync(ct);
        return await GetAsync(ct);
    }

    /// <summary>The account to send from, or null while SMS is off or not set up.</summary>
    public async Task<TextProviderAccount?> AccountAsync(CancellationToken ct)
    {
        if (!options.Value.Enabled) return null;
        var row = await db.TextMessagingSettings.AsNoTracking().FirstOrDefaultAsync(ct);
        if (row is not { Enabled: true, IsComplete: true }) return null;
        return new TextProviderAccount(row.UserCode, _protector.Unprotect(row.ProtectedPassword!), row.SenderName);
    }

    /// <summary>Sends one test text straight away (not queued), so the admin sees the result at once.</summary>
    public async Task<TextSendResult> TestAsync(string phone, CancellationToken ct)
    {
        var account = await AccountAsync(ct) ?? throw new TextMessagingSettingsException(options.Value.Enabled
            ? "Önce Netgsm bilgilerini kaydedip SMS'i açın."
            : "SMS gönderimi bu sunucuda kapalı (TextMessaging:Enabled).");
        return await provider.SendAsync(account, phone, "OnAl test SMS'i: Netgsm bağlantısı çalışıyor.", ct);
    }

    public async Task<TextMessagingStats> StatsAsync(int days, CancellationToken ct)
    {
        var since = clock.GetUtcNow().UtcDateTime.AddDays(-days);
        var counts = await db.TextMessageDeliveries.AsNoTracking().Where(x => x.CreatedAt >= since).GroupBy(x => x.Status)
            .Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.Count, ct);
        var failures = await db.TextMessageDeliveries.AsNoTracking().Where(x => x.CreatedAt >= since && x.Status == TextMessageStatus.Failed)
            .OrderByDescending(x => x.CreatedAt).Take(10).Select(x => new { x.CreatedAt, x.Recipient, x.LastError }).ToListAsync(ct);
        return new TextMessagingStats(days, counts.GetValueOrDefault(TextMessageStatus.Sent),
            counts.GetValueOrDefault(TextMessageStatus.Pending) + counts.GetValueOrDefault(TextMessageStatus.Processing),
            counts.GetValueOrDefault(TextMessageStatus.Failed), counts.GetValueOrDefault(TextMessageStatus.Suppressed),
            failures.Select(f => new TextMessagingFailure(f.CreatedAt, TextMessageQueue.Mask(f.Recipient), f.LastError)).ToList());
    }
}

/// <summary>
/// 28.11.2026: sends the queued SMS through the platform account. Same lease pattern as e-mail: one due row is
/// claimed under a lease, sent, and marked; temporary failures wait with backoff, permanent ones are dropped. A text
/// older than <see cref="TextMessagingOptions.MaxAgeHours"/> is dropped unsent. Nothing is claimed while SMS is off.
/// </summary>
public sealed class TextMessageDeliveryWorker(
    IServiceScopeFactory scopeFactory,
    ILogger<TextMessageDeliveryWorker> logger,
    IOptions<TextMessagingOptions> options)
    : LeasedDeliveryWorker<TextMessageDeliveryWorker.WorkItem>(scopeFactory, logger)
{
    public const int MaxTextAttempts = 8;
    private static readonly TimeSpan ExpiryInterval = TimeSpan.FromMinutes(5);
    private DateTime _lastExpiryAt = DateTime.MinValue;

    public sealed record WorkItem(Guid Id, string Recipient, string Body, int AttemptCount, Guid LeaseToken, Guid? SubjectUserId, TextProviderAccount Account);

    protected override async Task RunMaintenanceAsync(CancellationToken ct)
    {
        if (DateTime.UtcNow - _lastExpiryAt < ExpiryInterval) return;
        await ExpireAsync(DateTime.UtcNow, ct);
        _lastExpiryAt = DateTime.UtcNow;
    }

    /// <summary>Drops texts that waited too long (also while SMS is off), so a late switch-on sends no stale reminder.</summary>
    public async Task<int> ExpireAsync(DateTime now, CancellationToken ct)
    {
        await using var scope = ScopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<NotificationDbContext>();
        var limit = now.AddHours(-Math.Max(1, options.Value.MaxAgeHours));
        var old = await db.TextMessageDeliveries.Where(x => (x.Status == TextMessageStatus.Pending
                || (x.Status == TextMessageStatus.Processing && x.LeaseUntil <= now)) && x.CreatedAt < limit).Take(500).ToListAsync(ct);
        foreach (var row in old) row.MarkFailed("Süresi geçti: zamanında gönderilemedi.");
        await db.SaveChangesAsync(ct);
        return old.Count;
    }

    protected override async Task<WorkItem?> ClaimNextAsync(CancellationToken ct)
    {
        if (!options.Value.Enabled) return null;
        await using var scope = ScopeFactory.CreateAsyncScope();
        var account = await scope.ServiceProvider.GetRequiredService<TextMessagingSettingsService>().AccountAsync(ct);
        if (account is null) return null;
        var db = scope.ServiceProvider.GetRequiredService<NotificationDbContext>();
        var now = DateTime.UtcNow;
        TextMessageDelivery? row;
        if (db.Database.IsRelational())
        {
            await using var transaction = await db.Database.BeginTransactionAsync(ct);
            var pending = (int)TextMessageStatus.Pending;
            var processing = (int)TextMessageStatus.Processing;
            row = await db.TextMessageDeliveries.FromSqlInterpolated($"""
                    SELECT * FROM "TextMessageDeliveries"
                    WHERE (("Status" = {pending} AND "NextAttemptAt" <= {now}) OR ("Status" = {processing} AND "LeaseUntil" <= {now}))
                    ORDER BY "NextAttemptAt", "CreatedAt"
                    LIMIT 1
                    FOR UPDATE SKIP LOCKED
                    """).AsTracking().SingleOrDefaultAsync(ct);
            if (row is null) { await transaction.RollbackAsync(ct); return null; }
            var token = row.Claim(now.Add(LeaseDuration));
            await db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
            return new WorkItem(row.Id, row.Recipient, row.Body, row.AttemptCount, token, row.SubjectUserId, account);
        }
        row = await db.TextMessageDeliveries.Where(x => (x.Status == TextMessageStatus.Pending && x.NextAttemptAt <= now)
                || (x.Status == TextMessageStatus.Processing && x.LeaseUntil <= now))
            .OrderBy(x => x.NextAttemptAt).ThenBy(x => x.CreatedAt).FirstOrDefaultAsync(ct);
        if (row is null) return null;
        var leaseToken = row.Claim(now.Add(LeaseDuration));
        await db.SaveChangesAsync(ct);
        return new WorkItem(row.Id, row.Recipient, row.Body, row.AttemptCount, leaseToken, row.SubjectUserId, account);
    }

    protected override async Task DeliverAsync(WorkItem item, CancellationToken ct)
    {
        await using var scope = ScopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<NotificationDbContext>();
        var provider = scope.ServiceProvider.GetRequiredService<ITextMessageProvider>();
        async Task<TextMessageDelivery?> OwnedAsync() =>
            await db.TextMessageDeliveries.FirstOrDefaultAsync(x => x.Id == item.Id && x.Status == TextMessageStatus.Processing && x.LeaseToken == item.LeaseToken, ct);

        if (item.SubjectUserId is { } user && await db.ErasedRecipients.AnyAsync(x => x.UserId == user, ct))
        {
            if (await OwnedAsync() is { } erased) { erased.MarkFailed("Alıcının verileri silindi."); await db.SaveChangesAsync(ct); }
            return;
        }

        var result = await provider.SendAsync(item.Account, item.Recipient, item.Body, ct);
        var row = await OwnedAsync();
        if (row is null) { Logger.LogWarning("Text {Id} lost its lease during sending.", item.Id); return; }
        var now = DateTime.UtcNow;
        if (result.Sent) row.MarkSent(now, result.ProviderMessageId);
        else if (result.Permanent || item.AttemptCount + 1 >= MaxTextAttempts) row.MarkFailed(result.Error ?? "Gönderilemedi.");
        else row.MarkRetry(result.Error ?? "Gönderilemedi.", RetryAt(now, item.AttemptCount + 1));
        await db.SaveChangesAsync(ct);
        if (!result.Sent) Logger.LogWarning("Text {Id} not sent: {Error}", item.Id, result.Error);
    }
}
