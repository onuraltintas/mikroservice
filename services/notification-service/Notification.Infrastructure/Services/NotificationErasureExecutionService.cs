using EduPlatform.Shared.Contracts.Events.Privacy;
using Microsoft.EntityFrameworkCore;
using Notification.Application.Privacy;
using Notification.Infrastructure.Persistence;

namespace Notification.Infrastructure.Services;

public sealed class NotificationErasureExecutionService(
    NotificationDbContext context,
    TimeProvider timeProvider) : INotificationErasureExecutionService
{
    public async Task<NotificationErasureExecutionResult> ExecuteAsync(
        PersonalDataErasureExecutionRequestedV1 message,
        CancellationToken cancellationToken)
    {
        if (message.Scope != PersonalDataScope.Account)
            throw new InvalidOperationException("The erasure scope does not include Notification.");

        return await NotificationRecipientWrites.LockedAsync(context, message.SubjectUserId,
            () => ExecuteLockedAsync(message, cancellationToken), cancellationToken);
    }

    private async Task<NotificationErasureExecutionResult> ExecuteLockedAsync(
        PersonalDataErasureExecutionRequestedV1 message, CancellationToken cancellationToken)
    {

        var existing = await context.ErasureExecutions
            .SingleOrDefaultAsync(item => item.RequestId == message.RequestId, cancellationToken);
        if (existing is not null)
        {
            if (!await context.ErasedRecipients.AnyAsync(x => x.UserId == message.SubjectUserId, cancellationToken))
            {
                context.ErasedRecipients.Add(NotificationErasedRecipient.Create(message.SubjectUserId, existing.CompletedAt));
                await context.SaveChangesAsync(cancellationToken);
            }
            return ToResult(existing);
        }

        var notifications = await context.Notifications
            .Where(item => item.UserId == message.SubjectUserId)
            .ToListAsync(cancellationToken);
        context.Notifications.RemoveRange(notifications);
        var emailDeliveries = await context.EmailDeliveries
            .Where(item => item.SubjectUserId == message.SubjectUserId)
            .ToListAsync(cancellationToken);
        var supportRequests = await context.SupportRequests
            .Where(item => item.SubjectUserId == message.SubjectUserId)
            .ToListAsync(cancellationToken);
        var supportRequestIds = supportRequests.Select(item => item.Id).ToList();
        var supportForwardDeliveries = await context.SupportForwardDeliveries
            .Where(item => supportRequestIds.Contains(item.SupportRequestId))
            .ToListAsync(cancellationToken);
        context.EmailDeliveries.RemoveRange(emailDeliveries);
        context.SupportForwardDeliveries.RemoveRange(supportForwardDeliveries);
        context.SupportRequests.RemoveRange(supportRequests);
        // Roadmap O8: the user's notification choices go with the account.
        context.NotificationPreferences.RemoveRange(await context.NotificationPreferences.Where(item => item.UserId == message.SubjectUserId).ToListAsync(cancellationToken));
        context.TextMessageDeliveries.RemoveRange(await context.TextMessageDeliveries.Where(item => item.SubjectUserId == message.SubjectUserId).ToListAsync(cancellationToken));
        context.PendingContactDeliveries.RemoveRange(await context.PendingContactDeliveries.Where(item => item.UserId == message.SubjectUserId).ToListAsync(cancellationToken));
        context.CommercialMessageConsents.RemoveRange(await context.CommercialMessageConsents.Where(item => item.UserId == message.SubjectUserId).ToListAsync(cancellationToken));
        // Push (28.11.2026): the user's phones and any message still waiting for them.
        context.PushDevices.RemoveRange(await context.PushDevices.Where(item => item.UserId == message.SubjectUserId).ToListAsync(cancellationToken));
        context.PushDeliveries.RemoveRange(await context.PushDeliveries.Where(item => item.UserId == message.SubjectUserId).ToListAsync(cancellationToken));
        var receipt = NotificationErasureExecutionReceipt.Complete(
            message.RequestId,
            notifications.Count + emailDeliveries.Count + supportRequests.Count
                + supportForwardDeliveries.Count,
            timeProvider.GetUtcNow().UtcDateTime);
        context.ErasureExecutions.Add(receipt);
        if (!await context.ErasedRecipients.AnyAsync(x => x.UserId == message.SubjectUserId, cancellationToken))
            context.ErasedRecipients.Add(NotificationErasedRecipient.Create(message.SubjectUserId, timeProvider.GetUtcNow().UtcDateTime));
        await context.SaveChangesAsync(cancellationToken);
        return ToResult(receipt);
    }

    private static NotificationErasureExecutionResult ToResult(
        NotificationErasureExecutionReceipt receipt) =>
        new(receipt.Id, receipt.RequestId, receipt.DeletedRecordCount, receipt.CompletedAt);
}
