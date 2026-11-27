using EduPlatform.Shared.Contracts.Events;
using MassTransit;
using Microsoft.Extensions.Logging;

namespace Notification.Application.Consumers;

public sealed class SiteManagementDueReminderConsumer(ILogger<SiteManagementDueReminderConsumer> logger)
    : IConsumer<SiteManagementDueReminderEvent>
{
    public Task Consume(ConsumeContext<SiteManagementDueReminderEvent> context)
    {
        var msg = context.Message;
        logger.LogInformation(
            "SiteManagement KVKK-safe due reminder received: PropertyId={PropertyId}, UnitId={UnitId}, Kind={Kind}, DueDate={DueDate}",
            msg.PropertyId, msg.UnitId, msg.ReminderKind, msg.DueDate);
        return Task.CompletedTask;
    }
}

public sealed class SiteManagementOnlinePaymentConsumer(ILogger<SiteManagementOnlinePaymentConsumer> logger)
    : IConsumer<SiteManagementOnlinePaymentSucceededEvent>
{
    public Task Consume(ConsumeContext<SiteManagementOnlinePaymentSucceededEvent> context)
    {
        var msg = context.Message;
        logger.LogInformation(
            "SiteManagement online payment settled notification received: PropertyId={PropertyId}, UnitId={UnitId}, Provider={Provider}, IntentId={IntentId}",
            msg.PropertyId, msg.UnitId, msg.ProviderKey, msg.PaymentIntentId);
        return Task.CompletedTask;
    }
}
