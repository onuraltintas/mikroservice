using System.Net;
using System.Net.Http.Json;
using System.Net.Mail;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Site.Infrastructure;

namespace Site.API;

public sealed record ContactRequest(string? Name, string? Organization, string? Email, string? Phone, string? Message, bool Consent, string? CaptchaToken,
    string? Website = null);
public sealed record SubscribeRequest(string? Email, bool Consent, string? CaptchaToken, string? Source, int? PrivacyVersion = null,
    int? ConsentVersion = null, string? Website = null);
public sealed record NewsletterTerms(bool Available, int? PrivacyVersion, int? ConsentVersion, string ConsentSlug);
public sealed record ContactMessageView(Guid Id, string Name, string? Organization, string Email, string? Phone, string Message,
    DateTime CreatedAt, DateTime? AnsweredAt, string? Reply = null, DateTime? RepliedAt = null);
public sealed record ReplyRequest(string? Text);
public sealed record SubscriberView(Guid Id, string Email, string Status, string? Source, DateTime CreatedAt, DateTime? ConfirmedAt, DateTime? UnsubscribedAt,
    int? PrivacyVersion = null, int? ConsentVersion = null);
public sealed record SitePage<T>(int Total, IReadOnlyList<T> Items);
public sealed record CampaignRequest(string? Subject, string? Body);
public sealed record CampaignView(Guid Id, string Site, string Subject, string Body, string Status, DateTime CreatedAt, DateTime UpdatedAt,
    DateTime? SentAt, int RecipientCount, int QueuedCount, CampaignDelivery? Delivery = null);
public sealed record CampaignDelivery(int Sent, int Failed, int Pending);
public sealed record EmailOptions(string? SenderName, string? ReplyTo, string? UnsubscribeUrl);

/// <summary>
/// What each of the four sites is called in e-mails, where its pages are and which consent text its newsletter uses
/// (28.11.2026). The confirmation and leaving pages keep the addresses the sites already sent in e-mails.
/// </summary>
public static class SiteBrands
{
    public static string Name(string site) => site switch
    {
        SiteRules.Maxkampus => "maxkampüs",
        SiteRules.Maxkoc => "maxkoç",
        SiteRules.MasterHizliOkuma => "Master Hızlı Okuma",
        _ => "eduivme"
    };

    public static string ConsentSlug(string site) => site switch
    {
        SiteRules.Maxkampus => "maxkampus-newsletter-consent",
        SiteRules.Maxkoc => "coaching-newsletter-consent",
        SiteRules.MasterHizliOkuma => "speed-reading-newsletter-consent",
        _ => "eduivme-newsletter-consent"
    };

    public static string PublicBase(string site, IConfiguration configuration) => (site switch
    {
        SiteRules.Maxkampus => configuration["Site:MaxkampusPublicUrl"] ?? "https://maxkampus.com",
        SiteRules.Maxkoc => configuration["Site:MaxkocPublicUrl"] ?? "https://maxkoc.com",
        SiteRules.MasterHizliOkuma => configuration["Site:MasterHizliOkumaPublicUrl"] ?? "https://masterhizliokuma.com",
        _ => configuration["Site:EduivmePublicUrl"] ?? "https://eduivme.com"
    }).TrimEnd('/');

    // 29.11.2026: maxkoç's pages are at the root of maxkoc.com, so its links are /bulten/onay and /bulten/ayril like
    // eduivme's and maxkampüs'; links in e-mails sent before that answer with a permanent redirect (admin-panel server).
    public static string ConfirmPath(string site) => site switch
    {
        SiteRules.MasterHizliOkuma => "/newsletter/confirm",
        _ => "/bulten/onay"
    };

    public static string LeavePath(string site) => site switch
    {
        SiteRules.MasterHizliOkuma => "/newsletter/unsubscribe",
        _ => "/bulten/ayril"
    };

    public static string Link(string site, IConfiguration configuration, string path, string token) =>
        $"{PublicBase(site, configuration)}{path}?token={Uri.EscapeDataString(token)}";
}

/// <summary>
/// The other services the forms need: Identity checks the robot test (it alone holds the reCAPTCHA secret) and serves the
/// published legal texts; the notification service sends the e-mails. Internal calls carry the service key.
/// </summary>
public class SiteIntegrations(HttpClient http, IConfiguration configuration, IHostEnvironment environment, ILogger<SiteIntegrations> logger)
{
    public const string ContactAction = "site_contact";
    public const string NewsletterAction = "newsletter_subscribe";

    public const string NewsletterConfirmationType = "SiteNewsletterConfirmation";
    public const string ContactNoticeType = "SiteContactNotice";
    public const string ContactReceiptType = "SiteContactReceipt";
    public const string ContactReplyType = "SiteContactReply";
    public const string CampaignType = "SiteNewsletterCampaign";
    public const string CampaignTestType = "SiteNewsletterCampaignTest";

    private string? Key => configuration["INTERNAL_SERVICE_API_KEY"] ?? configuration["Internal:ServiceApiKey"];

