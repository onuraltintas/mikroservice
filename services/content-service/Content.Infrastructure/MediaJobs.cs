using Content.Application;
using Content.Domain;
using Microsoft.EntityFrameworkCore;

namespace Content.Infrastructure;

/// <summary>ADR-002 F3: video jobs. A job is claimed under a row lock (SKIP LOCKED), so two workers never take the same one.</summary>
public sealed class MediaJobs(ContentDbContext db, TimeProvider clock) : IMediaJobs
{
    public async Task<MediaJobResponse?> ForAssetAsync(Guid assetId, CancellationToken cancellationToken) =>
        await db.MediaJobs.AsNoTracking().FirstOrDefaultAsync(job => job.AssetId == assetId, cancellationToken) is { } job ? MediaJobResponse.From(job) : null;

    public async Task<MediaJobResponse?> RetryAsync(Guid assetId, CancellationToken cancellationToken)
    {
        var job = await db.MediaJobs.FirstOrDefaultAsync(x => x.AssetId == assetId, cancellationToken);
        if (job is null) return null;
        job.Retry();
        await db.SaveChangesAsync(cancellationToken);
        return MediaJobResponse.From(job);
    }

    public async Task<ClaimedMediaJob?> ClaimAsync(TimeSpan lease, CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var job = await db.MediaJobs.FromSqlInterpolated($"""
            SELECT * FROM content.media_jobs
            WHERE "Status" = 'Queued' OR ("Status" = 'Running' AND "LeaseUntil" < {now})
            ORDER BY "CreatedAt" LIMIT 1 FOR UPDATE SKIP LOCKED
            """).FirstOrDefaultAsync(cancellationToken);
        if (job is null) return null;
        if (job.Status == MediaJobStatus.Running && job.Attempts >= MediaJob.MaxAttempts)
        {
            job.Fail("İşçi üç kez yarıda kaldı.", now);
            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return null;
        }
        job.Start(now, lease);
        var asset = await db.Assets.AsNoTracking().FirstAsync(x => x.Id == job.AssetId, cancellationToken);
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return new ClaimedMediaJob(job.Id, job.AssetId, asset.StorageKey, MediaJob.Folder(job.AssetId));
    }

    public async Task FinishAsync(Guid jobId, double? durationSeconds, IReadOnlyList<string> renditions, CancellationToken cancellationToken)
    {
        var job = await db.MediaJobs.FirstAsync(x => x.Id == jobId, cancellationToken);
        job.Finish(durationSeconds, renditions, clock.GetUtcNow().UtcDateTime);
        await db.SaveChangesAsync(cancellationToken);
    }

    public async Task FailAsync(Guid jobId, string error, CancellationToken cancellationToken)
    {
        var job = await db.MediaJobs.FirstAsync(x => x.Id == jobId, cancellationToken);
        job.Fail(error, clock.GetUtcNow().UtcDateTime);
        await db.SaveChangesAsync(cancellationToken);
    }
}
