using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace SiteManagement.Infrastructure.Charges;

/// <summary>
/// Plan 2.3c / 2.5: every hour, recurring charges due up to today and the late fees accrued up to today. Both
/// operations are idempotent, and a PostgreSQL advisory lock keeps two servers from running them at once.
/// </summary>
public sealed class FinanceScheduler(IServiceScopeFactory scopes, TimeProvider time, ILogger<FinanceScheduler> logger) : BackgroundService
{
    private const long LockKey = 0x5173_7465_5461_6B70; // "SiteTakp"

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromHours(1));
        do
        {
            try { await RunOnceAsync(stoppingToken); }
            catch (Exception ex) when (ex is not OperationCanceledException) { logger.LogError(ex, "Site Takip finance run failed."); }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }

    public async Task RunOnceAsync(CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<SiteManagementDbContext>();
        await db.Database.OpenConnectionAsync(ct);
        var locked = (await db.Database.SqlQuery<bool>($"SELECT pg_try_advisory_lock({LockKey}) AS \"Value\"").ToListAsync(ct)).First();
        if (!locked) return;
        try
        {
            var ops = scope.ServiceProvider.GetRequiredService<ChargeOperations>();
            var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(time.GetUtcNow(), TimeZoneInfo.FindSystemTimeZoneById("Europe/Istanbul")).DateTime);
            var recurring = await ops.RunRecurringAsync(null, today, ct);
            var properties = await db.Properties.AsNoTracking().Where(p => p.LateFeeEnabled && p.Status == Domain.PropertyStatus.Active)
                .Select(p => p.Id).ToListAsync(ct);
            var fees = 0;
            foreach (var propertyId in properties)
            {
                db.ChangeTracker.Clear();
                fees += (await ops.RunLateFeesAsync(propertyId, today, Guid.Empty, ct)).ChargesCreated;
            }
            logger.LogInformation("Site Takip finance run: {Batches} recurring batches, {Fees} late fees.", recurring.BatchesCreated, fees);
        }
        finally
        {
            await db.Database.ExecuteSqlAsync($"SELECT pg_advisory_unlock({LockKey})", ct);
        }
    }
}