    public virtual async Task<bool> CaptchaAcceptedAsync(string? token, string action, CancellationToken cancellationToken)
    {
        var identity = configuration["Services:IdentityService"];
        if (string.IsNullOrWhiteSpace(identity) || string.IsNullOrWhiteSpace(Key))
        {
            // Without Identity a form cannot be protected: only a development host lets it through.
            if (environment.IsDevelopment() || environment.IsEnvironment("Testing")) return true;
            logger.LogError("The robot check is not configured; the form is refused.");
            return false;
        }
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, $"{identity.TrimEnd('/')}/api/internal/captcha/verify")
            {
                Content = JsonContent.Create(new { token, action })
            };
            request.Headers.TryAddWithoutValidation("X-Internal-Service-Key", Key);
            using var response = await http.SendAsync(request, cancellationToken);
            if (!response.IsSuccessStatusCode) return false;
            var answer = await response.Content.ReadFromJsonAsync<CaptchaAnswer>(cancellationToken);
            return answer?.Accepted == true;
        }
        catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException && !cancellationToken.IsCancellationRequested)
        {
            logger.LogWarning(exception, "The robot check could not be reached; the form is refused.");
            return false;
        }
    }

    /// <summary>The published version of a shared legal page, or null when it is not published (or cannot be read).</summary>
    public virtual async Task<int?> PublishedLegalVersionAsync(string slug, CancellationToken cancellationToken)
    {
        var identity = configuration["Services:IdentityService"];
        if (string.IsNullOrWhiteSpace(identity))
        {
            logger.LogWarning("Identity is not configured; the newsletter stays closed.");
            return null;
        }
        try
        {
            using var response = await http.GetAsync($"{identity.TrimEnd('/')}/api/platform/legal-pages/{Uri.EscapeDataString(slug)}", cancellationToken);
            if (!response.IsSuccessStatusCode) return null;
            var envelope = await response.Content.ReadFromJsonAsync<LegalPageEnvelope>(cancellationToken);
            return envelope is { Success: true, Data: { IsPublished: true, Version: > 0 } page } && !string.IsNullOrWhiteSpace(page.Content)
                ? page.Version
                : null;
        }
        catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException
            && !cancellationToken.IsCancellationRequested)
        {
            logger.LogWarning(exception, "A legal page could not be read; the newsletter stays closed.");
            return null;
        }
    }

    public virtual async Task<bool> QueueEmailAsync(Guid messageId, string recipient, string subject, string html, CancellationToken cancellationToken,
        string consumerType = NewsletterConfirmationType, EmailOptions? options = null)
    {
        var notification = configuration["Services:NotificationService"];
        if (string.IsNullOrWhiteSpace(notification) || string.IsNullOrWhiteSpace(Key))
        {
            logger.LogWarning("The notification service is not configured; the e-mail is not sent.");
            return false;
        }
        using var request = new HttpRequestMessage(HttpMethod.Post, $"{notification.TrimEnd('/')}/api/internal/notifications/email")
        {
            Content = JsonContent.Create(new
            {
                messageId, consumerType, recipient, subject, body = html,
                senderName = options?.SenderName, replyTo = options?.ReplyTo, unsubscribeUrl = options?.UnsubscribeUrl
            })
        };
        request.Headers.TryAddWithoutValidation("X-Internal-Service-Key", Key);
        using var response = await http.SendAsync(request, cancellationToken);
        return response.IsSuccessStatusCode;
    }

    /// <summary>How queued e-mails ended (Sent, Failed or Pending), from the notification service; empty when it cannot tell.</summary>
    public virtual async Task<IReadOnlyDictionary<Guid, string>> DeliveryStatusAsync(string consumerType, IReadOnlyList<Guid> messageIds,
        CancellationToken cancellationToken)
    {
        var notification = configuration["Services:NotificationService"];
        var result = new Dictionary<Guid, string>();
        if (string.IsNullOrWhiteSpace(notification) || string.IsNullOrWhiteSpace(Key) || messageIds.Count == 0) return result;
        try
        {
            foreach (var chunk in messageIds.Chunk(500))
            {
                using var request = new HttpRequestMessage(HttpMethod.Post, $"{notification.TrimEnd('/')}/api/internal/notifications/email/status")
                {
                    Content = JsonContent.Create(new { consumerType, messageIds = chunk })
                };
                request.Headers.TryAddWithoutValidation("X-Internal-Service-Key", Key);
                using var response = await http.SendAsync(request, cancellationToken);
                if (!response.IsSuccessStatusCode) return result;
                foreach (var item in await response.Content.ReadFromJsonAsync<List<DeliveryItem>>(cancellationToken) ?? [])
                    result[item.MessageId] = item.Status;
            }
        }
        catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException
            && !cancellationToken.IsCancellationRequested)
        {
            logger.LogWarning(exception, "The delivery status could not be read.");
        }
        return result;
    }

    private sealed record CaptchaAnswer(bool Accepted);
    private sealed record LegalPageEnvelope(bool Success, LegalPage? Data);
    private sealed record LegalPage(bool IsPublished, int Version, string? Content);
    private sealed record DeliveryItem(Guid MessageId, string Status);
}

