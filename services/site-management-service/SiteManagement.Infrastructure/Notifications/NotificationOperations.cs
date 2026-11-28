using System.Text.Json;
using EduPlatform.Shared.Contracts.Events;
using MassTransit;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using SiteManagement.Application;
using SiteManagement.Application.Charges;
using SiteManagement.Domain;

namespace SiteManagement.Infrastructure.Notifications;

public static class NotificationCategories
{
    public const string Charge = "borc";
    public const string Reminder = "hatirlatma";
    public const string Payment = "odeme";
    public const string Notice = "bildirim";
    public const string Announcement = "duyuru";
    public const string Ticket = "talep";
    public const string Parcel = "kargo";
    public const string Visitor = "ziyaretci";
    public const string Membership = "uyelik";
    public static readonly string[] All = [Charge, Reminder, Payment, Notice, Announcement, Ticket, Parcel, Visitor, Membership];
}

/// <summary>SMS message kinds; each has its own switch in the site's settings (28.11.2026).</summary>
public static class SmsKinds
{
    public const string BeforeDue = "before";
    public const string Overdue = "overdue";
    public const string Payment = "payment";
    public const string Broadcast = "broadcast";
    /// <summary>Categories a user can turn SMS off for (the ones SMS is sent in).</summary>
    public static readonly string[] Categories = [NotificationCategories.Reminder, NotificationCategories.Payment, NotificationCategories.Announcement];
    /// <summary>One SMS with Turkish characters (Netgsm TR encoding) carries 155 characters.</summary>
    public const int MaxLength = 155;
}

public sealed record NotificationRequest(
    Guid? PropertyId, IReadOnlyCollection<Guid> UserIds, string Category, string Title, string Body, string? Link,
    bool Push = true, bool Email = false, bool Mandatory = false, Guid? BroadcastId = null,
    IReadOnlyCollection<string>? ExtraEmails = null, string? ActionText = null, string? SmsKind = null);

public sealed record InboxItemDto(Guid Id, Guid? PropertyId, string Category, string Title, string Body, string? Link, DateTimeOffset CreatedAtUtc, bool IsRead);

public sealed record InboxDto(int UnreadCount, IReadOnlyList<InboxItemDto> Items);

/// <summary><paramref name="SmsOff"/> null on save keeps the stored SMS choices (older clients do not send them).</summary>
public sealed record NotificationPreferencesDto(IReadOnlyList<string> PushOff, IReadOnlyList<string> EmailOff, bool QuietHours, IReadOnlyList<string> Categories,
    IReadOnlyList<string>? SmsOff = null, IReadOnlyList<string>? SmsCategories = null);

/// <summary>The SMS switches are the manager's; <paramref name="SmsMonthlyLimit"/> and <paramref name="SmsUsedThisMonth"/> are read-only here.</summary>
public sealed record NotificationSettingsDto(int ReminderDaysBefore, bool ReminderOnDueDate, string OverdueReminderDays, bool NotifyOwnerOfTenantDebt, bool NotifyNewCharges,
    bool SmsBeforeDue = false, bool SmsOverdue = false, bool SmsPaymentReceived = false, bool SmsBroadcast = false,
    int SmsMonthlyLimit = 0, int SmsUsedThisMonth = 0);

public sealed record BroadcastRequest(
    BroadcastTarget Target, IReadOnlyList<Guid>? TargetIds, string Title, string Body, bool Push, bool Email, bool AlsoAnnouncement, DateTimeOffset? ScheduledAtUtc,
    bool Sms = false);

public sealed record BroadcastDto(
    Guid Id, BroadcastTarget Target, string Title, bool Push, bool Email, DateTimeOffset ScheduledAtUtc, DateTimeOffset? SentAtUtc, int RecipientCount, int ReadCount,
    bool Sms = false);

/// <summary>Who a message would reach, and how many of them by SMS this month.</summary>
public sealed record RecipientPreviewDto(int RecipientCount, bool SmsAllowed, int SmsRecipientCount, int SmsRemaining);

public sealed record ReminderRunResult(int Sent);

