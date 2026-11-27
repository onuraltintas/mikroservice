using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace SiteManagement.Infrastructure.Notifications;

/// <summary>
/// Every 30 seconds: notifications left by finance changes, scheduled manager messages that are due, and push held back
/// in quiet hours. Each step is safe to run on several servers (rows are claimed or marked sent).
/// </summary>
public sealed class NotificationDispatcher(IServiceScopeFactory scopes, ILogger<NotificationDispatcher> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(30));
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                var ops = scope.ServiceProvider.GetRequiredService<NotificationOperations>();
                await ops.FlushOutboxAsync(stoppingToken);
                await ops.SendDueBroadcastsAsync(stoppingToken);
                await ops.SendDeferredPushAsync(stoppingToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException) { logger.LogError(ex, "Site Takip notification run failed."); }
        }
    }
}