/// <summary>
/// The four sites' contact form, the answer from the admin panel, the newsletter and the newsletters sent from the panel
/// (maxkampus.com 19.11.2026; all four sites 28.11.2026).
/// </summary>
public sealed class SiteForms(SiteDbContext db, SiteIntegrations integrations, TimeProvider clock, IConfiguration configuration,
    ILogger<SiteForms> logger)
{
    public const int NameLength = 120;
    public const int PhoneLength = 40;
    public static readonly TimeSpan ConfirmationLifetime = TimeSpan.FromHours(48);
    public static readonly TimeSpan ConfirmationResendDelay = TimeSpan.FromMinutes(1);

    // ---- Contact ----

    public async Task SendContactAsync(string site, ContactRequest request, CancellationToken cancellationToken)
    {
        // A filled hidden field is a robot: it is answered like everyone else and nothing is kept.
        if (!string.IsNullOrWhiteSpace(request.Website)) return;
        var errors = new Dictionary<string, string[]>();
        var name = request.Name?.Trim() ?? string.Empty;
        var email = NormalizeEmail(request.Email);
        var phone = string.IsNullOrWhiteSpace(request.Phone) ? null : request.Phone.Trim();
        var organization = string.IsNullOrWhiteSpace(request.Organization) ? null : request.Organization.Trim();
        var message = request.Message?.Trim() ?? string.Empty;
        if (name.Length is 0 or > NameLength) errors["name"] = ["Adınızı yazın."];
        if (email is null) errors["email"] = ["Geçerli bir e-posta adresi yazın."];
        if (phone is { Length: > PhoneLength }) errors["phone"] = ["Telefon en çok 40 karakter olabilir."];
        if (organization is { Length: > 200 }) errors["organization"] = ["Kurum adı en çok 200 karakter olabilir."];
        if (message.Length < 10) errors["message"] = ["Mesajınızı yazın (en az 10 karakter)."];
        else if (message.Length > SiteRules.MessageLength) errors["message"] = [$"Mesaj en çok {SiteRules.MessageLength} karakter olabilir."];
        if (!request.Consent) errors["consent"] = ["Aydınlatma metnini okuduğunuzu onaylayın."];
        if (errors.Count > 0) throw new SiteRequestException(400, "Mesaj gönderilemedi; işaretli alanları düzeltin.", errors);
        if (!await integrations.CaptchaAcceptedAsync(request.CaptchaToken, SiteIntegrations.ContactAction, cancellationToken))
            throw new SiteRequestException(400, "Robot doğrulaması geçilemedi. Sayfayı yenileyip yeniden deneyin.");

        var now = clock.GetUtcNow().UtcDateTime;
        // One address may write a few times a day, not more.
        var since = now.AddDays(-1);
        if (await db.ContactMessages.CountAsync(item => item.Site == site && item.Email == email && item.CreatedAt >= since, cancellationToken) >= 3)
            throw new SiteRequestException(429, "Bugün bu adresten yeterince mesaj aldık; size döneceğiz.");
        var saved = new SiteContactMessage
        {
            Id = Guid.NewGuid(), Site = site, Name = name, Organization = organization, Email = email!, Phone = phone,
            Message = message, ConsentAt = now, CreatedAt = now
        };
        db.ContactMessages.Add(saved);
        await db.SaveChangesAsync(cancellationToken);
        await SendContactEmailsAsync(site, saved.Id, email!, cancellationToken);
    }

    /// <summary>
    /// Live test 20.11.2026: the site promises an answer within a working day, yet nobody heard of a new message. The team
    /// gets a short notice (no message text, no personal data; only a link to the admin panel) when an address is set, and
    /// the sender gets a receipt without a copy of the message. A failed e-mail never loses the message: it is saved first.
    /// </summary>
    private async Task SendContactEmailsAsync(string site, Guid messageId, string sender, CancellationToken cancellationToken)
    {
        var brand = SiteBrands.Name(site);
        var team = TeamAddress();
        if (team is not null)
            await TryQueueAsync(messageId, team, $"{brand}: yeni iletişim mesajı", SiteMail.Notice(brand, $"{AdminBase()}/dashboard/forms/{site}/messages"),
                SiteIntegrations.ContactNoticeType, cancellationToken, new EmailOptions(brand, null, null));
        await TryQueueAsync(ReceiptId(messageId), sender, $"{brand}: mesajınızı aldık", SiteMail.Receipt(brand), SiteIntegrations.ContactReceiptType,
            cancellationToken, new EmailOptions(brand, team, null));
    }

    private async Task<bool> TryQueueAsync(Guid id, string recipient, string subject, string html, string type, CancellationToken cancellationToken,
        EmailOptions? options = null)
    {
        try
        {
            if (await integrations.QueueEmailAsync(id, recipient, subject, html, cancellationToken, type, options)) return true;
            logger.LogWarning("An e-mail ({Type}) could not be queued.", type);
        }
        catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException && !cancellationToken.IsCancellationRequested)
        {
            logger.LogWarning(exception, "An e-mail ({Type}) could not be queued.", type);
        }
        return false;
    }

    /// <summary>A second, stable id for the receipt, so the notice and the receipt never share one.</summary>
    private static Guid ReceiptId(Guid messageId)
    {
        var bytes = messageId.ToByteArray();
        bytes[0] ^= 0x5A;
        return new Guid(bytes);
    }

    private string AdminBase() => (configuration["Site:AdminPanelUrl"] ?? "https://admin.eduivme.com").TrimEnd('/');

    /// <summary>Where the team reads notices; answers go out with it as the reply address, so a reader's answer reaches the team.</summary>
    private string? TeamAddress() => NormalizeEmail(configuration["Site:ContactNotifyEmail"]);

    // ---- Newsletter ----

    public async Task<NewsletterTerms> GetTermsAsync(string site, CancellationToken cancellationToken)
    {
        var slug = SiteBrands.ConsentSlug(site);
        var privacy = await integrations.PublishedLegalVersionAsync("privacy", cancellationToken);
        var consent = await integrations.PublishedLegalVersionAsync(slug, cancellationToken);
        return new NewsletterTerms(privacy is not null && consent is not null, privacy, consent, slug);
    }

    /// <summary>
    /// Starts a subscription; the address counts only after the confirmation link. Answers the same whether the address is
    /// new, waiting or already subscribed, so the form does not tell who is on the list.
    /// </summary>
    public async Task SubscribeAsync(string site, SubscribeRequest request, CancellationToken cancellationToken)
    {
        if (!string.IsNullOrWhiteSpace(request.Website)) return;
        var email = NormalizeEmail(request.Email)
            ?? throw new SiteRequestException(400, "Abone olunamadı.", new Dictionary<string, string[]> { ["email"] = ["Geçerli bir e-posta adresi yazın."] });
        if (!request.Consent)
            throw new SiteRequestException(400, "Abone olunamadı.", new Dictionary<string, string[]> { ["consent"] = ["E-posta almayı kabul ettiğinizi onaylayın."] });
        if (!await integrations.CaptchaAcceptedAsync(request.CaptchaToken, SiteIntegrations.NewsletterAction, cancellationToken))
            throw new SiteRequestException(400, "Robot doğrulaması geçilemedi. Sayfayı yenileyip yeniden deneyin.");
        var terms = await GetTermsAsync(site, cancellationToken);
        if (!terms.Available)
            throw new SiteRequestException(503, "Bülten aboneliği şu an kapalı. Daha sonra yeniden deneyin.");
        if (request.PrivacyVersion != terms.PrivacyVersion || request.ConsentVersion != terms.ConsentVersion)
            throw new SiteRequestException(409, "Onay metni güncellendi. Sayfayı yenileyip yeni metni okuduktan sonra yeniden deneyin.");

        var now = clock.GetUtcNow().UtcDateTime;
        var subscriber = await db.Subscribers.FirstOrDefaultAsync(item => item.Site == site && item.Email == email, cancellationToken);
        if (subscriber is { Status: SiteSubscriberStatus.Confirmed }) return;
        if (subscriber is { Status: SiteSubscriberStatus.Pending, ConfirmationSentAt: { } sent } && sent > now - ConfirmationResendDelay) return;
        if (subscriber is null)
        {
            subscriber = new SiteSubscriber { Id = Guid.NewGuid(), Site = site, Email = email, CreatedAt = now };
            db.Subscribers.Add(subscriber);
        }
        var confirmation = NewToken();
        var leave = NewToken();
        // Someone who left may come back, but again only through the link.
        subscriber.Status = SiteSubscriberStatus.Pending;
        subscriber.CreatedAt = now;
        subscriber.ConfirmedAt = null;
        subscriber.UnsubscribedAt = null;
        subscriber.ConfirmationTokenHash = HashToken(confirmation);
        subscriber.ConfirmationExpiresAt = now + ConfirmationLifetime;
        subscriber.ConfirmationSentAt = now;
        subscriber.PrivacyVersion = terms.PrivacyVersion;
        subscriber.ConsentVersion = terms.ConsentVersion;
        subscriber.ConsentedAt = now;
        subscriber.Source = Source(request.Source);
        db.SubscriberTokens.Add(new SiteSubscriberToken { Id = Guid.NewGuid(), SubscriberId = subscriber.Id, TokenHash = HashToken(leave), CreatedAt = now });
        await db.SaveChangesAsync(cancellationToken);
        var brand = SiteBrands.Name(site);
        // The link opens a page that confirms with a click: mail scanners that open links must not subscribe anyone.
        var confirmLink = SiteBrands.Link(site, configuration, SiteBrands.ConfirmPath(site), confirmation);
        var leaveLink = SiteBrands.Link(site, configuration, SiteBrands.LeavePath(site), leave);
        await TryQueueAsync(Guid.NewGuid(), email, $"{brand} bülteni: aboneliğinizi onaylayın", SiteMail.Confirmation(brand, confirmLink, leaveLink),
            SiteIntegrations.NewsletterConfirmationType, cancellationToken, new EmailOptions(brand, TeamAddress(), null));
    }

    public async Task<bool> ConfirmAsync(string site, string? token, CancellationToken cancellationToken)
    {
        if (!TryHash(token, out var hash)) return false;
        var subscriber = await db.Subscribers.FirstOrDefaultAsync(item => item.Site == site && item.ConfirmationTokenHash == hash, cancellationToken);
        if (subscriber is null || subscriber.Status == SiteSubscriberStatus.Unsubscribed) return false;
        if (subscriber.Status == SiteSubscriberStatus.Pending)
        {
            var now = clock.GetUtcNow().UtcDateTime;
            if (subscriber.ConfirmationExpiresAt is { } expires && expires < now) return false;
            subscriber.Status = SiteSubscriberStatus.Confirmed;
            subscriber.ConfirmedAt = now;
            await db.SaveChangesAsync(cancellationToken);
        }
        return true;
    }

    public async Task<bool> UnsubscribeAsync(string site, string? token, CancellationToken cancellationToken)
    {
        if (!TryHash(token, out var hash)) return false;
        var subscriber = await (from way in db.SubscriberTokens
                                join item in db.Subscribers on way.SubscriberId equals item.Id
                                where way.TokenHash == hash && item.Site == site
                                select item).FirstOrDefaultAsync(cancellationToken);
        if (subscriber is null) return false;
        if (subscriber.Status != SiteSubscriberStatus.Unsubscribed)
        {
            subscriber.Status = SiteSubscriberStatus.Unsubscribed;
            subscriber.UnsubscribedAt = clock.GetUtcNow().UtcDateTime;
            await db.SaveChangesAsync(cancellationToken);
        }
        return true;
    }

    // ---- Admin: messages ----

    public async Task<SitePage<ContactMessageView>> GetMessagesAsync(string site, string? status, string? search, int skip, int take,
        CancellationToken cancellationToken)
    {
        var query = db.ContactMessages.AsNoTracking().Where(item => item.Site == site);
        if (status == "open") query = query.Where(item => item.AnsweredAt == null);
        else if (status == "answered") query = query.Where(item => item.AnsweredAt != null);
        if (Search(search) is { } text)
            query = query.Where(item => item.Email.Contains(text) || item.Name.ToLower().Contains(text));
        var total = await query.CountAsync(cancellationToken);
        var items = await query.OrderByDescending(item => item.CreatedAt).Skip(Math.Max(0, skip)).Take(Math.Clamp(take, 1, 100))
            .Select(item => new ContactMessageView(item.Id, item.Name, item.Organization, item.Email, item.Phone, item.Message, item.CreatedAt,
                item.AnsweredAt, item.Reply, item.RepliedAt))
            .ToListAsync(cancellationToken);
        return new SitePage<ContactMessageView>(total, items);
    }

    public async Task<bool> MarkAnsweredAsync(string site, Guid id, Guid adminId, bool answered, CancellationToken cancellationToken)
    {
        var message = await db.ContactMessages.FirstOrDefaultAsync(item => item.Id == id && item.Site == site, cancellationToken);
        if (message is null) return false;
        message.AnsweredAt = answered ? clock.GetUtcNow().UtcDateTime : null;
        message.AnsweredByUserId = answered ? adminId : null;
        await db.SaveChangesAsync(cancellationToken);
        return true;
    }

    /// <summary>Sends the answer to the writer by e-mail (the team's address as reply address) and marks the message answered.</summary>
    public async Task<ContactMessageView?> ReplyAsync(string site, Guid id, Guid adminId, ReplyRequest request, CancellationToken cancellationToken)
    {
        var text = request.Text?.Trim() ?? string.Empty;
        if (text.Length < 2)
            throw new SiteRequestException(400, "Yanıt gönderilemedi.", new Dictionary<string, string[]> { ["text"] = ["Yanıtınızı yazın."] });
        if (text.Length > SiteRules.MessageLength)
            throw new SiteRequestException(400, "Yanıt gönderilemedi.", new Dictionary<string, string[]> { ["text"] = [$"Yanıt en çok {SiteRules.MessageLength} karakter olabilir."] });
        var message = await db.ContactMessages.FirstOrDefaultAsync(item => item.Id == id && item.Site == site, cancellationToken);
        if (message is null) return null;
        var brand = SiteBrands.Name(site);
        if (!await TryQueueAsync(Guid.NewGuid(), message.Email, $"{brand}: mesajınıza yanıt", SiteMail.Reply(brand, message.Name, text, message.Message),
                SiteIntegrations.ContactReplyType, cancellationToken, new EmailOptions(brand, TeamAddress(), null)))
            throw new SiteRequestException(502, "Yanıt e-postası şu an gönderilemedi. Biraz sonra yeniden deneyin; yanıtınız kaydedilmedi.");
        var now = clock.GetUtcNow().UtcDateTime;
        message.Reply = text;
        message.RepliedAt = now;
        message.RepliedByUserId = adminId;
        message.AnsweredAt = now;
        message.AnsweredByUserId = adminId;
        await db.SaveChangesAsync(cancellationToken);
        return new ContactMessageView(message.Id, message.Name, message.Organization, message.Email, message.Phone, message.Message, message.CreatedAt,
            message.AnsweredAt, message.Reply, message.RepliedAt);
    }

    public async Task<bool> DeleteMessageAsync(string site, Guid id, CancellationToken cancellationToken) =>
        await db.ContactMessages.Where(item => item.Id == id && item.Site == site).ExecuteDeleteAsync(cancellationToken) > 0;

    // ---- Admin: subscribers ----

    public async Task<SitePage<SubscriberView>> GetSubscribersAsync(string site, string? status, string? search, int skip, int take,
        CancellationToken cancellationToken)
    {
        var query = db.Subscribers.AsNoTracking().Where(item => item.Site == site);
        if (Enum.TryParse<SiteSubscriberStatus>(status, true, out var wanted)) query = query.Where(item => item.Status == wanted);
        if (Search(search) is { } text) query = query.Where(item => item.Email.Contains(text));
        var total = await query.CountAsync(cancellationToken);
        var items = await query.OrderByDescending(item => item.CreatedAt).Skip(Math.Max(0, skip)).Take(Math.Clamp(take, 1, 500))
            .Select(item => new SubscriberView(item.Id, item.Email, item.Status.ToString(), item.Source, item.CreatedAt, item.ConfirmedAt, item.UnsubscribedAt,
                item.PrivacyVersion, item.ConsentVersion))
            .ToListAsync(cancellationToken);
        return new SitePage<SubscriberView>(total, items);
    }

    public async Task<bool> DeleteSubscriberAsync(string site, Guid id, CancellationToken cancellationToken)
    {
        if (await db.Subscribers.Where(item => item.Id == id && item.Site == site).ExecuteDeleteAsync(cancellationToken) == 0) return false;
        await db.SubscriberTokens.Where(item => item.SubscriberId == id).ExecuteDeleteAsync(cancellationToken);
        await db.CampaignRecipients.Where(item => item.SubscriberId == id).ExecuteDeleteAsync(cancellationToken);
        return true;
    }

    /// <summary>Confirmed addresses with the consent versions they agreed to.</summary>
    public async Task<string> ExportConfirmedCsvAsync(string site, CancellationToken cancellationToken)
    {
        var rows = await db.Subscribers.AsNoTracking().Where(item => item.Site == site && item.Status == SiteSubscriberStatus.Confirmed)
            .OrderBy(item => item.Email).Select(item => new { item.Email, item.ConfirmedAt, item.PrivacyVersion, item.ConsentVersion })
            .ToListAsync(cancellationToken);
        return "email,confirmed_at,privacy_version,consent_version\n" + string.Concat(rows.Select(item =>
            $"{Csv(item.Email)},{item.ConfirmedAt:yyyy-MM-dd'T'HH:mm:ss'Z'},{item.PrivacyVersion},{item.ConsentVersion}\n"));
    }

    // ---- Admin: newsletters sent from the panel ----

    public async Task<IReadOnlyList<CampaignView>> GetCampaignsAsync(string site, CancellationToken cancellationToken)
    {
        var campaigns = await db.Campaigns.AsNoTracking().Where(item => item.Site == site).OrderByDescending(item => item.CreatedAt).Take(200)
            .ToListAsync(cancellationToken);
        var ids = campaigns.Select(item => item.Id).ToList();
        var queued = await db.CampaignRecipients.AsNoTracking().Where(item => ids.Contains(item.CampaignId) && item.QueuedAt != null)
            .GroupBy(item => item.CampaignId).Select(group => new { group.Key, Count = group.Count() }).ToDictionaryAsync(item => item.Key, item => item.Count, cancellationToken);
        return campaigns.Select(item => View(item, queued.GetValueOrDefault(item.Id))).ToList();
    }

    public async Task<CampaignView?> GetCampaignAsync(string site, Guid id, CancellationToken cancellationToken)
    {
        var campaign = await db.Campaigns.AsNoTracking().FirstOrDefaultAsync(item => item.Id == id && item.Site == site, cancellationToken);
        if (campaign is null) return null;
        var recipients = await db.CampaignRecipients.AsNoTracking().Where(item => item.CampaignId == id && item.QueuedAt != null)
            .Select(item => item.MessageId).ToListAsync(cancellationToken);
        CampaignDelivery? delivery = null;
        if (recipients.Count > 0)
        {
            var status = await integrations.DeliveryStatusAsync(SiteIntegrations.CampaignType, recipients, cancellationToken);
            if (status.Count > 0)
            {
                var sent = status.Values.Count(value => value == "Sent");
                var failed = status.Values.Count(value => value == "Failed");
                delivery = new CampaignDelivery(sent, failed, recipients.Count - sent - failed);
            }
        }
        return View(campaign, recipients.Count, delivery);
    }

    public async Task<CampaignView> CreateCampaignAsync(string site, Guid adminId, CampaignRequest request, CancellationToken cancellationToken)
    {
        var (subject, body) = CampaignText(request);
        var now = clock.GetUtcNow().UtcDateTime;
        var campaign = new SiteCampaign
        {
            Id = Guid.NewGuid(), Site = site, Subject = subject, Body = body, Status = SiteCampaignStatus.Draft,
            CreatedAt = now, CreatedByUserId = adminId, UpdatedAt = now
        };
        db.Campaigns.Add(campaign);
        await db.SaveChangesAsync(cancellationToken);
        return View(campaign, 0);
    }

    public async Task<CampaignView?> UpdateCampaignAsync(string site, Guid id, CampaignRequest request, CancellationToken cancellationToken)
    {
        var campaign = await db.Campaigns.FirstOrDefaultAsync(item => item.Id == id && item.Site == site, cancellationToken);
        if (campaign is null) return null;
        if (campaign.Status != SiteCampaignStatus.Draft) throw new SiteRequestException(409, "Gönderilen bir bülten değiştirilemez.");
        (campaign.Subject, campaign.Body) = CampaignText(request);
        campaign.UpdatedAt = clock.GetUtcNow().UtcDateTime;
        await db.SaveChangesAsync(cancellationToken);
        return View(campaign, 0);
    }

    public async Task<bool> DeleteCampaignAsync(string site, Guid id, CancellationToken cancellationToken)
    {
        var campaign = await db.Campaigns.FirstOrDefaultAsync(item => item.Id == id && item.Site == site, cancellationToken);
        if (campaign is null) return false;
        if (campaign.Status != SiteCampaignStatus.Draft) throw new SiteRequestException(409, "Gönderilen bir bülten silinemez.");
        db.Campaigns.Remove(campaign);
        await db.SaveChangesAsync(cancellationToken);
        return true;
    }

    /// <summary>A copy to the signed-in admin's own address, so the newsletter can be read before anyone else gets it.</summary>
    public async Task<bool> SendTestAsync(string site, Guid id, string? adminEmail, CancellationToken cancellationToken)
    {
        var campaign = await db.Campaigns.AsNoTracking().FirstOrDefaultAsync(item => item.Id == id && item.Site == site, cancellationToken);
        if (campaign is null) return false;
        var to = NormalizeEmail(adminEmail) ?? throw new SiteRequestException(400, "Hesabınızın e-posta adresi okunamadı; deneme gönderilemedi.");
        var brand = SiteBrands.Name(site);
        var leave = $"{SiteBrands.PublicBase(site, configuration)}{SiteBrands.LeavePath(site)}";
        if (!await TryQueueAsync(Guid.NewGuid(), to, $"[Deneme] {campaign.Subject}", SiteMail.Campaign(brand, campaign.Body, leave), SiteIntegrations.CampaignTestType,
                cancellationToken, new EmailOptions(brand, TeamAddress(), null)))
            throw new SiteRequestException(502, "Deneme e-postası şu an gönderilemedi. Biraz sonra yeniden deneyin.");
        return true;
    }

    /// <summary>Freezes the list (the site's confirmed subscribers at this moment); <see cref="SiteCampaignSender"/> sends the e-mails.</summary>
    public async Task<CampaignView?> StartSendingAsync(string site, Guid id, Guid adminId, CancellationToken cancellationToken)
    {
        var campaign = await db.Campaigns.FirstOrDefaultAsync(item => item.Id == id && item.Site == site, cancellationToken);
        if (campaign is null) return null;
        if (campaign.Status != SiteCampaignStatus.Draft) throw new SiteRequestException(409, "Bu bülten zaten gönderildi.");
        var subscribers = await db.Subscribers.AsNoTracking().Where(item => item.Site == site && item.Status == SiteSubscriberStatus.Confirmed)
            .Select(item => new { item.Id, item.Email }).ToListAsync(cancellationToken);
        if (subscribers.Count == 0) throw new SiteRequestException(400, "Bu sitenin onaylı abonesi yok; bülten gönderilmedi.");
        var now = clock.GetUtcNow().UtcDateTime;
        db.CampaignRecipients.AddRange(subscribers.Select(item => new SiteCampaignRecipient
        {
            Id = Guid.NewGuid(), CampaignId = campaign.Id, SubscriberId = item.Id, Email = item.Email, MessageId = Guid.NewGuid(), CreatedAt = now
        }));
        campaign.Status = SiteCampaignStatus.Sending;
        campaign.SentByUserId = adminId;
        campaign.RecipientCount = subscribers.Count;
        campaign.UpdatedAt = now;
        await db.SaveChangesAsync(cancellationToken);
        return View(campaign, 0);
    }

    private static (string Subject, string Body) CampaignText(CampaignRequest request)
    {
        var subject = request.Subject?.Trim() ?? string.Empty;
        var body = request.Body?.Trim() ?? string.Empty;
        var errors = new Dictionary<string, string[]>();
        if (subject.Length == 0) errors["subject"] = ["Konuyu yazın."];
        else if (subject.Length > SiteRules.CampaignSubjectLength || subject.IndexOfAny(['\r', '\n']) >= 0)
            errors["subject"] = [$"Konu tek satır ve en çok {SiteRules.CampaignSubjectLength} karakter olabilir."];
        if (body.Length < 20) errors["body"] = ["Bülten metnini yazın (en az 20 karakter)."];
        else if (body.Length > SiteRules.CampaignBodyLength) errors["body"] = [$"Metin en çok {SiteRules.CampaignBodyLength} karakter olabilir."];
        if (errors.Count > 0) throw new SiteRequestException(400, "Bülten kaydedilemedi; işaretli alanları düzeltin.", errors);
        return (subject, body);
    }

    private static CampaignView View(SiteCampaign item, int queued, CampaignDelivery? delivery = null) =>
        new(item.Id, item.Site, item.Subject, item.Body, item.Status.ToString(), item.CreatedAt, item.UpdatedAt, item.SentAt, item.RecipientCount, queued, delivery);

    // ---- Helpers ----

    private static string? Search(string? search)
    {
        var text = search?.Trim().ToLowerInvariant();
        return string.IsNullOrEmpty(text) ? null : text[..Math.Min(100, text.Length)];
    }

    private static string? Source(string? source)
    {
        var value = source?.Trim();
        return string.IsNullOrEmpty(value) ? null : value[..Math.Min(40, value.Length)];
    }

    private static string Csv(string value)
    {
        // A spreadsheet must not run an address as a formula.
        var safe = value.Length > 0 && "=+-@".Contains(value[0]) ? "'" + value : value;
        return safe.Contains(',') || safe.Contains('"') ? $"\"{safe.Replace("\"", "\"\"")}\"" : safe;
    }

    public static string? NormalizeEmail(string? email)
    {
        if (string.IsNullOrWhiteSpace(email)) return null;
        var value = email.Trim().ToLowerInvariant();
        return value.Length <= 320 && MailAddress.TryCreate(value, out var parsed) && parsed.Address == value && value.Contains('.') ? value : null;
    }

    /// <summary>URL-safe random link token; only its digest is stored.</summary>
    public static string NewToken() => Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    /// <summary>
    /// SHA-256 of the token's UTF-8 bytes, lower-case hex: the digest Koçluk and Hızlı Okuma already stored, so their
    /// subscribers' old links keep working after the move (28.11.2026).
    /// </summary>
    public static string HashToken(string token) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(token)));

    private static readonly Regex TokenShape = new("^[A-Za-z0-9_-]{20,128}$", RegexOptions.CultureInvariant);

    private static bool TryHash(string? token, out string hash)
    {
        hash = string.Empty;
        if (string.IsNullOrWhiteSpace(token) || !TokenShape.IsMatch(token)) return false;
        hash = HashToken(token);
        return true;
    }
}

