using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Notification.Application.Configuration;
using Notification.Application.Interfaces;
using Notification.Application.Messaging;
using Notification.Application.Services;
using Notification.Infrastructure.Persistence;

namespace Notification.Infrastructure.Services;

/// <summary>
/// Veli planı Aşama 6 (18.12.2026): applies each maxkampüs user's choices per category and sends the e-mail and phone copies.
/// Unknown types stay in the app only. Ids derive from the event, so a redelivered event sends nothing twice; when Identity
/// cannot be asked for an address the exception lets the event be retried.
/// </summary>
public sealed class CourseNotificationChannelPolicy(
    NotificationDbContext db,
    IRecipientDirectory directory,
    IEmailDeliveryQueue mail,
    IOptions<PublicAppUrlOptions> urls,
    TimeProvider? clock = null,
    IPushQueue? push = null) : ICourseNotificationChannelPolicy
{
    public const string EmailConsumerType = "CourseNotificationEmail";
    private const string DefaultBaseUrl = "https://maxkampus.com";

    public async Task<IReadOnlyDictionary<Guid, NotificationChannels>> PlanAsync(IReadOnlyCollection<Guid> userIds, string type, CancellationToken ct)
    {
        var category = CourseNotificationCategories.ForType(type);
        if (category is null) return userIds.ToDictionary(x => x, _ => new NotificationChannels(true, false));
        var ids = userIds.ToArray();
        var chosen = await db.NotificationPreferences.AsNoTracking().Where(x => x.Category == category.Key && Enumerable.Contains(ids, x.UserId))
            .ToDictionaryAsync(x => x.UserId, ct);
        // An e-mail Course Management writes itself is not copied here.
        return ids.ToDictionary(x => x, x => chosen.TryGetValue(x, out var row)
            ? new NotificationChannels(row.InApp, row.Email && !category.OwnEmail, Push: row.Push)
            : new NotificationChannels(true, category.EmailByDefault && !category.OwnEmail, Push: true));
    }

    public async Task<bool> EmailWantedAsync(Guid userId, string category, CancellationToken ct)
    {
        if (CourseNotificationCategories.ForKey(category) is not { } known) return true;
        var row = await db.NotificationPreferences.AsNoTracking().SingleOrDefaultAsync(x => x.UserId == userId && x.Category == known.Key, ct);
        return row?.Email ?? known.EmailByDefault;
    }

    public async Task EmailAsync(Guid eventMessageId, IReadOnlyCollection<Guid> userIds, string title, string message, string type, CancellationToken ct)
    {
        var category = CourseNotificationCategories.ForType(type);
        if (category is null || category.OwnEmail || userIds.Count == 0) return;
        var contacts = await directory.GetAsync(userIds, ct);
        var guardian = CourseNotificationCategories.IsGuardianType(type);
        var baseUrl = PublicAppUrlOptions.IsValidBaseUrl(urls.Value.CourseManagementBaseUrl) ? urls.Value.CourseManagementBaseUrl.TrimEnd('/') : DefaultBaseUrl;
        var link = guardian ? $"{baseUrl}/veli?sekme=bildirimler" : $"{baseUrl}/panel";
        var settings = guardian ? "Veli panelindeki Bildirimler sekmesinden" : "maxkampüs panelinde Bildirim ayarları bölümünden";
        foreach (var userId in userIds)
        {
            if (!contacts.TryGetValue(userId, out var contact) || string.IsNullOrWhiteSpace(contact.Email)) continue;
            var greeting = string.IsNullOrWhiteSpace(contact.FirstName) ? "Merhaba," : $"Merhaba {EmailContent.Html(contact.FirstName)},";
            var body = $"""
                <div style="font-family:Arial,Helvetica,sans-serif;max-width:600px;margin:0 auto;padding:24px;color:#1C2430;line-height:1.6">
                  <p style="margin:0 0 4px;font-size:14px;color:#4A5563">maxkampüs</p>
                  <h1 style="margin:0 0 16px;font-size:20px">{EmailContent.Html(title)}</h1>
                  <p style="margin:0 0 12px">{greeting}</p>
                  <p style="margin:0 0 12px">{EmailContent.Html(message)}</p>
                  <p style="margin:20px 0 0"><a href="{EmailContent.Html(link)}" style="display:inline-block;padding:12px 18px;background:#3A2E14;color:#FFFFFF;border-radius:8px;text-decoration:none">maxkampüs'ü aç</a></p>
                  <hr style="border:0;border-top:1px solid #D6DAE0;margin:24px 0 12px">
                  <p style="margin:0;font-size:12px;color:#4A5563">Bu e-postayı "{EmailContent.Html(category.Label)}" bildirimlerinin e-postayla da gelmesini seçtiğiniz için aldınız. {settings} kapatabilirsiniz.</p>
                </div>
                """;
            await mail.QueueAsync(MessageIds.Derive($"course-notification-email:{eventMessageId:N}:{userId:N}"), EmailConsumerType,
                contact.Email.Trim(), $"maxkampüs: {EmailContent.SubjectText(title)}", body, userId, ct);
        }
    }

    public async Task PushAsync(Guid eventMessageId, IReadOnlyCollection<Guid> userIds, string type, string? relatedEntityId, CancellationToken ct)
    {
        if (push is null || userIds.Count == 0 || CoursePushTexts.ForType(type) is not { } text) return;
        var ids = userIds.ToArray();
        // Only users with the maxkampüs app on a phone get an outbox row.
        var users = await db.PushDevices.AsNoTracking().Where(x => x.App == CoursePushTexts.App && x.IsActive && Enumerable.Contains(ids, x.UserId))
            .Select(x => x.UserId).Distinct().ToArrayAsync(ct);
        if (users.Length == 0) return;
        var data = new Dictionary<string, string> { ["type"] = type };
        if (!string.IsNullOrWhiteSpace(relatedEntityId)) data["id"] = relatedEntityId;
        await push.QueueAsync(MessageIds.Derive($"course-notification-push:{eventMessageId:N}:{type}"), CoursePushTexts.App, users,
            CoursePushTexts.Title, text, data, CoachingPushTexts.NotBefore((clock ?? TimeProvider.System).GetUtcNow()), ct);
    }
}