/// <summary>
/// Plan section 3: one place that notifies a user — the in-app box always, push and e-mail by preference. Finance
/// messages (debts, reminders, receipts) are mandatory: a user picks the channel, not whether. Push waits for 08:00 in
/// quiet hours (22:00–08:00, Europe/Istanbul).
/// </summary>
public sealed class NotificationOperations(
    SiteManagementDbContext db,
    ISiteManagementPushOperations push,
    IPublishEndpoint publish,
    IConfiguration configuration,
    TimeProvider timeProvider,
    ILogger<NotificationOperations> logger)
{
    private static readonly TimeZoneInfo Istanbul = TimeZoneInfo.FindSystemTimeZoneById("Europe/Istanbul");
    private DateTimeOffset Now => timeProvider.GetUtcNow();
    private DateTime LocalNow => TimeZoneInfo.ConvertTime(Now, Istanbul).DateTime;
    private string WebBase => (configuration["SiteManagement:WebBaseUrl"] ?? "https://onalsitetakip.com").TrimEnd('/');

    public bool IsQuietHour => LocalNow.Hour is >= 22 or < 8;

    public async Task NotifyAsync(NotificationRequest request, CancellationToken ct)
    {
        var users = request.UserIds.Where(u => u != Guid.Empty).Distinct().ToList();
        var prefs = await db.NotificationPreferences.AsNoTracking().Where(p => users.Contains(p.UserId)).ToDictionaryAsync(p => p.UserId, ct);
        var profiles = await db.UserProfiles.AsNoTracking().Where(p => users.Contains(p.IdentityUserId)).ToDictionaryAsync(p => p.IdentityUserId, ct);
        var siteName = request.PropertyId is { } pid
            ? await db.Properties.AsNoTracking().Where(p => p.Id == pid).Select(p => p.Name).FirstOrDefaultAsync(ct) ?? "OnAl Site Takip"
            : "OnAl Site Takip";
        var emails = new List<string>();
        var pushNow = new List<Guid>();

        foreach (var user in users)
        {
            var pref = prefs.GetValueOrDefault(user);
            var pushOff = Off(pref?.PushOffJson);
            var emailOff = Off(pref?.EmailOffJson);
            var wantsPush = request.Push && (request.Mandatory || !pushOff.Contains(request.Category));
            var deferPush = wantsPush && (pref?.QuietHours ?? true) && IsQuietHour;
            db.UserNotifications.Add(new UserNotification
            {
                Id = Guid.NewGuid(), PropertyId = request.PropertyId, UserId = user, Category = request.Category, Title = Cut(request.Title, 160),
                Body = Cut(request.Body, 1000), Link = request.Link, BroadcastId = request.BroadcastId, PushPending = deferPush, CreatedAtUtc = Now
            });
            if (wantsPush && !deferPush) pushNow.Add(user);
            var wantsEmail = request.Email && (request.Mandatory || !emailOff.Contains(request.Category));
            if (wantsEmail && profiles.GetValueOrDefault(user)?.Email is { Length: > 3 } email) emails.Add(email);
        }
        if (request.ExtraEmails is not null) emails.AddRange(request.ExtraEmails);
        if (request is { SmsKind: { } smsKind, PropertyId: { } smsProperty })
            await QueueSmsAsync(smsProperty, siteName, smsKind, users, prefs, profiles, request, ct);

        foreach (var email in emails.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            await publish.Publish(new SiteManagementEmailRequestedV1(Guid.NewGuid(), request.PropertyId, siteName, email, request.Title,
                request.Title, request.Body.Split('\n', StringSplitOptions.RemoveEmptyEntries), request.Link is null ? null : WebBase + request.Link,
                request.ActionText ?? "Görüntüle", $"{WebBase}/panel/profil/bildirimler"), ct);
        }
        await db.SaveChangesAsync(ct);

        foreach (var user in pushNow)
        {
            try
            {
                await push.SendPushToUserAsync(user, new PushMessagePayload(request.Title, request.Body,
                    request.Link is null ? null : new Dictionary<string, string> { ["link"] = request.Link }), ct);
            }
            catch (Exception ex) { logger.LogWarning(ex, "Site Takip push failed for one user."); }
        }
    }

    // ---------------- SMS (28.11.2026) ----------------

    private int MonthKey => LocalNow.Year * 100 + LocalNow.Month;

    public static bool SmsAllowed(Property p, string kind) => p.SmsMonthlyLimit > 0 && kind switch
    {
        SmsKinds.BeforeDue => p.SmsBeforeDue,
        SmsKinds.Overdue => p.SmsOverdue,
        SmsKinds.Payment => p.SmsPaymentReceived,
        SmsKinds.Broadcast => p.SmsBroadcast,
        _ => false
    };

    public async Task<int> SmsUsedThisMonthAsync(Guid propertyId, CancellationToken ct)
    {
        var month = MonthKey;
        return await db.SmsDispatches.CountAsync(d => d.PropertyId == propertyId && d.Month == month, ct);
    }

    /// <summary>A phone number we can text: a Turkish mobile number (5XXXXXXXXX after removing 0, 90 or +90).</summary>
    public static string? SmsPhone(string? phone)
    {
        if (string.IsNullOrWhiteSpace(phone)) return null;
        var digits = new string(phone.Where(char.IsDigit).ToArray());
        if (digits.StartsWith("0090")) digits = digits[4..];
        else if (digits.StartsWith("90") && digits.Length == 12) digits = digits[2..];
        else if (digits.StartsWith('0') && digits.Length == 11) digits = digits[1..];
        return digits.Length == 10 && digits[0] == '5' ? digits : null;
    }

    /// <summary>"Site: Title. Body" on one line, cut to one SMS.</summary>
    public static string SmsText(string siteName, string title, string body)
    {
        var text = string.Join(' ', $"{siteName}: {title.TrimEnd('.')}. {body}".Split((char[])[' ', '\n', '\r', '\t'], StringSplitOptions.RemoveEmptyEntries));
        return text.Length <= SmsKinds.MaxLength ? text : text[..(SmsKinds.MaxLength - 1)].TrimEnd() + "…";
    }

    private async Task<int> QueueSmsAsync(Guid propertyId, string siteName, string kind, List<Guid> users,
        Dictionary<Guid, NotificationPreference> prefs, Dictionary<Guid, SiteUserProfile> profiles, NotificationRequest request, CancellationToken ct)
    {
        var property = await db.Properties.AsNoTracking().FirstOrDefaultAsync(p => p.Id == propertyId, ct);
        if (property is null || !SmsAllowed(property, kind)) return 0;
        var remaining = property.SmsMonthlyLimit - await SmsUsedThisMonthAsync(propertyId, ct)
            - db.SmsDispatches.Local.Count(d => d.PropertyId == propertyId && d.Month == MonthKey);
        var text = SmsText(siteName, request.Title, request.Body);
        var queued = 0;
        foreach (var user in users)
        {
            if (Off(prefs.GetValueOrDefault(user)?.SmsOffJson).Contains(request.Category)) continue;
            if (SmsPhone(profiles.GetValueOrDefault(user)?.PhoneNumber) is not { } phone) continue;
            if (remaining <= 0)
            {
                logger.LogInformation("Site {Property} reached its monthly SMS allowance; the rest get push and e-mail only.", propertyId);
                break;
            }
            await publish.Publish(new SiteManagementTextRequestedV1(Guid.NewGuid(), propertyId, user, phone, text), ct);
            db.SmsDispatches.Add(new SmsDispatch { Id = Guid.NewGuid(), PropertyId = propertyId, UserId = user, Kind = kind, Month = MonthKey, CreatedAtUtc = Now });
            remaining--; queued++;
        }
        return queued;
    }

    /// <summary>The users among <paramref name="users"/> an SMS in <paramref name="category"/> would reach.</summary>
    private async Task<int> SmsReachAsync(List<Guid> users, string category, CancellationToken ct)
    {
        var profiles = await db.UserProfiles.AsNoTracking().Where(p => users.Contains(p.IdentityUserId)).Select(p => new { p.IdentityUserId, p.PhoneNumber }).ToListAsync(ct);
        var off = (await db.NotificationPreferences.AsNoTracking().Where(p => users.Contains(p.UserId)).Select(p => new { p.UserId, p.SmsOffJson }).ToListAsync(ct))
            .Where(p => Off(p.SmsOffJson).Contains(category)).Select(p => p.UserId).ToHashSet();
        return profiles.Count(p => SmsPhone(p.PhoneNumber) is not null && !off.Contains(p.IdentityUserId));
    }

    /// <summary>Push messages held back during quiet hours go out once it is morning.</summary>
    public async Task<int> SendDeferredPushAsync(CancellationToken ct)
    {
        if (IsQuietHour) return 0;
        var pending = await db.UserNotifications.Where(n => n.PushPending).OrderBy(n => n.CreatedAtUtc).Take(500).ToListAsync(ct);
        foreach (var item in pending)
        {
            item.PushPending = false;
            try { await push.SendPushToUserAsync(item.UserId, new PushMessagePayload(item.Title, item.Body), ct); }
            catch (Exception ex) { logger.LogWarning(ex, "Deferred push failed."); }
        }
        await db.SaveChangesAsync(ct);
        return pending.Count;
    }

    // ---------------- Outbox ----------------

    /// <summary>Sends the notifications the finance changes left behind. Safe to call often and from several places.</summary>
    public async Task<int> FlushOutboxAsync(CancellationToken ct)
    {
        var items = await db.NotificationOutbox.OrderBy(i => i.CreatedAtUtc).Take(200).ToListAsync(ct);
        foreach (var item in items)
        {
            // Claim the row first: a second dispatcher that loaded it too deletes nothing and sends nothing.
            var claimed = await db.NotificationOutbox.Where(i => i.Id == item.Id).ExecuteDeleteAsync(ct);
            if (claimed == 0) continue;
            try { await SendOutboxAsync(item, ct); }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Site Takip notification {Kind} {Ref} failed.", item.Kind, item.RefId);
                if (item.Attempts < 5)
                {
                    db.ChangeTracker.Clear();
                    db.NotificationOutbox.Add(new NotificationOutboxItem { Id = Guid.NewGuid(), PropertyId = item.PropertyId, Kind = item.Kind, RefId = item.RefId, CreatedAtUtc = Now, Attempts = item.Attempts + 1 });
                    await db.SaveChangesAsync(ct);
                }
            }
            db.ChangeTracker.Clear();
        }
        return items.Count;
    }

    private async Task SendOutboxAsync(NotificationOutboxItem item, CancellationToken ct)
    {
        switch (item.Kind)
        {
            case NotificationEventKind.ChargesPublished:
            {
                var notify = await db.Properties.AsNoTracking().Where(p => p.Id == item.PropertyId).Select(p => p.NotifyNewCharges).FirstOrDefaultAsync(ct);
                if (!notify) return;
                var batch = await db.ChargeBatches.AsNoTracking().FirstOrDefaultAsync(b => b.Id == item.RefId, ct);
                if (batch is null || batch.Status != ChargeBatchStatus.Published) return;
                var lines = await db.Charges.AsNoTracking().Where(c => c.BatchId == batch.Id && c.UnitOccupancyId != null)
                    .Select(c => new { c.UnitOccupancyId, c.AmountMinorUnits, c.DueDate }).ToListAsync(ct);
                foreach (var group in lines.GroupBy(l => l.UnitOccupancyId!.Value))
                {
                    var users = await DebtorUsersAsync([group.Key], ct);
                    if (users.Count == 0) continue;
                    var due = group.Min(g => g.DueDate);
                    await NotifyAsync(new NotificationRequest(item.PropertyId, users, NotificationCategories.Charge, $"Yeni borç: {batch.Description}",
                        $"{Money(group.Sum(g => g.AmountMinorUnits))} tutarında borç eklendi. Son ödeme: {due:dd.MM.yyyy}.", "/panel/odemeler",
                        Push: true, Email: true, Mandatory: true, ActionText: "Öde"), ct);
                }
                return;
            }
            case NotificationEventKind.PaymentRecorded:
            {
                var entry = await db.LedgerEntries.AsNoTracking().FirstOrDefaultAsync(e => e.Id == item.RefId, ct);
                if (entry is null) return;
                var occupancies = await db.PaymentAllocations.AsNoTracking().Where(a => a.PaymentLedgerEntryId == entry.Id && !a.IsReleased)
                    .Join(db.Charges, a => a.ChargeId, c => c.Id, (a, c) => c.UnitOccupancyId).Where(o => o != null).Select(o => o!.Value).Distinct().ToListAsync(ct);
                if (occupancies.Count == 0 && entry.UnitOccupancyId is { } d) occupancies.Add(d);
                var users = await DebtorUsersAsync(occupancies, ct);
                await NotifyAsync(new NotificationRequest(item.PropertyId, users, NotificationCategories.Payment, "Ödemeniz alındı",
                    $"{Money(entry.AmountMinorUnits)} tahsil edildi. Makbuz no: {entry.ReceiptNumber}.", "/panel/odemeler",
                    Push: true, Email: true, Mandatory: true, ActionText: "Makbuzu gör", SmsKind: SmsKinds.Payment), ct);
                return;
            }
            case NotificationEventKind.NoticeCreated:
            {
                var notice = await db.PaymentNotices.AsNoTracking().FirstOrDefaultAsync(n => n.Id == item.RefId, ct);
                if (notice is null) return;
                var unit = await db.Units.AsNoTracking().Where(u => u.Id == notice.UnitId).Select(u => u.UnitNumber).FirstOrDefaultAsync(ct);
                await NotifyAsync(new NotificationRequest(item.PropertyId, await ManagersAsync(item.PropertyId, ct), NotificationCategories.Notice,
                    "Yeni havale bildirimi", $"Daire {unit}: {Money(notice.AmountMinorUnits)}, {notice.TransferDate:dd.MM.yyyy}, {notice.SenderName}.",
                    "/panel/yonetim/odeme-bildirimleri", Push: true, Email: false), ct);
                return;
            }
            case NotificationEventKind.InvitationCreated:
            {
                var inv = await db.PropertyInvitations.AsNoTracking().FirstOrDefaultAsync(i => i.Id == item.RefId, ct);
                if (inv is null || inv.IsRevoked || inv.AcceptedAtUtc != null) return;
                var role = inv.Role switch
                {
                    PropertyRole.PropertyManager => "site yöneticisi", PropertyRole.BoardMember => "yönetim kurulu üyesi",
                    PropertyRole.Auditor => "denetçi", PropertyRole.ResidentOwner => "kat maliki", PropertyRole.ResidentTenant => "kiracı",
                    _ => "personel"
                };
                await NotifyAsync(new NotificationRequest(item.PropertyId, [], NotificationCategories.Membership, "OnAl Site Takip'e davet edildiniz",
                    $"Sitemize {role} olarak katılmanız için davet gönderildi.\nDavet {TimeZoneInfo.ConvertTime(inv.ExpiresAtUtc, Istanbul):dd.MM.yyyy} tarihine kadar geçerlidir.",
                    $"/davet/{inv.InviteToken}", Push: false, Email: true, ExtraEmails: [inv.Email], ActionText: "Daveti kabul et"), ct);
                return;
            }
            case NotificationEventKind.NoticeRejected:
            {
                var notice = await db.PaymentNotices.AsNoTracking().FirstOrDefaultAsync(n => n.Id == item.RefId, ct);
                if (notice is null) return;
                await NotifyAsync(new NotificationRequest(item.PropertyId, [notice.SubmittedByUserId], NotificationCategories.Notice,
                    "Havale bildiriminiz onaylanmadı", $"{Money(notice.AmountMinorUnits)} tutarındaki bildirim reddedildi. Gerekçe: {notice.RejectionReason}",
                    "/panel/odemeler", Push: true, Email: true, Mandatory: true), ct);
                return;
            }
        }
    }

    // ---------------- Recipients ----------------

    /// <summary>The users behind a charge's debtor (and the owner of a tenant's unit, when the site wants that).</summary>
    public async Task<List<Guid>> DebtorUsersAsync(IEnumerable<Guid> occupancyIds, CancellationToken ct)
    {
        var ids = occupancyIds.Distinct().ToList();
        return await db.UnitOccupancies.AsNoTracking().Where(o => ids.Contains(o.Id) && o.IdentityUserId != null)
            .Select(o => o.IdentityUserId!.Value).Distinct().ToListAsync(ct);
    }

    public async Task<List<Guid>> ManagersAsync(Guid propertyId, CancellationToken ct) =>
        await db.PropertyMemberships.AsNoTracking().Where(m => m.PropertyId == propertyId && m.IsActive && m.Role == PropertyRole.PropertyManager)
            .Select(m => m.IdentityUserId).ToListAsync(ct);

    public async Task<List<Guid>> UnitResidentsAsync(Guid propertyId, Guid unitId, CancellationToken ct) =>
        await db.UnitOccupancies.AsNoTracking().Where(o => o.PropertyId == propertyId && o.UnitId == unitId && o.IsActive && o.IdentityUserId != null)
            .Select(o => o.IdentityUserId!.Value).Distinct().ToListAsync(ct);

    // ---------------- Inbox and preferences ----------------

    public async Task<InboxDto> InboxAsync(Guid userId, CancellationToken ct)
    {
        var unread = await db.UserNotifications.CountAsync(n => n.UserId == userId && n.ReadAtUtc == null, ct);
        var items = await db.UserNotifications.AsNoTracking().Where(n => n.UserId == userId).OrderByDescending(n => n.CreatedAtUtc).Take(100)
            .Select(n => new InboxItemDto(n.Id, n.PropertyId, n.Category, n.Title, n.Body, n.Link, n.CreatedAtUtc, n.ReadAtUtc != null)).ToListAsync(ct);
        return new InboxDto(unread, items);
    }

    public async Task MarkReadAsync(Guid userId, Guid? id, CancellationToken ct)
    {
        var query = db.UserNotifications.Where(n => n.UserId == userId && n.ReadAtUtc == null);
        if (id is { } one) query = query.Where(n => n.Id == one);
        foreach (var item in await query.ToListAsync(ct)) item.ReadAtUtc = Now;
        await db.SaveChangesAsync(ct);
    }

    public async Task<NotificationPreferencesDto> GetPreferencesAsync(Guid userId, CancellationToken ct)
    {
        var p = await db.NotificationPreferences.AsNoTracking().FirstOrDefaultAsync(x => x.UserId == userId, ct);
        return new NotificationPreferencesDto(Off(p?.PushOffJson).ToList(), Off(p?.EmailOffJson).ToList(), p?.QuietHours ?? true, NotificationCategories.All,
            Off(p?.SmsOffJson).ToList(), SmsKinds.Categories);
    }

    public async Task<NotificationPreferencesDto> SetPreferencesAsync(Guid userId, NotificationPreferencesDto req, CancellationToken ct)
    {
        var p = await db.NotificationPreferences.FirstOrDefaultAsync(x => x.UserId == userId, ct);
        if (p is null) { p = new NotificationPreference { Id = Guid.NewGuid(), UserId = userId }; db.NotificationPreferences.Add(p); }
        p.PushOffJson = JsonSerializer.Serialize(req.PushOff.Intersect(NotificationCategories.All));
        p.EmailOffJson = JsonSerializer.Serialize(req.EmailOff.Intersect(NotificationCategories.All));
        if (req.SmsOff is not null) p.SmsOffJson = JsonSerializer.Serialize(req.SmsOff.Intersect(SmsKinds.Categories));
        p.QuietHours = req.QuietHours;
        p.UpdatedAtUtc = Now;
        await db.SaveChangesAsync(ct);
        return await GetPreferencesAsync(userId, ct);
    }

    // ---------------- Site settings ----------------

    public async Task<NotificationSettingsDto> GetSettingsAsync(Guid propertyId, CancellationToken ct)
    {
        var p = await db.Properties.AsNoTracking().FirstAsync(x => x.Id == propertyId, ct);
        return new NotificationSettingsDto(p.ReminderDaysBefore, p.ReminderOnDueDate, p.OverdueReminderDays, p.NotifyOwnerOfTenantDebt, p.NotifyNewCharges,
            p.SmsBeforeDue, p.SmsOverdue, p.SmsPaymentReceived, p.SmsBroadcast, p.SmsMonthlyLimit, await SmsUsedThisMonthAsync(propertyId, ct));
    }

    public async Task<NotificationSettingsDto> SetSettingsAsync(Guid propertyId, NotificationSettingsDto req, CancellationToken ct)
    {
        var days = ParseDays(req.OverdueReminderDays);
        if (req.ReminderDaysBefore is < 0 or > 15) throw new FinanceRuleException("Reminder.Before", "Hatırlatma günü 0 ile 15 arasında olmalıdır.");
        var p = await db.Properties.FirstAsync(x => x.Id == propertyId, ct);
        p.ReminderDaysBefore = req.ReminderDaysBefore;
        p.ReminderOnDueDate = req.ReminderOnDueDate;
        p.OverdueReminderDays = string.Join(",", days);
        p.NotifyOwnerOfTenantDebt = req.NotifyOwnerOfTenantDebt;
        p.NotifyNewCharges = req.NotifyNewCharges;
        p.SmsBeforeDue = req.SmsBeforeDue;
        p.SmsOverdue = req.SmsOverdue;
        p.SmsPaymentReceived = req.SmsPaymentReceived;
        p.SmsBroadcast = req.SmsBroadcast;
        await db.SaveChangesAsync(ct);
        return await GetSettingsAsync(propertyId, ct);
    }

    private static int[] ParseDays(string? raw)
    {
        var parts = (raw ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var days = new List<int>();
        foreach (var part in parts)
        {
            if (!int.TryParse(part, out var d) || d is < 1 or > 365) throw new FinanceRuleException("Reminder.Overdue", "Gecikme hatırlatma günleri 1–365 arası sayılar olmalıdır (ör. 1,7,30).");
            days.Add(d);
        }
        return days.Distinct().Order().Take(6).ToArray();
    }

    // ---------------- Reminders ----------------

    /// <summary>Plan section 3: before the due date, on it, and N days after — only for a charge that still has a balance; once each.</summary>
    public async Task<ReminderRunResult> RunRemindersAsync(Guid propertyId, DateOnly today, CancellationToken ct)
    {
        var p = await db.Properties.AsNoTracking().FirstAsync(x => x.Id == propertyId, ct);
        var overdueDays = ParseDays(p.OverdueReminderDays);
        var open = await db.Charges.AsNoTracking()
            .Where(c => c.PropertyId == propertyId && (c.Status == ChargeStatus.Open || c.Status == ChargeStatus.PartiallyPaid) && c.UnitOccupancyId != null)
            .Where(c => db.ChargeBatches.Any(b => b.Id == c.BatchId && b.Status == ChargeBatchStatus.Published))
            .ToListAsync(ct);
        var ids = open.Select(c => c.Id).ToList();
        var sent = (await db.ReminderDispatchLogs.AsNoTracking().Where(r => ids.Contains(r.LedgerEntryId)).Select(r => new { r.LedgerEntryId, r.ReminderKind }).ToListAsync(ct))
            .Select(r => (r.LedgerEntryId, r.ReminderKind)).ToHashSet();

        var count = 0;
        foreach (var charge in open)
        {
            var days = today.DayNumber - charge.DueDate.DayNumber;
            string? kind = null, title = null;
            var remaining = Money(charge.AmountMinorUnits - charge.PaidMinorUnits);
            if (p.ReminderDaysBefore > 0 && days == -p.ReminderDaysBefore) { kind = $"Before{p.ReminderDaysBefore}"; title = $"Son ödeme {charge.DueDate:dd.MM.yyyy}"; }
            else if (p.ReminderOnDueDate && days == 0) { kind = "Due"; title = "Bugün son ödeme günü"; }
            else if (overdueDays.Contains(days)) { kind = $"Overdue{days}"; title = $"Ödemeniz {days} gün gecikti"; }
            if (kind is null || sent.Contains((charge.Id, kind))) continue;

            // ReminderDispatchLog.LedgerEntryId holds the charge id here (one row per charge and kind; unique index).
            db.ReminderDispatchLogs.Add(new ReminderDispatchLog { Id = Guid.NewGuid(), PropertyId = propertyId, LedgerEntryId = charge.Id, ReminderKind = kind, DispatchedAtUtc = Now });
            var users = await DebtorUsersAsync([charge.UnitOccupancyId!.Value], ct);
            if (kind.StartsWith("Overdue") && p.NotifyOwnerOfTenantDebt && charge.DebtorRole == OccupancyRole.Tenant)
                users.AddRange(await db.UnitOccupancies.AsNoTracking().Where(o => o.UnitId == charge.UnitId && o.IsActive && o.Role == OccupancyRole.Owner && o.IdentityUserId != null)
                    .Select(o => o.IdentityUserId!.Value).ToListAsync(ct));
            await NotifyAsync(new NotificationRequest(propertyId, users, NotificationCategories.Reminder, title!,
                $"{charge.Description}: kalan {remaining}.", "/panel/odemeler", Push: true, Email: !kind.StartsWith("Before"), Mandatory: true, ActionText: "Öde",
                SmsKind: kind.StartsWith("Overdue") ? SmsKinds.Overdue : SmsKinds.BeforeDue), ct);
            count++;
        }
        await db.SaveChangesAsync(ct);
        return new ReminderRunResult(count);
    }

    // ---------------- Broadcasts ----------------

    public async Task<BroadcastDto> CreateBroadcastAsync(Guid propertyId, BroadcastRequest req, Guid actor, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(req.Title) || string.IsNullOrWhiteSpace(req.Body)) throw new FinanceRuleException("Broadcast.Text", "Başlık ve metin zorunludur.");
        if (!req.Push && !req.Email && !req.Sms) throw new FinanceRuleException("Broadcast.Channel", "En az bir kanal seçin.");
        if (req.Target is BroadcastTarget.Blocks or BroadcastTarget.Units && (req.TargetIds is null || req.TargetIds.Count == 0))
            throw new FinanceRuleException("Broadcast.Target", "Blok veya daire seçin.");
        if (req.Target is BroadcastTarget.Blocks or BroadcastTarget.Units && req.TargetIds is { Count: > 0 } targetList)
        {
            var targetIds = targetList.Distinct().ToArray();
            var valid = req.Target == BroadcastTarget.Blocks
                ? await db.Blocks.CountAsync(x => x.PropertyId == propertyId && targetIds.Contains(x.Id), ct)
                : await db.Units.CountAsync(x => x.PropertyId == propertyId && targetIds.Contains(x.Id), ct);
            if (valid != targetIds.Length) throw new FinanceRuleException("Broadcast.Target", "Seçilen blok/daire bu sitede değil.");
        }
        if (req.Title.Length > 160 || req.Body.Length > 2000) throw new FinanceRuleException("Broadcast.Length", "Başlık en çok 160, metin en çok 2000 karakter olabilir.");
        if (req.ScheduledAtUtc is { } at && at < Now.AddMinutes(-1)) throw new FinanceRuleException("Broadcast.Past", "Gönderim zamanı geçmişte olamaz.");
        if (req.Sms)
        {
            var preview = await PreviewRecipientsAsync(propertyId, req.Target, req.TargetIds, ct);
            if (!preview.SmsAllowed) throw new FinanceRuleException("Broadcast.SmsOff", "Bu sitede toplu SMS kapalı ya da aylık SMS hakkı tanımlı değil.");
            if (preview.SmsRecipientCount > preview.SmsRemaining)
                throw new FinanceRuleException("Broadcast.SmsLimit",
                    $"Bu ay {preview.SmsRemaining} SMS hakkınız kaldı; seçilen kişilerden {preview.SmsRecipientCount} tanesine SMS gider. Hedefi daraltın ya da SMS'siz gönderin.");
        }
        var broadcast = new Broadcast
        {
            Id = Guid.NewGuid(), PropertyId = propertyId, Target = req.Target, TargetIdsJson = JsonSerializer.Serialize(req.TargetIds ?? []),
            Title = req.Title.Trim(), Body = req.Body.Trim(), Push = req.Push, Email = req.Email, Sms = req.Sms, AlsoAnnouncement = req.AlsoAnnouncement,
            ScheduledAtUtc = req.ScheduledAtUtc ?? Now, CreatedByUserId = actor, CreatedAtUtc = Now
        };
        db.Broadcasts.Add(broadcast);
        await db.SaveChangesAsync(ct);
        if (broadcast.ScheduledAtUtc <= Now) await SendBroadcastAsync(broadcast, ct);
        return (await GetBroadcastsAsync(propertyId, ct)).First(b => b.Id == broadcast.Id);
    }

    public async Task<int> SendDueBroadcastsAsync(CancellationToken ct)
    {
        var due = await db.Broadcasts.Where(b => b.SentAtUtc == null && b.ScheduledAtUtc <= Now).ToListAsync(ct);
        foreach (var b in due) await SendBroadcastAsync(b, ct);
        return due.Count;
    }

    public async Task<RecipientPreviewDto> PreviewRecipientsAsync(Guid propertyId, BroadcastTarget target, IReadOnlyList<Guid>? ids, CancellationToken ct)
    {
        var users = await ResolveTargetAsync(propertyId, target, ids ?? [], ct);
        var property = await db.Properties.AsNoTracking().FirstAsync(p => p.Id == propertyId, ct);
        var allowed = SmsAllowed(property, SmsKinds.Broadcast);
        return new RecipientPreviewDto(users.Count, allowed, allowed ? await SmsReachAsync(users, NotificationCategories.Announcement, ct) : 0,
            Math.Max(0, property.SmsMonthlyLimit - await SmsUsedThisMonthAsync(propertyId, ct)));
    }

    private async Task<List<Guid>> ResolveTargetAsync(Guid propertyId, BroadcastTarget target, IReadOnlyList<Guid> ids, CancellationToken ct)
    {
        var occupancies = db.UnitOccupancies.AsNoTracking().Where(o => o.PropertyId == propertyId && o.IsActive && o.IdentityUserId != null);
        var today = DateOnly.FromDateTime(LocalNow);
        var idArr = ids.Distinct().ToArray();
        List<Guid> users = target switch
        {
            BroadcastTarget.Blocks => await occupancies.Where(o => db.Units.Any(u => u.Id == o.UnitId && idArr.Contains(u.BlockId))).Select(o => o.IdentityUserId!.Value).ToListAsync(ct),
            BroadcastTarget.Units => await occupancies.Where(o => idArr.Contains(o.UnitId)).Select(o => o.IdentityUserId!.Value).ToListAsync(ct),
            BroadcastTarget.Owners => await occupancies.Where(o => o.Role == OccupancyRole.Owner).Select(o => o.IdentityUserId!.Value).ToListAsync(ct),
            BroadcastTarget.Tenants => await occupancies.Where(o => o.Role == OccupancyRole.Tenant).Select(o => o.IdentityUserId!.Value).ToListAsync(ct),
            BroadcastTarget.Debtors => await occupancies.Where(o => db.Charges.Any(c => c.UnitOccupancyId == o.Id && c.DueDate < today
                    && (c.Status == ChargeStatus.Open || c.Status == ChargeStatus.PartiallyPaid))).Select(o => o.IdentityUserId!.Value).ToListAsync(ct),
            BroadcastTarget.Staff => await db.PropertyMemberships.AsNoTracking().Where(m => m.PropertyId == propertyId && m.IsActive && m.Role == PropertyRole.Staff)
                .Select(m => m.IdentityUserId).ToListAsync(ct),
            _ => await db.PropertyMemberships.AsNoTracking().Where(m => m.PropertyId == propertyId && m.IsActive).Select(m => m.IdentityUserId).ToListAsync(ct)
        };
        return users.Distinct().ToList();
    }

    private async Task SendBroadcastAsync(Broadcast b, CancellationToken ct)
    {
        var users = await ResolveTargetAsync(b.PropertyId, b.Target, JsonSerializer.Deserialize<List<Guid>>(b.TargetIdsJson) ?? [], ct);
        b.SentAtUtc = Now;
        b.RecipientCount = users.Count;
        if (b.AlsoAnnouncement)
            db.Announcements.Add(new Announcement { Id = Guid.NewGuid(), PropertyId = b.PropertyId, Title = b.Title, Content = b.Body, CreatedByUserId = b.CreatedByUserId, CreatedAtUtc = Now });
        await db.SaveChangesAsync(ct);
        await NotifyAsync(new NotificationRequest(b.PropertyId, users, NotificationCategories.Announcement, b.Title, b.Body, "/panel/duyurular",
            b.Push, b.Email, BroadcastId: b.Id, SmsKind: b.Sms ? SmsKinds.Broadcast : null), ct);
    }

    public async Task<IReadOnlyList<BroadcastDto>> GetBroadcastsAsync(Guid propertyId, CancellationToken ct) =>
        await db.Broadcasts.AsNoTracking().Where(b => b.PropertyId == propertyId).OrderByDescending(b => b.CreatedAtUtc).Take(100)
            .Select(b => new BroadcastDto(b.Id, b.Target, b.Title, b.Push, b.Email, b.ScheduledAtUtc, b.SentAtUtc, b.RecipientCount,
                db.UserNotifications.Count(n => n.BroadcastId == b.Id && n.ReadAtUtc != null), b.Sms)).ToListAsync(ct);

    // ---------------- Helpers ----------------

    private static HashSet<string> Off(string? json) => string.IsNullOrWhiteSpace(json) ? [] : (JsonSerializer.Deserialize<HashSet<string>>(json) ?? []);

    private static string Cut(string value, int max) => value.Length <= max ? value : value[..max];

    public static string Money(long minor) => (minor / 100m).ToString("#,##0.00", System.Globalization.CultureInfo.GetCultureInfo("tr-TR")) + " TL";
}