/// <summary>
/// Sends the e-mails of the newsletters being sent, a batch at a time. Each reader gets an own way out (a new link,
/// stored as a digest) in the e-mail and in the List-Unsubscribe header. Someone who left meanwhile is skipped.
/// </summary>
public sealed class SiteCampaignSender(IServiceScopeFactory scopeFactory, TimeProvider clock, ILogger<SiteCampaignSender> logger) : BackgroundService
{
    public const int BatchSize = 50;
    public const int MaxAttempts = 5;
    /// <summary>Attempts value of a reader who left before the e-mail went out.</summary>
    public const int Skipped = 100;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            var more = false;
            try
            {
                await using var scope = scopeFactory.CreateAsyncScope();
                more = await RunAsync(scope.ServiceProvider.GetRequiredService<SiteDbContext>(), scope.ServiceProvider.GetRequiredService<SiteIntegrations>(),
                    scope.ServiceProvider.GetRequiredService<IConfiguration>(), clock.GetUtcNow().UtcDateTime, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { return; }
            catch (Exception exception) { logger.LogError(exception, "Sending a newsletter batch failed."); }
            try { await Task.Delay(more ? TimeSpan.FromSeconds(2) : TimeSpan.FromSeconds(20), clock, stoppingToken); }
            catch (OperationCanceledException) { return; }
        }
    }

