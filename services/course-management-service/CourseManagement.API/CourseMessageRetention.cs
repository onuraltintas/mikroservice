using CourseManagement.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace CourseManagement.API;

public sealed class CourseMessagingOptions
{
    public const string SectionName = "CourseManagement:Messaging";

    /// <summary>
    /// User decision 18.12.2026 (legal approval still pending): a conversation is deleted this many days after its last
    /// message, with its files. Zero or less keeps conversations until the workspace or the account is deleted.
    /// </summary>
    public int RetentionDays { get; init; } = 365;
}

/// <summary>Deletes conversations whose last message is older than the retention period (veli planı Aşama 6).</summary>
public sealed class CourseMessageRetentionWorker(IServiceScopeFactory scopeFactory, CourseMessagingOptions options, TimeProvider clock,
    ILogger<CourseMessageRetentionWorker> logger) : BackgroundService
{
    private static readonly TimeSpan StartDelay = TimeSpan.FromMinutes(15), Interval = TimeSpan.FromHours(24);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try { await Task.Delay(StartDelay, clock, stoppingToken); }
        catch (OperationCanceledException) { return; }
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                var deleted = await RunOnceAsync(stoppingToken);
                if (deleted > 0) logger.LogInformation("Deleted {Count} conversations past the retention period.", deleted);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { return; }
            catch (Exception exception) { logger.LogError(exception, "Course message retention run failed."); }

            try { await Task.Delay(Interval, clock, stoppingToken); }
            catch (OperationCanceledException) { return; }
        }
    }

    public async Task<int> RunOnceAsync(CancellationToken ct)
    {
        if (options.RetentionDays <= 0) return 0;
        await using var scope = scopeFactory.CreateAsyncScope();
        return await CourseMessageRetention.DeleteExpiredAsync(scope.ServiceProvider.GetRequiredService<CourseManagementDbContext>(),
            clock.GetUtcNow() - TimeSpan.FromDays(options.RetentionDays), clock.GetUtcNow(), ct);
    }
}

public static class CourseMessageRetention
{
    public const int BatchSize = 500;

    /// <summary>
    /// Deletes conversations last written to before the cutoff; messages, reviews and files go with them (cascade). Files are
    /// handed to the attachment cleanup queue in the same transaction.
    /// </summary>
    public static async Task<int> DeleteExpiredAsync(CourseManagementDbContext db, DateTimeOffset cutoff, DateTimeOffset now, CancellationToken ct)
    {
        var total = 0;
        while (true)
        {
            await using var transaction = await db.Database.BeginTransactionAsync(ct);
            // Locked in the transaction: a conversation written to meanwhile, or getting a file, waits or is skipped.
            var ids = await db.Conversations.FromSqlInterpolated($"""
                SELECT * FROM "CourseConversations" WHERE "LastMessageAt" < {cutoff}
                ORDER BY "LastMessageAt" LIMIT {BatchSize} FOR UPDATE SKIP LOCKED
                """).AsNoTracking().Select(item => item.Id).ToListAsync(ct);
            if (ids.Count == 0) { await transaction.CommitAsync(ct); return total; }
            var batch = ids.ToArray();
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO "CourseAssignmentAttachmentCleanupRequests" ("Id", "StorageKey", "QueuedAt")
                SELECT gen_random_uuid(), a."StorageKey", {now} FROM "CourseMessageAttachments" a WHERE a."ConversationId" = ANY({batch})
                ON CONFLICT ("StorageKey") DO NOTHING
                """, ct);
            total += await db.Conversations.Where(item => Enumerable.Contains(batch, item.Id) && item.LastMessageAt < cutoff).ExecuteDeleteAsync(ct);
            await transaction.CommitAsync(ct);
            if (ids.Count < BatchSize) return total;
        }
    }
}
