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

    /// <summary>
    /// 15.12.2026: the phone's notification channel for a category; the app creates these channels and each one can be
    /// muted on its own in the phone's settings.
    /// </summary>
    public static string Channel(string category) => category switch
    {
        Charge or Reminder or Payment => "odemeler",
        Ticket => "talepler",
        Announcement => "duyurular",
        Parcel or Visitor => "kapi",
        _ => "yonetim"
    };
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
    IReadOnlyCollection<string>? ExtraEmails = null, string? ActionText = null, string? SmsKind = null,
    Guid? UnitId = null, IReadOnlyCollection<Guid>? Contacts = null, IReadOnlyDictionary<Guid, string>? ContactLinks = null);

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
    Guid Id, BroadcastTarget Target, string Title, bool Push, bool Email, DateTimeOffset ScheduledAtUtc, DateTimeOffset? SentAtUtc, int RecipientCount, int? ReadCount,
    bool Sms = false);

/// <summary>Who a message would reach, and how many of them by SMS this month.</summary>
/// <param name="ContactCount">15.12.2026: residents with no app account reached by e-mail or SMS at the contact on their record.</param>
public sealed record RecipientPreviewDto(int RecipientCount, bool SmsAllowed, int SmsRecipientCount, int SmsRemaining, int ContactCount = 0);

public sealed record ReminderRunResult(int Sent);

/// <summary>15.12.2026: a reminder the manager sends now to the debtors of the chosen units.</summary>
public sealed record DebtReminderRequest(IReadOnlyList<Guid> UnitIds, bool Push, bool Email, bool Sms, string? Note);

/// <param name="Units">Units that had an open debt.</param><param name="People">Debtors reminded (one message each).</param>
/// <param name="Unreachable">Debtors with no app account, e-mail or (when SMS is on) phone.</param>
public sealed record DebtReminderResult(int Units, int People, int Unreachable, bool SmsAllowed);