    /// <summary>One batch. True when more e-mails wait.</summary>
    public static async Task<bool> RunAsync(SiteDbContext db, SiteIntegrations integrations, IConfiguration configuration, DateTime now,
        CancellationToken cancellationToken)
    {
        var sending = await db.Campaigns.Where(item => item.Status == SiteCampaignStatus.Sending).OrderBy(item => item.UpdatedAt).FirstOrDefaultAsync(cancellationToken);
        if (sending is null) return false;
        var batch = await db.CampaignRecipients.Where(item => item.CampaignId == sending.Id && item.QueuedAt == null && item.Attempts < MaxAttempts)
            .OrderBy(item => item.CreatedAt).Take(BatchSize).ToListAsync(cancellationToken);
        if (batch.Count == 0)
        {
            sending.Status = SiteCampaignStatus.Sent;
            sending.SentAt = now;
            await db.SaveChangesAsync(cancellationToken);
            return await db.Campaigns.AnyAsync(item => item.Status == SiteCampaignStatus.Sending, cancellationToken);
        }
        var ids = batch.Select(item => item.SubscriberId).ToList();
        var confirmed = await db.Subscribers.AsNoTracking().Where(item => ids.Contains(item.Id) && item.Status == SiteSubscriberStatus.Confirmed)
            .Select(item => item.Id).ToListAsync(cancellationToken);
        var brand = SiteBrands.Name(sending.Site);
        var team = SiteForms.NormalizeEmail(configuration["Site:ContactNotifyEmail"]);
        foreach (var recipient in batch)
        {
            if (!confirmed.Contains(recipient.SubscriberId))
            {
                recipient.Attempts = Skipped;
                continue;
            }
            var token = SiteForms.NewToken();
            var leave = SiteBrands.Link(sending.Site, configuration, SiteBrands.LeavePath(sending.Site), token);
            db.SubscriberTokens.Add(new SiteSubscriberToken { Id = Guid.NewGuid(), SubscriberId = recipient.SubscriberId, TokenHash = SiteForms.HashToken(token), CreatedAt = now });
            bool queued;
            try
            {
                queued = await integrations.QueueEmailAsync(recipient.MessageId, recipient.Email, sending.Subject, SiteMail.Campaign(brand, sending.Body, leave),
                    cancellationToken, SiteIntegrations.CampaignType, new EmailOptions(brand, team, leave));
            }
            catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException && !cancellationToken.IsCancellationRequested)
            {
                queued = false;
            }
            if (queued) recipient.QueuedAt = now;
            else recipient.Attempts++;
        }
        await db.SaveChangesAsync(cancellationToken);
        return true;
    }
}

