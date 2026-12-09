using Content.Infrastructure;

namespace Content.API;

/// <summary>ADR-004 L4.1: once a day, erases the teacher libraries closed 90 days ago (Content:Retention:Enabled, on by default).</summary>
public sealed class TeacherLibraryRetentionWorker(IServiceScopeFactory scopes, ILogger<TeacherLibraryRetentionWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                await scope.ServiceProvider.GetRequiredService<TeacherLibraryRetention>().EraseExpiredAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { return; }
            catch (Exception exception) { logger.LogError(exception, "Teacher library retention failed"); }
            await Task.Delay(TimeSpan.FromHours(24), stoppingToken);
        }
    }
}
