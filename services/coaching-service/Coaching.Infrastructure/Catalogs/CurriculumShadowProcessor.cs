using System.Text.Json;
using Coaching.Application.CatalogAdministration;
using Coaching.Domain.Entities;
using Coaching.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Coaching.Infrastructure.Catalogs;

/// <summary>
/// ADR-003, step 3 (shadow mode): reads the curriculum service's snapshot, then Koçluk's copy, compares them and keeps the
/// result. It writes nothing but its own run records; the catalog stays as Koçluk's curriculum screens leave it.
/// </summary>
public sealed class CurriculumShadowProcessor(CoachingDbContext db, CoachingCurriculumCopyReader copy, ICurriculumSnapshotSource snapshot,
    TimeProvider clock, ILogger<CurriculumShadowProcessor> logger)
{
    public const int KeepDays = 90;
    public const int MaxListed = 200;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public async Task<CurriculumShadowRunResponse> RunAsync(CancellationToken cancellationToken)
    {
        var startedAt = clock.GetUtcNow().UtcDateTime;
        CurriculumShadowRun run;
        try
        {
            var curriculum = await snapshot.GetSnapshotJsonAsync(cancellationToken);
            var coaching = await copy.ReadAsync(cancellationToken);
            var result = CurriculumShadowComparer.Compare(curriculum, coaching);
            run = CurriculumShadowRun.Completed(startedAt, clock.GetUtcNow().UtcDateTime, result.Sequence, result.DifferenceCount,
                JsonSerializer.Serialize(new { lists = result.Lists, samples = result.Samples }, Json));
        }
        catch (Exception error) when (error is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            run = CurriculumShadowRun.Failed(startedAt, clock.GetUtcNow().UtcDateTime, $"{error.GetType().Name}: {error.Message}");
        }

        db.CurriculumShadowRuns.Add(run);
        await db.SaveChangesAsync(cancellationToken);
        var keepFrom = run.StartedAt.AddDays(-KeepDays);
        await db.CurriculumShadowRuns.Where(old => old.StartedAt < keepFrom).ExecuteDeleteAsync(cancellationToken);

        if (run.Outcome == CurriculumShadowOutcomes.Failed)
            logger.LogWarning("Curriculum shadow run failed: {Error}", run.Error);
        else if (run.DifferenceCount > 0)
            logger.LogWarning("Curriculum shadow run found {DifferenceCount} differences at change set {Sequence}.", run.DifferenceCount, run.CurriculumSequence);
        else
            logger.LogInformation("Curriculum shadow run matched at change set {Sequence}.", run.CurriculumSequence);
        return Map(run);
    }

    public async Task<IReadOnlyList<CurriculumShadowRunResponse>> ListAsync(int limit, CancellationToken cancellationToken)
    {
        var runs = await db.CurriculumShadowRuns.AsNoTracking().OrderByDescending(run => run.StartedAt).ThenByDescending(run => run.Id)
            .Take(Math.Clamp(limit, 1, MaxListed)).ToListAsync(cancellationToken);
        return runs.Select(Map).ToArray();
    }

    private static CurriculumShadowRunResponse Map(CurriculumShadowRun run)
    {
        using var summary = JsonDocument.Parse(run.Summary);
        return new(run.Id, run.StartedAt, run.FinishedAt, run.Outcome, run.CurriculumSequence, run.DifferenceCount,
            summary.RootElement.Clone(), run.Error);
    }
}
