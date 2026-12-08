using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace EduPlatform.Shared.Curriculum;

/// <summary>
/// Asks curriculum-service for its last change-set sequence every <see cref="CurriculumClientOptions.RefreshEvery"/>; when
/// it moved, the fresh answers in memory are forgotten, so an edit shows within seconds without storing any copy.
/// </summary>
public sealed class CurriculumCacheRefresher(ICurriculumClient client, IOptions<CurriculumClientOptions> options, ILogger<CurriculumCacheRefresher> logger)
    : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        long? seen = null;
        using var timer = new PeriodicTimer(options.Value.RefreshEvery);
        do
        {
            try
            {
                var current = await client.CurrentSequenceAsync(stoppingToken);
                if (seen is not null && current != seen)
                {
                    client.Invalidate();
                    logger.LogInformation("Curriculum changed ({From} → {To}); cached answers forgotten", seen, current);
                }
                seen = current;
            }
            catch (CurriculumUnavailableException)
            {
                // Nothing to do: stale answers keep serving, and the next tick tries again.
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }
}
