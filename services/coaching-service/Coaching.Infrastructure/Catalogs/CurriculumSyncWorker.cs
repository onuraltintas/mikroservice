using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Coaching.Infrastructure.Catalogs;

/// <summary>
/// ADR-003, step 4a: asks the curriculum service for new change sets every Curriculum:Sync:IntervalSeconds (default 30) and
/// applies them, once a deployment turns applying on (Curriculum:Sync:Enabled) and an admin has started it.
/// </summary>
public sealed class CurriculumSyncWorker(IServiceScopeFactory scopes, IConfiguration configuration, TimeProvider clock,
    ILogger<CurriculumSyncWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var interval = TimeSpan.FromSeconds(Math.Clamp(configuration.GetValue("Curriculum:Sync:IntervalSeconds", 30), 10, 3600));
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                await scope.ServiceProvider.GetRequiredService<CurriculumSyncProcessor>().ApplyPendingAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            catch (Exception error) { logger.LogError(error, "Curriculum change sets could not be applied; the next cycle retries from the same change set."); }
            await Task.Delay(interval, clock, stoppingToken);
        }
    }
}