public sealed record CourseNotificationPreferenceView(string Category, string Label, IReadOnlyList<string> Audience, bool InApp, bool Email,
    bool PushAvailable, bool Push);

/// <summary>A maxkampüs user's own choices per category (veli planı Aşama 6).</summary>
public sealed class CourseNotificationPreferenceService(NotificationDbContext db, TimeProvider? clock = null)
{
    public async Task<IReadOnlyList<CourseNotificationPreferenceView>> GetAsync(Guid userId, CancellationToken ct)
    {
        if (userId == Guid.Empty) throw new ArgumentException("Kullanıcı gerekli.");
        var keys = CourseNotificationCategories.All.Select(x => x.Key).ToArray();
        var rows = await db.NotificationPreferences.AsNoTracking().Where(x => x.UserId == userId && Enumerable.Contains(keys, x.Category))
            .ToDictionaryAsync(x => x.Category, ct);
        // The phone choice is offered once the user has the maxkampüs app.
        var phone = await db.PushDevices.AsNoTracking().AnyAsync(x => x.UserId == userId && x.App == CoursePushTexts.App && x.IsActive, ct);
        return CourseNotificationCategories.All.Select(category =>
        {
            var audience = category.Audience.Split(',');
            return rows.TryGetValue(category.Key, out var row)
                ? new CourseNotificationPreferenceView(category.Key, category.Label, audience, row.InApp, row.Email, phone, row.Push)
                : new CourseNotificationPreferenceView(category.Key, category.Label, audience, true, category.EmailByDefault, phone, true);
        }).ToArray();
    }

    public async Task<IReadOnlyList<CourseNotificationPreferenceView>> SaveAsync(Guid userId, IReadOnlyList<NotificationPreferenceUpdate> updates,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(updates);
        if (userId == Guid.Empty || updates.Count == 0 || updates.Count > CourseNotificationCategories.All.Count
            || updates.Any(x => CourseNotificationCategories.ForKey(x.Category) is null || x.Sms || x.WhatsApp)
            || updates.Select(x => x.Category).Distinct().Count() != updates.Count)
            throw new ArgumentException("Bildirim tercihleri geçersiz.");
        var now = (clock ?? TimeProvider.System).GetUtcNow().UtcDateTime;
        var keys = updates.Select(x => x.Category).ToArray();
        var rows = await db.NotificationPreferences.Where(x => x.UserId == userId && Enumerable.Contains(keys, x.Category)).ToDictionaryAsync(x => x.Category, ct);
        foreach (var update in updates)
        {
            if (rows.TryGetValue(update.Category, out var row)) row.Update(update.InApp, update.Email, now, false, false, update.Push);
            else db.NotificationPreferences.Add(Notification.Domain.Entities.NotificationPreference.Create(userId, update.Category, update.InApp,
                update.Email, now, false, false, update.Push ?? true));
        }
        await db.SaveChangesAsync(ct);
        return await GetAsync(userId, ct);
    }
}
