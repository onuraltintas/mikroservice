using EduPlatform.Shared.Contracts.Events;
using MassTransit;
using Notification.Application.Interfaces;
using Notification.Application.Messaging;

namespace Notification.Application.Consumers;

/// <summary>
/// OnAl Site Takip SMS (28.11.2026): the site's switches, monthly allowance and the user's choice are already applied;
/// this queues the text for the platform Netgsm account. Erased recipients get nothing; a redelivered event is queued once.
/// </summary>
public sealed class SiteManagementTextConsumer(ITextMessageQueue queue) : IConsumer<SiteManagementTextRequestedV1>
{
    public const string ConsumerType = "SiteManagementText";

    public async Task Consume(ConsumeContext<SiteManagementTextRequestedV1> context)
    {
        var message = context.Message;
        if (string.IsNullOrWhiteSpace(message.RecipientPhone) || string.IsNullOrWhiteSpace(message.Body)) return;
        await queue.QueueAsync(MessageIds.Require(context), "Sms", ConsumerType, message.RecipientPhone, message.Body,
            message.RecipientUserId == Guid.Empty ? null : message.RecipientUserId, context.CancellationToken);
    }
}
