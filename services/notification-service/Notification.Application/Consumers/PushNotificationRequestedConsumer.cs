using EduPlatform.Shared.Contracts.Events;
using MassTransit;
using Notification.Application.Interfaces;

namespace Notification.Application.Consumers;

/// <summary>
/// 28.11.2026: a product asks for a phone notification; one outbox row per user is written (erased users are left
/// out, a redelivered event adds nothing) and PushDeliveryWorker sends it through the app's Firebase project.
/// </summary>
public sealed class PushNotificationRequestedConsumer(IPushQueue queue) : IConsumer<PushNotificationRequestedV1>
{
    public async Task Consume(ConsumeContext<PushNotificationRequestedV1> context)
    {
        var message = context.Message;
        var data = new Dictionary<string, string>(message.Data ?? new Dictionary<string, string>());
        if (!string.IsNullOrWhiteSpace(message.Link)) data["link"] = message.Link;
        await queue.QueueAsync(message.PushId, message.App, message.UserIds, message.Title, message.Body, data, message.NotBeforeUtc, context.CancellationToken);
    }
}
