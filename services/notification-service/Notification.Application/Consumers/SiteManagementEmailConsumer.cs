using EduPlatform.Shared.Contracts.Events;
using MassTransit;
using Microsoft.EntityFrameworkCore;
using Notification.Application.Configuration;
using Notification.Application.Interfaces;
using Notification.Application.Messaging;
using Notification.Domain.Entities;

namespace Notification.Application.Consumers;

/// <summary>
/// OnAl Site Takip e-mails (plan section 3): debts, reminders, receipts, notices, announcements, invitations. The layout
/// can be changed in the admin panel's e-mail templates (<see cref="TemplateName"/>; placeholders {{Site}}, {{Title}},
/// {{Content}}, {{Action}}, {{PreferencesLink}}).
/// </summary>
public sealed class SiteManagementEmailConsumer(IEmailDeliveryQueue queue, INotificationDbContext db) : IConsumer<SiteManagementEmailRequestedV1>
{
    public const string TemplateName = "SiteManagement_Email";

    public async Task Consume(ConsumeContext<SiteManagementEmailRequestedV1> context)
    {
        var message = context.Message;
        if (string.IsNullOrWhiteSpace(message.RecipientEmail) || !message.RecipientEmail.Contains('@')) return;
        var template = await db.EmailTemplates.AsNoTracking()
            .FirstOrDefaultAsync(item => item.TemplateName == TemplateName && item.IsActive, context.CancellationToken);
        var content = string.Concat(message.Paragraphs.Select(p => $"<p style=\"margin:0 0 12px\">{EmailContent.Html(p)}</p>"));
        var action = string.IsNullOrWhiteSpace(message.ActionUrl) ? string.Empty
            : $"<p style=\"margin:20px 0\"><a href=\"{EmailContent.Html(message.ActionUrl)}\" style=\"background:#0F766E;color:#fff;padding:12px 20px;border-radius:10px;text-decoration:none;font-weight:bold\">{EmailContent.Html(message.ActionText ?? "Aç")}</a></p>";
        var site = EmailContent.Html(message.SiteName);
        var preferences = EmailContent.Html(message.PreferencesUrl);
        var body = template is null || preferences.Length == 0
            ? Layout(site, EmailContent.Html(message.Title), content, action, preferences)
            : template.Body.Replace("{{Site}}", site).Replace("{{Title}}", EmailContent.Html(message.Title)).Replace("{{Content}}", content)
                .Replace("{{Action}}", action).Replace("{{PreferencesLink}}", preferences);
        var sender = EmailContent.SubjectText(message.SiteName).Trim();
        if (sender.Length > 120) sender = sender[..120];
        await queue.QueueFromAsync(MessageIds.Require(context), nameof(SiteManagementEmailConsumer), message.RecipientEmail.Trim(),
            EmailContent.SubjectText(message.Subject), body,
            new EmailSender(sender, ValidReplyTo(message.ReplyTo), string.IsNullOrWhiteSpace(message.PreferencesUrl) ? null : message.PreferencesUrl), context.CancellationToken);
    }

    private static string? ValidReplyTo(string? value) =>
        value is { Length: > 3 and <= 160 } v && v.Contains('@') && !v.Contains('\r') && !v.Contains('\n') ? v.Trim() : null;

    /// <summary>No preferences link (a contact-form answer goes to someone without an account): only the sender line.</summary>
    public static string Layout(string site, string title, string content, string action, string preferences) => preferences.Length == 0 ? $"""
        <div style="font-family:Arial,Helvetica,sans-serif;max-width:600px;margin:0 auto;padding:24px;color:#0F172A;line-height:1.6">
          <p style="margin:0 0 4px;font-size:14px;color:#0F766E;font-weight:bold">{site}</p>
          <h1 style="margin:0 0 16px;font-size:20px">{title}</h1>
          {content}{action}
          <hr style="border:0;border-top:1px solid #E2E8F0;margin:24px 0 12px">
          <p style="margin:0;font-size:12px;color:#475569">Bu e-posta OnAl Site Takip ile gönderildi. Yanıtlamak için bu e-postayı yanıtlayabilirsiniz.</p>
        </div>
        """ : $"""
        <div style="font-family:Arial,Helvetica,sans-serif;max-width:600px;margin:0 auto;padding:24px;color:#0F172A;line-height:1.6">
          <p style="margin:0 0 4px;font-size:14px;color:#0F766E;font-weight:bold">{site}</p>
          <h1 style="margin:0 0 16px;font-size:20px">{title}</h1>
          {content}{action}
          <hr style="border:0;border-top:1px solid #E2E8F0;margin:24px 0 12px">
          <p style="margin:0;font-size:12px;color:#475569">Bu e-posta OnAl Site Takip ile gönderildi.
          Bildirim tercihlerinizi <a href="{preferences}" style="color:#475569">buradan</a> değiştirebilirsiniz.</p>
        </div>
        """;
}