/// <summary>
/// Plan section 3: one place that notifies a user — the in-app box always, push and e-mail by preference. Finance
/// messages (debts, reminders, receipts) are mandatory: a user picks the channel, not whether. Push waits for 08:00 in
/// quiet hours (22:00–08:00, Europe/Istanbul).
/// </summary>
public sealed class NotificationOperations(
    SiteManagementDbContext db,
    IPublishEndpoint publish,
    IConfiguration configuration,
    TimeProvider timeProvider,
    IInboxReadCounts inboxReads,
    ILogger<NotificationOperations> logger)
{
    private static readonly TimeZoneInfo Istanbul = TimeZoneInfo.FindSystemTimeZoneById("Europe/Istanbul");
    private DateTimeOffset Now => timeProvider.GetUtcNow();
    private DateTime LocalNow => TimeZoneInfo.ConvertTime(Now, Istanbul).DateTime;
    private string WebBase => (configuration["SiteManagement:WebBaseUrl"] ?? "https://onalsitetakip.com").TrimEnd('/');

    public bool IsQuietHour => LocalNow.Hour is >= 22 or < 8;

    /// <summary>The mobile app's key in notification-service (its Firebase project).</summary>
    public const string PushApp = "site-takip";

    /// <summary>08:00 Istanbul after a quiet hour: the earliest a held-back push may go.</summary>
    public DateTimeOffset QuietHoursEnd
    {
        get
        {
            var local = LocalNow;
            var morning = local.Date.AddHours(8);
            if (local.Hour >= 22) morning = morning.AddDays(1);
            return new DateTimeOffset(morning, Istanbul.GetUtcOffset(morning));
        }
    }

    public async Task NotifyAsync(NotificationRequest request, CancellationToken ct)
    {
        var users = request.UserIds.Where(u => u != Guid.Empty).Distinct().ToList();
        var prefs = await db.NotificationPreferences.AsNoTracking().Where(p => users.Contains(p.UserId)).ToDictionaryAsync(p => p.UserId, ct);
        var profiles = await db.UserProfiles.AsNoTracking().Where(p => users.Contains(p.IdentityUserId)).ToDictionaryAsync(p => p.IdentityUserId, ct);
        var siteName = request.PropertyId is { } pid
            ? await db.Properties.AsNoTracking().Where(p => p.Id == pid).Select(p => p.Name).FirstOrDefaultAsync(ct) ?? "OnAl Site Takip"
            : "OnAl Site Takip";
        var emails = new List<(string Address, Guid? User)>();
        var pushNow = new List<Guid>();
        var pushMorning = new List<Guid>();

        foreach (var user in users)
        {
            var pref = prefs.GetValueOrDefault(user);
            var pushOff = Off(pref?.PushOffJson);
            var emailOff = Off(pref?.EmailOffJson);
            var wantsPush = request.Push && (request.Mandatory || !pushOff.Contains(request.Category));
            var deferPush = wantsPush && (pref?.QuietHours ?? true) && IsQuietHour;
            if (wantsPush) (deferPush ? pushMorning : pushNow).Add(user);
            var wantsEmail = request.Email && (request.Mandatory || !emailOff.Contains(request.Category));
            if (wantsEmail && profiles.GetValueOrDefault(user)?.Email is { Length: > 3 } email) emails.Add((email, user));
        }
        if (request.ExtraEmails is not null) emails.AddRange(request.ExtraEmails.Select(e => (e, (Guid?)null)));
        if (request is { SmsKind: { } smsKind, PropertyId: { } smsProperty })
            await QueueSmsAsync(smsProperty, siteName, smsKind, users, prefs, profiles, request, ct);

        foreach (var (email, user) in emails.DistinctBy(e => e.Address, StringComparer.OrdinalIgnoreCase))
        {
            await publish.Publish(new SiteManagementEmailRequestedV1(Guid.NewGuid(), request.PropertyId, siteName, email, request.Title,
                request.Title, request.Body.Split('\n', StringSplitOptions.RemoveEmptyEntries), request.Link is null ? null : WebBase + request.Link,
                request.ActionText ?? "Görüntüle", $"{WebBase}/panel/profil/bildirimler"), ct);
            if (user is { } u) Log(request, u, null, request.UnitId, "email", MaskEmail(email));
        }
        foreach (var user in pushNow.Concat(pushMorning)) Log(request, user, null, request.UnitId, "push", "");
        if (request is { Contacts.Count: > 0, PropertyId: { } contactProperty })
            await ContactAsync(contactProperty, siteName, request, ct);
        // The in-app inbox (28.11.2026) and push live in notification-service; in quiet hours push is held back until 08:00.
        if (users.Count > 0)
            await publish.Publish(new InboxNotificationsRequestedV1(Guid.NewGuid(), PushApp, users, request.Category, Cut(request.Title, 160), Cut(request.Body, 1000),
                request.Link, request.PropertyId?.ToString(), request.BroadcastId), ct);
        // Push goes through notification-service (28.11.2026); in quiet hours it is held back until 08:00.
        var pushData = new Dictionary<string, string>
        {
            ["category"] = request.Category, ["channel"] = NotificationCategories.Channel(request.Category)
        };
        if (request.PropertyId is { } pushProperty) pushData["siteId"] = pushProperty.ToString();
        if (pushNow.Count > 0)
            await publish.Publish(new PushNotificationRequestedV1(Guid.NewGuid(), PushApp, pushNow, Cut(request.Title, 160), Cut(request.Body, 500), request.Link,
                pushData), ct);
        if (pushMorning.Count > 0)
            await publish.Publish(new PushNotificationRequestedV1(Guid.NewGuid(), PushApp, pushMorning, Cut(request.Title, 160), Cut(request.Body, 500), request.Link,
                pushData, QuietHoursEnd), ct);
        await db.SaveChangesAsync(ct);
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
            Log(request, user, null, request.UnitId, "sms", MaskPhone(phone));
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

    // ---------------- Residents without an account (14.12.2026) ----------------

    /// <summary>
    /// A resident with no app account gets the same finance messages by e-mail and, where the site allows that kind, by
    /// SMS, at the phone and address on their resident record. Each carries a personal payment link; its page also lets
    /// them stop these messages. People the manager marked "no contact" get nothing.
    /// </summary>
    private async Task ContactAsync(Guid propertyId, string siteName, NotificationRequest request, CancellationToken ct)
    {
        var ids = request.Contacts!.Distinct().ToList();
        var people = await db.UnitOccupancies.AsNoTracking()
            .Where(o => o.PropertyId == propertyId && ids.Contains(o.Id) && (o.IdentityUserId == null || o.IdentityUserId == Guid.Empty) && !o.NoContact).ToListAsync(ct);
        if (people.Count == 0) return;
        var property = await db.Properties.AsNoTracking().FirstAsync(p => p.Id == propertyId, ct);
        var smsKind = request.SmsKind;
        var smsOn = smsKind is not null && SmsAllowed(property, smsKind);
        var remaining = smsOn ? property.SmsMonthlyLimit - await SmsUsedThisMonthAsync(propertyId, ct)
            - db.SmsDispatches.Local.Count(d => d.PropertyId == propertyId && d.Month == MonthKey) : 0;
        foreach (var person in people)
        {
            var email = person.Email is { Length: > 3 } e && e.Contains('@') ? e.Trim() : null;
            var phone = smsOn ? SmsPhone(person.PhoneNumber) : null;
            if (email is null && phone is null) continue;
            // 19.12.2026: a general assembly call carries its own personal link instead of the payment link.
            var link = request.ContactLinks?.GetValueOrDefault(person.Id) is { } own ? WebBase + own : $"{WebBase}/o/{NewPaymentLink(propertyId, person.Id)}";
            if (email is not null && (request.Email || request.Push))
            {
                await publish.Publish(new SiteManagementEmailRequestedV1(Guid.NewGuid(), propertyId, siteName, email, request.Title, request.Title,
                    request.Body.Split('\n', StringSplitOptions.RemoveEmptyEntries), link,
                    request.ContactLinks is not null ? "Çağrıyı gör" : request.Category == NotificationCategories.Announcement ? "Site hesabımı gör" : "Borcumu gör ve öde", link), ct);
                Log(request, null, person.Id, person.UnitId, "email", MaskEmail(email));
            }
            if (phone is not null)
            {
                if (remaining <= 0)
                {
                    logger.LogInformation("Site {Property} reached its monthly SMS allowance; residents without an account get e-mail only.", propertyId);
                    continue;
                }
                await publish.Publish(new SiteManagementTextRequestedV1(Guid.NewGuid(), propertyId, Guid.Empty, phone, SmsTextWithLink(siteName, request.Title, request.Body, link)), ct);
                db.SmsDispatches.Add(new SmsDispatch { Id = Guid.NewGuid(), PropertyId = propertyId, UserId = Guid.Empty, Kind = smsKind!, Month = MonthKey, CreatedAtUtc = Now });
                Log(request, null, person.Id, person.UnitId, "sms", MaskPhone(phone));
                remaining--;
            }
        }
    }

    /// <summary>A new personal payment link (12 random letters and digits, 60 days); only its hash is stored.</summary>
    public string NewPaymentLink(Guid propertyId, Guid occupancyId)
    {
        const string alphabet = "abcdefghijkmnopqrstuvwxyzABCDEFGHJKLMNPQRSTUVWXYZ23456789";
        var token = new string(System.Security.Cryptography.RandomNumberGenerator.GetItems<char>(alphabet, 12));
        db.PaymentLinks.Add(new PaymentLink
        {
            Id = Guid.NewGuid(), PropertyId = propertyId, OccupancyId = occupancyId, TokenHash = HashToken(token),
            CreatedAtUtc = Now, ExpiresAtUtc = Now.AddDays(60)
        });
        return token;
    }

    public static string HashToken(string token) =>
        Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(token))).ToLowerInvariant();

    /// <summary>The SMS text cut so the link always fits in one message.</summary>
    public static string SmsTextWithLink(string siteName, string title, string body, string link)
    {
        var room = SmsKinds.MaxLength - link.Length - 1;
        var text = string.Join(' ', $"{siteName}: {title.TrimEnd('.')}. {body}".Split((char[])[' ', '\n', '\r', '\t'], StringSplitOptions.RemoveEmptyEntries));
        if (text.Length > room) text = text[..Math.Max(0, room - 1)].TrimEnd() + "…";
        return $"{text} {link}";
    }

    private void Log(NotificationRequest request, Guid? user, Guid? occupancy, Guid? unit, string channel, string recipient)
    {
        if (request.PropertyId is not { } propertyId) return;
        db.MessageLogs.Add(new MessageLog
        {
            Id = Guid.NewGuid(), PropertyId = propertyId, UnitId = unit, OccupancyId = occupancy, UserId = user, Channel = channel,
            Recipient = Cut(recipient, 80), Category = Cut(request.Category, 40), Title = Cut(request.Title, 160), CreatedAtUtc = Now
        });
    }

    public static string MaskPhone(string phone)
    {
        var d = new string(phone.Where(char.IsDigit).ToArray());
        if (d.Length == 10) d = "0" + d;
        return d.Length >= 6 ? $"{d[..4]} *** ** {d[^2..]}" : "***";
    }

    public static string MaskEmail(string email)
    {
        var at = email.IndexOf('@');
        return at <= 0 ? "***" : $"{email[0]}***{email[at..]}";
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

    /// <summary>What is left unallocated of the payments recorded for one occupancy (its advance).</summary>
    private async Task<long> AdvanceLeftAsync(Guid propertyId, Guid occupancyId, CancellationToken ct)
    {
        var payments = db.LedgerEntries.AsNoTracking().Where(e => e.PropertyId == propertyId && e.UnitOccupancyId == occupancyId
            && e.EntryType == LedgerEntryType.PaymentCredit && !db.LedgerEntries.Any(r => r.ReversalOfEntryId == e.Id));
        var paid = await payments.SumAsync(e => (long?)e.AmountMinorUnits, ct) ?? 0;
        var used = await db.PaymentAllocations.AsNoTracking().Where(a => !a.IsReleased && payments.Select(p => p.Id).Contains(a.PaymentLedgerEntryId))
            .SumAsync(a => (long?)a.AmountMinorUnits, ct) ?? 0;
        return paid - used;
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
                    .Select(c => new { c.UnitOccupancyId, c.UnitId, c.AmountMinorUnits, c.PaidMinorUnits, c.DueDate }).ToListAsync(ct);
                foreach (var group in lines.GroupBy(l => l.UnitOccupancyId!.Value))
                {
                    var users = await DebtorUsersAsync([group.Key], ct);
                    var due = group.Min(g => g.DueDate);
                    long total = group.Sum(g => g.AmountMinorUnits), covered = group.Sum(g => g.PaidMinorUnits);
                    // 21.12.2026: the advance was applied at publish; say what it covered instead of asking for the full amount.
                    var body = covered <= 0
                        ? $"{Money(total)} tutarında borç eklendi. Son ödeme: {due:dd.MM.yyyy}."
                        : covered >= total
                            ? $"{Money(total)} tutarında borç eklendi ve avansınızdan karşılandı. Ödemeniz gereken bir tutar yok." + (await AdvanceLeftAsync(item.PropertyId, group.Key, ct) is > 0 and var left ? $" Kalan avans: {Money(left)}." : "")
                            : $"{Money(total)} tutarında borç eklendi. {Money(covered)} avansınızdan düşüldü, ödenecek {Money(total - covered)}. Son ödeme: {due:dd.MM.yyyy}.";
                    await NotifyAsync(new NotificationRequest(item.PropertyId, users, NotificationCategories.Charge, $"Yeni borç: {batch.Description}",
                        body, "/panel/odemeler",
                        Push: true, Email: true, Mandatory: true, ActionText: covered >= total ? "Hesabı gör" : "Öde", UnitId: group.First().UnitId, Contacts: [group.Key]), ct);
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
                    Push: true, Email: true, Mandatory: true, ActionText: "Makbuzu gör", SmsKind: SmsKinds.Payment,
                    UnitId: entry.UnitId, Contacts: occupancies), ct);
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

    // ---------------- Manager's debt reminders (15.12.2026) ----------------

    public async Task<DebtReminderResult> SendDebtRemindersAsync(Guid propertyId, DebtReminderRequest req, CancellationToken ct)
    {
        if (req.UnitIds is not { Count: > 0 }) throw new FinanceRuleException("DebtReminder.Units", "Daire seçin.");
        if (req.UnitIds.Count > 500) throw new FinanceRuleException("DebtReminder.Units", "Bir seferde en çok 500 daire seçilebilir.");
        if (!req.Push && !req.Email && !req.Sms) throw new FinanceRuleException("DebtReminder.Channel", "En az bir kanal seçin.");
        var note = req.Note?.Trim();
        if (note is { Length: > 300 }) throw new FinanceRuleException("DebtReminder.Note", "Not en çok 300 karakter olabilir.");
        var unitIds = req.UnitIds.Distinct().ToArray();
        if (await db.Units.CountAsync(u => u.PropertyId == propertyId && unitIds.Contains(u.Id), ct) != unitIds.Length)
            throw new FinanceRuleException("DebtReminder.Units", "Seçilen daire bu sitede değil.");
        var property = await db.Properties.AsNoTracking().FirstAsync(p => p.Id == propertyId, ct);
        var smsAllowed = SmsAllowed(property, SmsKinds.Overdue);
        var today = DateOnly.FromDateTime(LocalNow);

        var open = await db.Charges.AsNoTracking()
            .Where(c => c.PropertyId == propertyId && unitIds.Contains(c.UnitId) && c.UnitOccupancyId != null
                && (c.Status == ChargeStatus.Open || c.Status == ChargeStatus.PartiallyPaid))
            .Where(c => db.ChargeBatches.Any(b => b.Id == c.BatchId && b.Status == ChargeBatchStatus.Published))
            .ToListAsync(ct);
        var groups = open.GroupBy(c => c.UnitOccupancyId!.Value).ToList();
        var occupancyIds = groups.Select(g => g.Key).ToList();
        var people = await db.UnitOccupancies.AsNoTracking().Where(o => occupancyIds.Contains(o.Id))
            .Select(o => new { o.Id, o.IdentityUserId, o.Email, o.PhoneNumber, o.NoContact }).ToDictionaryAsync(o => o.Id, ct);

        var reached = 0; var unreachable = 0;
        foreach (var group in groups)
        {
            var person = people.GetValueOrDefault(group.Key);
            var hasAccount = person?.IdentityUserId is not null;
            var canContact = person is { NoContact: false } && (req.Email && person.Email is { Length: > 3 } e && e.Contains('@')
                || req.Sms && smsAllowed && SmsPhone(person.PhoneNumber) is not null);
            if (!hasAccount && !canContact) { unreachable++; continue; }
            var items = group.OrderBy(c => c.DueDate).ToList();
            var remaining = items.Sum(c => c.AmountMinorUnits - c.PaidMinorUnits);
            var late = items.Where(c => c.DueDate < today).ToList();
            var title = late.Count > 0 ? "Gecikmiş borcunuz var" : "Borç hatırlatması";
            var body = items.Count == 1
                ? $"{items[0].Description}: kalan {Money(remaining)}."
                : $"{items.Count} borç: toplam kalan {Money(remaining)}" + (late.Count > 0 ? $", gecikmiş {Money(late.Sum(c => c.AmountMinorUnits - c.PaidMinorUnits))}." : ".");
            if (!string.IsNullOrEmpty(note)) body += "\n" + note;
            var users = await DebtorUsersAsync([group.Key], ct);
            await NotifyAsync(new NotificationRequest(propertyId, users, NotificationCategories.Reminder, title, body, "/panel/odemeler",
                Push: req.Push, Email: req.Email, Mandatory: true, ActionText: "Öde",
                SmsKind: req.Sms ? SmsKinds.Overdue : null, UnitId: items[0].UnitId, Contacts: [group.Key]), ct);
            reached++;
        }
        return new DebtReminderResult(groups.Select(g => g.First().UnitId).Distinct().Count(), reached, unreachable, smsAllowed);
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

    // ---------------- Preferences (the inbox itself is in notification-service) ----------------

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

        // Each charge and kind is reminded once. 14.12.2026: what one person gets on the same day in the same stage (before,
        // on or after the due date) goes as one message, so three charges mean one SMS, not three.
        var due = new List<(Charge Charge, string Kind, string Stage)>();
        foreach (var charge in open)
        {
            var days = today.DayNumber - charge.DueDate.DayNumber;
            string? kind = null, stage = null;
            if (p.ReminderDaysBefore > 0 && days == -p.ReminderDaysBefore) { kind = $"Before{p.ReminderDaysBefore}"; stage = "before"; }
            else if (p.ReminderOnDueDate && days == 0) { kind = "Due"; stage = "due"; }
            else if (overdueDays.Contains(days)) { kind = $"Overdue{days}"; stage = "overdue"; }
            if (kind is null || sent.Contains((charge.Id, kind))) continue;
            // ReminderDispatchLog.LedgerEntryId holds the charge id here (one row per charge and kind; unique index).
            db.ReminderDispatchLogs.Add(new ReminderDispatchLog { Id = Guid.NewGuid(), PropertyId = propertyId, LedgerEntryId = charge.Id, ReminderKind = kind, DispatchedAtUtc = Now });
            due.Add((charge, kind, stage!));
        }

        var count = 0;
        foreach (var group in due.GroupBy(d => (d.Charge.UnitOccupancyId!.Value, d.Stage)))
        {
            var items = group.OrderBy(d => d.Charge.DueDate).ToList();
            var first = items[0].Charge;
            var stage = group.Key.Stage;
            var title = stage switch
            {
                "before" => $"Son ödeme {first.DueDate:dd.MM.yyyy}",
                "due" => "Bugün son ödeme günü",
                _ => $"Ödemeniz {today.DayNumber - first.DueDate.DayNumber} gün gecikti"
            };
            var remaining = items.Sum(d => d.Charge.AmountMinorUnits - d.Charge.PaidMinorUnits);
            var body = items.Count == 1
                ? $"{first.Description}: kalan {Money(remaining)}."
                : $"{items.Count} borç ({string.Join(", ", items.Select(d => d.Charge.Description).Distinct())}): toplam kalan {Money(remaining)}.";
            var users = await DebtorUsersAsync([group.Key.Item1], ct);
            var contacts = new List<Guid> { group.Key.Item1 };
            if (stage == "overdue" && p.NotifyOwnerOfTenantDebt && first.DebtorRole == OccupancyRole.Tenant)
            {
                var owners = await db.UnitOccupancies.AsNoTracking().Where(o => o.UnitId == first.UnitId && o.IsActive && o.Role == OccupancyRole.Owner)
                    .Select(o => new { o.Id, o.IdentityUserId }).ToListAsync(ct);
                users.AddRange(owners.Where(o => o.IdentityUserId != null).Select(o => o.IdentityUserId!.Value));
                contacts.AddRange(owners.Where(o => o.IdentityUserId == null).Select(o => o.Id));
            }
            await NotifyAsync(new NotificationRequest(propertyId, users, NotificationCategories.Reminder, title, body, "/panel/odemeler",
                Push: true, Email: stage != "before", Mandatory: true, ActionText: "Öde",
                SmsKind: stage == "overdue" ? SmsKinds.Overdue : SmsKinds.BeforeDue, UnitId: first.UnitId, Contacts: contacts), ct);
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
        var reachable = (await ResolveContactsAsync(propertyId, target, ids ?? [], allowed, ct)).Count;
        return new RecipientPreviewDto(users.Count, allowed, allowed ? await SmsReachAsync(users, NotificationCategories.Announcement, ct) : 0,
            Math.Max(0, property.SmsMonthlyLimit - await SmsUsedThisMonthAsync(propertyId, ct)), reachable);
    }

    /// <summary>
    /// 15.12.2026: residents of the target with no app account (an imported site has many); they get the message by
    /// e-mail and, where the site allows it, by SMS, at the contact on their record. "No contact" people are left out.
    /// </summary>
    private async Task<List<Guid>> ResolveContactsAsync(Guid propertyId, BroadcastTarget target, IReadOnlyList<Guid> ids, bool smsAllowed, CancellationToken ct)
    {
        if (target == BroadcastTarget.Staff) return [];
        var q = db.UnitOccupancies.AsNoTracking().Where(o => o.PropertyId == propertyId && o.IsActive && o.IdentityUserId == null && !o.NoContact);
        var today = DateOnly.FromDateTime(LocalNow);
        var idArr = ids.Distinct().ToArray();
        q = target switch
        {
            BroadcastTarget.Blocks => q.Where(o => db.Units.Any(u => u.Id == o.UnitId && idArr.Contains(u.BlockId))),
            BroadcastTarget.Units => q.Where(o => idArr.Contains(o.UnitId)),
            BroadcastTarget.Owners => q.Where(o => o.Role == OccupancyRole.Owner),
            BroadcastTarget.Tenants => q.Where(o => o.Role == OccupancyRole.Tenant),
            BroadcastTarget.Debtors => q.Where(o => db.Charges.Any(c => c.UnitOccupancyId == o.Id && c.DueDate < today
                && (c.Status == ChargeStatus.Open || c.Status == ChargeStatus.PartiallyPaid))),
            _ => q
        };
        var people = await q.Select(o => new { o.Id, o.Email, o.PhoneNumber }).ToListAsync(ct);
        // Only people who can be reached: an e-mail address, or a phone when the site sends SMS.
        return people.Where(p => p.Email is { Length: > 3 } e && e.Contains('@') || smsAllowed && SmsPhone(p.PhoneNumber) is not null).Select(p => p.Id).ToList();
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
        var targetIds = JsonSerializer.Deserialize<List<Guid>>(b.TargetIdsJson) ?? [];
        var users = await ResolveTargetAsync(b.PropertyId, b.Target, targetIds, ct);
        var property = await db.Properties.AsNoTracking().FirstAsync(p => p.Id == b.PropertyId, ct);
        var contacts = await ResolveContactsAsync(b.PropertyId, b.Target, targetIds, b.Sms && SmsAllowed(property, SmsKinds.Broadcast), ct);
        b.SentAtUtc = Now;
        b.RecipientCount = users.Count + contacts.Count;
        if (b.AlsoAnnouncement)
            db.Announcements.Add(new Announcement { Id = Guid.NewGuid(), PropertyId = b.PropertyId, Title = b.Title, Content = b.Body, CreatedByUserId = b.CreatedByUserId, CreatedAtUtc = Now });
        await db.SaveChangesAsync(ct);
        await NotifyAsync(new NotificationRequest(b.PropertyId, users, NotificationCategories.Announcement, b.Title, b.Body, "/panel/duyurular",
            b.Push, b.Email, BroadcastId: b.Id, SmsKind: b.Sms ? SmsKinds.Broadcast : null, Contacts: contacts), ct);
    }

    public async Task<IReadOnlyList<BroadcastDto>> GetBroadcastsAsync(Guid propertyId, CancellationToken ct, int skip = 0, int take = 100)
    {
        var list = await db.Broadcasts.AsNoTracking().Where(b => b.PropertyId == propertyId).OrderByDescending(b => b.CreatedAtUtc)
            .Skip(skip).Take(take).ToListAsync(ct);
        var sent = list.Where(b => b.SentAtUtc != null).Select(b => b.Id).ToArray();
        var reads = sent.Length == 0 ? new Dictionary<Guid, BroadcastReads>() : await inboxReads.GetAsync(sent, ct);
        return list.Select(b => new BroadcastDto(b.Id, b.Target, b.Title, b.Push, b.Email, b.ScheduledAtUtc, b.SentAtUtc, b.RecipientCount,
            b.SentAtUtc is null ? 0 : reads is null ? null : reads.GetValueOrDefault(b.Id)?.Read ?? 0, b.Sms)).ToList();
    }

    // ---------------- Helpers ----------------

    private static HashSet<string> Off(string? json) => string.IsNullOrWhiteSpace(json) ? [] : (JsonSerializer.Deserialize<HashSet<string>>(json) ?? []);

    private static string Cut(string value, int max) => value.Length <= max ? value : value[..max];

    public static string Money(long minor) => (minor / 100m).ToString("#,##0.00", System.Globalization.CultureInfo.GetCultureInfo("tr-TR")) + " TL";
}