/// <summary>
/// The sites' e-mails. Everything a person wrote (a message, an answer, a newsletter) is HTML-encoded; a newsletter may use
/// "## " headings, "- " lists and [text](https://…) links, nothing else.
/// </summary>
public static partial class SiteMail
{
    private static string Frame(string brand, string inner, string? footer = null) => $"""
        <div style="font-family:Arial,Helvetica,sans-serif;max-width:600px;margin:0 auto;padding:24px;color:#1C2430;line-height:1.6">
          <p style="margin:0 0 4px;font-size:14px;color:#4A5563">{E(brand)}</p>
          {inner}
          {(footer is null ? "" : $"<p style=\"margin:28px 0 0;padding-top:16px;border-top:1px solid #DDE2E8;font-size:13px;color:#4A5563\">{footer}</p>")}
        </div>
        """;

    private static string Button(string link, string label) =>
        $"<p style=\"margin:20px 0 0\"><a href=\"{E(link)}\" style=\"display:inline-block;padding:12px 18px;background:#1C2430;color:#FFFFFF;border-radius:8px;text-decoration:none\">{E(label)}</a></p>";

    public static string Notice(string brand, string link) => Frame(brand,
        "<h1 style=\"margin:0 0 16px;font-size:20px\">Yeni iletişim mesajı</h1>" +
        "<p style=\"margin:0 0 12px\">Sitedeki iletişim formundan yeni bir mesaj geldi. Mesajı yönetim panelinden okuyup yanıtlayın; sitede bir iş günü içinde dönüleceği yazıyor.</p>" +
        Button(link, "Mesajları aç"));

