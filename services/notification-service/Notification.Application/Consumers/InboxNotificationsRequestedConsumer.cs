using EduPlatform.Shared.Contracts.Events;
using MassTransit;
using Notification.Application.Interfaces;

namespace Notification.Application.Consumers;

/// <summary>28.11.2026: a product drops an in-app notification into its users' inbox (see InboxOperations).</summary>
public sealed class InboxNotificationsRequestedConsumer(IInboxWriter inbox) : IConsumer<InboxNotificationsRequestedV1>
{
    public Task Consume(ConsumeContext<InboxNotificationsRequestedV1> context)
    {
        var m = context.Message;
        return inbox.AddAsync(m.BatchId, m.App, m.UserIds, m.Category, m.Title, m.Body, m.Link, m.Scope, m.GroupId, context.CancellationToken);
    }
}
