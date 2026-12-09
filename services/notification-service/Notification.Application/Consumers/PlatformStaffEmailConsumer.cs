using EduPlatform.Shared.Contracts.Events;
using MassTransit;
using Notification.Application.Configuration;
using Notification.Application.Interfaces;
using Notification.Application.Messaging;

namespace Notification.Application.Consumers;

/// <summary>
/// ADR-005 A4 (09.12.2026): e-mails to the platform's own staff (admins, editors), for example a moderation alert or the
/// weekly deletion summary of the Yapay Zekâ section. Plain layout, the platform's own sender; the sending service never
/// puts a student's words in it.
/// </summary>
public sealed class PlatformStaffEmailConsumer(IEmailDeliveryQueue queue) : IConsumer<PlatformStaffEmailRequestedV1>
{
    public async Task Consume(ConsumeContext<PlatformStaffEmailRequestedV1> context)
    {
        var message = context.Message;
        if (string.IsNullOrWhiteSpace(message.RecipientEmail) || !message.RecipientEmail.Contains('@')) return;
        var content = string.Concat(message.Paragraphs.Select(paragraph => $"<p style=\"margin:0 0 12px\">{EmailContent.Html(paragraph)}</p>"));
        await queue.QueueAsync(MessageIds.Require(context), nameof(PlatformStaffEmailConsumer), message.RecipientEmail.Trim(), EmailContent.SubjectText(message.Subject),
            Layout(EmailContent.Html(message.Section), EmailContent.Html(message.Title), content), null, context.CancellationToken);
    }

    public static string Layout(string section, string title, string content) => $"""
        <div style="font-family:Arial,Helvetica,sans-serif;max-width:600px;margin:0 auto;padding:24px;color:#0F172A;line-height:1.6">
          <p style="margin:0 0 4px;font-size:14px;color:#475569;font-weight:bold">eduivme yönetim paneli, {section}</p>
          <h1 style="margin:0 0 16px;font-size:20px">{title}</h1>
          {content}
          <hr style="border:0;border-top:1px solid #E2E8F0;margin:24px 0 12px">
          <p style="margin:0;font-size:12px;color:#475569">Bu e-posta, yönetim panelinde uyarı alıcısı olarak kayıtlı olduğunuz için gönderildi.</p>
        </div>
        """;
}
