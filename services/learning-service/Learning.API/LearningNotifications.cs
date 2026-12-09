using EduPlatform.Shared.Contracts.Events;
using Learning.Application;
using Learning.Infrastructure;
using MassTransit;

namespace Learning.API;

/// <summary>ADR-004 L2.4: maxöğren's notices to the notification service's inbox (app "maxogren").</summary>
public sealed class InboxLearningNotifier(IPublishEndpoint publish, ILogger<InboxLearningNotifier> logger) : ILearningNotifier
{
    public async Task NotifyAsync(IReadOnlyCollection<Guid> userIds, string category, string title, string body, string? link, CancellationToken cancellationToken)
    {
        if (userIds.Count == 0) return;
        try
        {
            foreach (var batch in userIds.Distinct().Chunk(500))
                await publish.Publish(new InboxNotificationsRequestedV1(Guid.NewGuid(), ILearningNotifier.App, batch, category,
                    title.Length > 160 ? title[..160] : title, body.Length > 1000 ? body[..1000] : body, link), cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            logger.LogWarning(exception, "A maxöğren notice could not be sent ({Category}).", category);
        }
    }
}

/// <summary>Every 30 minutes: the "son gün yaklaşıyor" notices.</summary>
public sealed class AssignmentReminderWorker(IServiceScopeFactory scopes, ILogger<AssignmentReminderWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(30));
        do
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                var sent = await scope.ServiceProvider.GetRequiredService<AssignmentService>().RemindAsync(stoppingToken);
                if (sent > 0) logger.LogInformation("{Count} maxöğren due-date notices sent.", sent);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                logger.LogWarning(exception, "maxöğren due-date notices failed; they are tried again in 30 minutes.");
            }
        } while (await timer.WaitForNextTickAsync(stoppingToken));
    }
}