    public static string Receipt(string brand) => Frame(brand,
        "<h1 style=\"margin:0 0 16px;font-size:20px\">Mesajınızı aldık</h1>" +
        "<p style=\"margin:0 0 12px\">İletişim formundan gönderdiğiniz mesaj bize ulaştı. Bir iş günü içinde bu e-posta adresine dönüyoruz.</p>" +
        "<p style=\"margin:0;font-size:14px;color:#4A5563\">Bu mesajı siz göndermediyseniz e-postayı yok sayabilirsiniz.</p>");

    public static string Reply(string brand, string name, string answer, string original) => Frame(brand,
        $"<p style=\"margin:0 0 12px\">Merhaba {E(name)},</p>{Paragraphs(answer)}" +
        $"<p style=\"margin:24px 0 6px;font-size:13px;color:#4A5563\">Sizin mesajınız:</p>" +
        $"<blockquote style=\"margin:0;padding:8px 12px;border-left:3px solid #DDE2E8;color:#4A5563;font-size:14px\">{Paragraphs(Shorten(original, 1500))}</blockquote>",
        "Bu e-postayı yanıtlayarak bize yazabilirsiniz.");

    public static string Confirmation(string brand, string confirmLink, string leaveLink) => Frame(brand,
        "<h1 style=\"margin:0 0 16px;font-size:20px\">Aboneliğinizi onaylayın</h1>" +
        $"<p style=\"margin:0 0 12px\">{E(brand)} bültenine abone olmak için aşağıdaki düğmeye tıklayın. Bağlantı 48 saat geçerlidir. Bu isteği siz yapmadıysanız e-postayı yok sayın; adresiniz listeye eklenmez.</p>" +
        Button(confirmLink, "Aboneliği onayla"),
        $"İsteği geri almak için: <a href=\"{E(leaveLink)}\" style=\"color:#1C2430\">abonelik isteğini iptal et</a>");

