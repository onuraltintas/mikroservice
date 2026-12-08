using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Coaching.Infrastructure.Catalogs;

/// <summary>
/// ADR-003, step 3: runs the shadow comparison every Curriculum:Shadow:IntervalMinutes (default 60) once a deployment turns
/// shadow mode on (Curriculum:Shadow:Enabled).
/// </summary>
public sealed class CurriculumShadowWorker(IServiceScopeFactory scopes, IConfiguration configuration, TimeProvider clock,
    ILogger<CurriculumShadowWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var interval = TimeSpan.FromMinutes(Math.Clamp(configuration.GetValue("Curriculum:Shadow:IntervalMinutes", 60), 5, 1440));
        // Let both services start before the first comparison.
        await Task.Delay(TimeSpan.FromMinutes(1), clock, stoppingToken);
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                await scope.ServiceProvider.GetRequiredService<CurriculumShadowProcessor>().RunAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            catch (Exception error) { logger.LogError(error, "The curriculum shadow run could not be recorded; the next cycle will retry."); }
            await Task.Delay(interval, clock, stoppingToken);
        }
    }
}
