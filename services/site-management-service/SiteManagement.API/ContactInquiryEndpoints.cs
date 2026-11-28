using System.Net.Mail;
using System.Security.Claims;
using EduPlatform.Shared.Contracts.Events;
using MassTransit;
using Microsoft.EntityFrameworkCore;
using SiteManagement.Application;
using SiteManagement.Domain;
using SiteManagement.Infrastructure;

namespace SiteManagement.API;

/// <summary>
/// 28.11.2026: messages from onalsitetakip.com/iletisim. The company address hears of each new one (replying to that
/// e-mail answers the sender), and the system admin answers from the admin panel: the answer goes by e-mail with the
/// company address as reply-to, and stays on the message with who sent it.
/// </summary>
public static class ContactInquiryEndpoints
{
    public static void MapContactInquiryEndpoints(this WebApplication app)
    {
        app.MapPost("/api/site-management/v1/admin/cms/inquiries/{inquiryId:guid}/reply", async (Guid inquiryId, ReplyToInquiryRequest request,
            ClaimsPrincipal user, SiteManagementDbContext db, IPublishEndpoint publish, TimeProvider time, CancellationToken ct) =>
        {
            var body = request.Body?.Trim() ?? "";
            var subject = string.IsNullOrWhiteSpace(request.Subject) ? null : request.Subject.Trim();
            if (body.Length < 2) return Results.BadRequest(new { code = "Inquiry.ReplyRequired", message = "Yanıt metni boş olamaz." });
            if (body.Length > 5000) return Results.BadRequest(new { code = "Inquiry.ReplyTooLong", message = "Yanıt en çok 5000 karakter olabilir." });
            if (subject?.Length > 200) return Results.BadRequest(new { code = "Inquiry.SubjectTooLong", message = "Konu en çok 200 karakter olabilir." });

            var inquiry = await db.ContactInquiries.FirstOrDefaultAsync(x => x.Id == inquiryId, ct);
            if (inquiry is null) return Results.NotFound();
            var company = await db.CompanyProfiles.AsNoTracking().FirstOrDefaultAsync(c => c.Id == CompanyProfile.SingletonId, ct);
            var brand = company?.BrandName ?? "OnAl Site Takip";
            var now = time.GetUtcNow();
            var reply = new ContactInquiryReply
            {
                Id = Guid.NewGuid(), InquiryId = inquiry.Id, Subject = subject ?? $"{brand}: mesajınıza yanıt", Body = body,
                RecipientEmail = inquiry.Email, SentByUserId = UserId(user), SentAtUtc = now
            };
            db.ContactInquiryReplies.Add(reply);
            inquiry.IsReviewed = true;
            db.AuditLogEntries.Add(new AuditLogEntry
            {
                Id = Guid.NewGuid(), ActorUserId = reply.SentByUserId, Action = "ContactInquiryReplied",
                EntityType = nameof(ContactInquiry), EntityId = inquiry.Id.ToString(), CreatedAtUtc = now
            });

            var paragraphs = new List<string> { $"Merhaba {inquiry.FullName}," };
            paragraphs.AddRange(body.Split('\n').Select(p => p.TrimEnd()).Where(p => p.Length > 0));
            paragraphs.Add($"— {brand}");
            paragraphs.Add($"{inquiry.CreatedAtUtc.ToOffset(TimeSpan.FromHours(3)):dd.MM.yyyy HH:mm} tarihli mesajınız: \"{Cut(inquiry.Message, 600)}\"");
            await publish.Publish(new SiteManagementEmailRequestedV1(reply.Id, null, brand, inquiry.Email, reply.Subject, "Mesajınıza yanıt",
                paragraphs, null, null, PreferencesUrl: "", ReplyTo: CompanyAddress(company)), ct);
            await db.SaveChangesAsync(ct);
            return Results.Ok(new ContactInquiryReplyDto(reply.Id, reply.Subject, reply.Body, reply.SentAtUtc));
        }).RequireAuthorization("SiteManagementAdmin");
    }

    /// <summary>The public form: checks each field so the database never refuses it, then tells the company address.</summary>
    public static string? Validate(CreateContactInquiryRequest r)
    {
        if (string.IsNullOrWhiteSpace(r.FullName) || string.IsNullOrWhiteSpace(r.Email) || string.IsNullOrWhiteSpace(r.Message))
            return "Ad soyad, e-posta ve mesaj zorunludur.";
        if (r.FullName.Trim().Length > 140) return "Ad soyad en çok 140 karakter olabilir.";
        if (r.Email.Trim().Length > 160 || !MailAddress.TryCreate(r.Email.Trim(), out var mail) || !mail.Host.Contains('.')) return "E-posta adresi geçerli değil.";
        if ((r.PhoneNumber?.Trim().Length ?? 0) > 32) return "Telefon en çok 32 karakter olabilir.";
        if ((r.PropertyName?.Trim().Length ?? 0) > 160) return "Site adı en çok 160 karakter olabilir.";
        if (r.EstimatedUnitCount is < 0 or > 100_000) return "Daire sayısı geçerli değil.";
        if (r.Message.Trim().Length > 2000) return "Mesaj en çok 2000 karakter olabilir.";
        return null;
    }

    public static async Task NotifyCompanyAsync(ContactInquiryDto inquiry, SiteManagementDbContext db, IPublishEndpoint publish, CancellationToken ct)
    {
        var company = await db.CompanyProfiles.AsNoTracking().FirstOrDefaultAsync(c => c.Id == CompanyProfile.SingletonId, ct);
        var to = CompanyAddress(company);
        if (to is null) return;
        var lines = new List<string> { $"{inquiry.FullName} ({inquiry.Email}{(inquiry.PhoneNumber is { Length: > 0 } p ? ", " + p : "")}) iletişim formundan yazdı." };
        if (inquiry.PropertyName is { Length: > 0 } site) lines.Add($"Site: {site}{(inquiry.EstimatedUnitCount is { } n ? $" ({n} daire)" : "")}");
        lines.AddRange(inquiry.Message.Split('\n').Select(x => x.TrimEnd()).Where(x => x.Length > 0));
        lines.Add("Bu e-postayı yanıtlarsanız yanıtınız doğrudan gönderene gider. Yönetim panelinde Site Yönetimi → İletişim mesajları altından da yanıtlayabilirsiniz.");
        await publish.Publish(new SiteManagementEmailRequestedV1(Guid.NewGuid(), null, company?.BrandName ?? "OnAl Site Takip", to,
            $"Yeni iletişim mesajı: {Cut(inquiry.FullName, 60)}", "Yeni iletişim mesajı", lines, null, null, PreferencesUrl: "", ReplyTo: inquiry.Email), ct);
    }

    private static string? CompanyAddress(CompanyProfile? c) =>
        new[] { c?.SupportEmail, c?.Email }.FirstOrDefault(e => !string.IsNullOrWhiteSpace(e) && e.Contains('@'))?.Trim();

    private static string Cut(string value, int max) => value.Length <= max ? value : value[..max] + "…";

    private static Guid UserId(ClaimsPrincipal user) => Guid.TryParse(user.FindFirstValue("sub"), out var id) ? id : Guid.Empty;
}
