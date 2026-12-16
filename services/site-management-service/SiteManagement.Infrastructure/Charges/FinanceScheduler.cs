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
            // 16.12.2026: this month's bill of every monthly payable (salary, accountant, elevator).
            db.ChangeTracker.Clear();
            var payables = scope.ServiceProvider.GetRequiredService<Payables.PayableOperations>();
            var bills = await payables.RunRecurringAsync(null, today, ct);
            await payables.RemoveStaleDraftsAsync(ct);
            var properties = await db.Properties.AsNoTracking().Where(p => p.LateFeeEnabled && p.Status == Domain.PropertyStatus.Active)
                .Select(p => p.Id).ToListAsync(ct);
            var fees = 0;
            foreach (var propertyId in properties)
            {
                db.ChangeTracker.Clear();
                fees += (await ops.RunLateFeesAsync(propertyId, today, Guid.Empty, ct)).ChargesCreated;
            }
            // Plan section 3: reminders from 09:00 (Istanbul) on; each charge and kind is sent once.
            var reminders = 0;
            var localHour = TimeZoneInfo.ConvertTime(time.GetUtcNow(), TimeZoneInfo.FindSystemTimeZoneById("Europe/Istanbul")).Hour;
            if (localHour >= 9)
            {
                var notifications = scope.ServiceProvider.GetRequiredService<Notifications.NotificationOperations>();
                var active = await db.Properties.AsNoTracking().Where(p => p.Status == Domain.PropertyStatus.Active).Select(p => p.Id).ToListAsync(ct);
                foreach (var propertyId in active)
                {
                    db.ChangeTracker.Clear();
                    reminders += (await notifications.RunRemindersAsync(propertyId, today, ct)).Sent;
                    db.ChangeTracker.Clear();
                    reminders += await payables.RunRemindersAsync(propertyId, today, ct);
                }
            }
            logger.LogInformation("Site Takip finance run: {Batches} recurring batches, {Bills} bills, {Fees} late fees, {Reminders} reminders.", recurring.BatchesCreated, bills, fees, reminders);
            // 15.12.2026: old bank receipts and photos of closed requests are removed (SiteManagement:Retention).
            db.ChangeTracker.Clear();
            var removed = await scope.ServiceProvider.GetRequiredService<Files.SiteFileOperations>().RunRetentionAsync(ct);
            if (removed.NoticeReceipts + removed.PaymentReceipts + removed.TicketPhotos + removed.ExpenseDocuments > 0)
                logger.LogInformation("Site Takip file retention: {Notices} notice receipts, {Payments} payment receipts, {Photos} request photos, {Docs} expense documents removed.",
                    removed.NoticeReceipts, removed.PaymentReceipts, removed.TicketPhotos, removed.ExpenseDocuments);
        }
        finally
        {
            await db.Database.ExecuteSqlAsync($"SELECT pg_advisory_unlock({LockKey})", ct);
        }
    }
}