    public static string Campaign(string brand, string body, string leaveLink) => Frame(brand, Body(body),
        $"Bu e-postayı {E(brand)} bültenine abone olduğunuz için aldınız. <a href=\"{E(leaveLink)}\" style=\"color:#1C2430\">Abonelikten çık</a>");

    /// <summary>The newsletter text: blocks split by an empty line; "## " heading, a block of "- " lines a list, else a paragraph.</summary>
    public static string Body(string text)
    {
        var html = new StringBuilder();
        foreach (var block in Blocks(text))
        {
            var lines = block.Split('\n').Select(line => line.TrimEnd()).ToArray();
            if (lines.Length == 1 && lines[0].StartsWith("## ", StringComparison.Ordinal))
                html.Append("<h2 style=\"margin:24px 0 8px;font-size:18px\">").Append(Inline(lines[0][3..].Trim())).Append("</h2>");
            else if (lines.All(line => line.StartsWith("- ", StringComparison.Ordinal)))
                html.Append("<ul style=\"margin:0 0 12px;padding-left:20px\">")
                    .Append(string.Concat(lines.Select(line => $"<li>{Inline(line[2..].Trim())}</li>"))).Append("</ul>");
            else
                html.Append("<p style=\"margin:0 0 12px\">").Append(string.Join("<br>", lines.Select(Inline))).Append("</p>");
        }
        return html.ToString();
    }

    private static string Paragraphs(string text) =>
        string.Concat(Blocks(text).Select(block => $"<p style=\"margin:0 0 12px\">{string.Join("<br>", block.Split('\n').Select(E))}</p>"));

    private static IEnumerable<string> Blocks(string text) =>
        Regex.Split(text.Replace("\r\n", "\n").Replace('\r', '\n').Trim(), "\n[ \t]*\n").Select(block => block.Trim('\n')).Where(block => block.Length > 0);

    [GeneratedRegex(@"\[([^\]\n]{1,200})\]\((https://[^\s()<>""]{1,500})\)", RegexOptions.CultureInvariant)]
    private static partial Regex LinkPattern();

    private static string Inline(string line)
    {
        var html = new StringBuilder();
        var at = 0;
        foreach (Match match in LinkPattern().Matches(line))
        {
            html.Append(E(line[at..match.Index]));
            html.Append($"<a href=\"{E(match.Groups[2].Value)}\" style=\"color:#1C4E8C\">{E(match.Groups[1].Value)}</a>");
            at = match.Index + match.Length;
        }
        return html.Append(E(line[at..])).ToString();
    }

    private static string Shorten(string text, int length) => text.Length <= length ? text : text[..length] + "…";

    private static string E(string value) => WebUtility.HtmlEncode(value);
}

/// <summary>
/// Deletes what the sites no longer need: answered messages after 180 days, any message after a year, unopened
/// confirmations after a week, and the address list of a newsletter 180 days after it went out (its counts stay).
/// </summary>
public sealed class SiteRetention(IServiceScopeFactory scopeFactory, TimeProvider clock, ILogger<SiteRetention> logger) : BackgroundService
{
    public static readonly TimeSpan AnsweredKeep = TimeSpan.FromDays(180);
    public static readonly TimeSpan MessageKeep = TimeSpan.FromDays(365);
    public static readonly TimeSpan PendingKeep = TimeSpan.FromDays(7);
    public static readonly TimeSpan RecipientKeep = TimeSpan.FromDays(180);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await using var scope = scopeFactory.CreateAsyncScope();
                await RunAsync(scope.ServiceProvider.GetRequiredService<SiteDbContext>(), clock.GetUtcNow().UtcDateTime, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { return; }
            catch (Exception exception) { logger.LogError(exception, "Site retention run failed."); }
            try { await Task.Delay(TimeSpan.FromHours(6), clock, stoppingToken); }
            catch (OperationCanceledException) { return; }
        }
    }

    public static async Task<int> RunAsync(SiteDbContext db, DateTime now, CancellationToken cancellationToken)
    {
        var answered = now - AnsweredKeep;
        var old = now - MessageKeep;
        var pending = now - PendingKeep;
        var sent = now - RecipientKeep;
        var messages = await db.ContactMessages.Where(item => (item.AnsweredAt != null && item.AnsweredAt < answered) || item.CreatedAt < old)
            .ExecuteDeleteAsync(cancellationToken);
        var unopened = await db.Subscribers.Where(item => item.Status == SiteSubscriberStatus.Pending && item.CreatedAt < pending)
            .ExecuteDeleteAsync(cancellationToken);
        if (unopened > 0)
            await db.SubscriberTokens.Where(token => !db.Subscribers.Any(item => item.Id == token.SubscriberId)).ExecuteDeleteAsync(cancellationToken);
        var lists = await db.CampaignRecipients
            .Where(item => db.Campaigns.Any(campaign => campaign.Id == item.CampaignId && campaign.SentAt != null && campaign.SentAt < sent))
            .ExecuteDeleteAsync(cancellationToken);
        return messages + unopened + lists;
    }
}
