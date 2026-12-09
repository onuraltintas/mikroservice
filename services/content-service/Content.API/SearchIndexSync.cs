using System.Text.Json.Nodes;
using Content.Domain;
using Content.Domain.Bodies;
using Content.Infrastructure;
using EduPlatform.Shared.Ai;
using Microsoft.EntityFrameworkCore;

namespace Content.API;

public sealed record SearchIndexResult(int Indexed, int Removed, int Unchanged, int Failed);

/// <summary>
/// ADR-005 A3: keeps ai-service's search index equal to what is published here. This service is the source of truth; the
/// index is derived and can be rebuilt from nothing. Only eduivme's own published lesson pages go in (an institution's
/// content is its own; questions and answer keys never do). Each run asks the index what it holds and sends what differs.
/// </summary>
public sealed class SearchIndexSync(ContentDbContext db, IAiTools ai, ILogger<SearchIndexSync> logger)
{
    public const string Prefix = "content-";
    public const int MaxPerRun = 200;

    public static string DocumentId(Guid itemId) => Prefix + itemId.ToString("N");

    public static string VersionOf(Guid itemId, int versionNo) => $"{itemId:N}@{versionNo}";

    public async Task<SearchIndexResult> RunOnceAsync(CancellationToken cancellationToken)
    {
        // Only documents this service put there; other owners use their own prefix.
        var held = (await ai.IndexedDocumentsAsync(cancellationToken)).Where(document => document.DocumentId.StartsWith(Prefix, StringComparison.Ordinal))
            .GroupBy(document => document.DocumentId).ToDictionary(group => group.Key, group => group.Select(document => document.Version).ToHashSet());
        var wanted = await (from item in db.Items.AsNoTracking()
                            join library in db.Libraries.AsNoTracking() on item.LibraryId equals library.Id
                            where item.Type == ContentType.Lesson && item.PublishedVersionNo != null && !item.IsRetired
                                && library.OwnerType == LibraryOwnerType.Platform && library.IsActive
                            orderby item.Id
                            select new { item.Id, item.Title, item.TopicId, VersionNo = item.PublishedVersionNo!.Value }).ToListAsync(cancellationToken);
        int indexed = 0, removed = 0, unchanged = 0, failed = 0;
        foreach (var lesson in wanted)
        {
            var id = DocumentId(lesson.Id);
            var version = VersionOf(lesson.Id, lesson.VersionNo);
            if (held.TryGetValue(id, out var versions) && versions.Count == 1 && versions.Contains(version)) { unchanged++; continue; }
            if (indexed + failed >= MaxPerRun) continue;
            try
            {
                var body = await db.Versions.AsNoTracking().Where(v => v.ContentItemId == lesson.Id && v.VersionNo == lesson.VersionNo).Select(v => v.Body).SingleAsync(cancellationToken);
                await ai.IndexDocumentAsync(id, new AiIndexDocument(version, lesson.TopicId?.ToString(), lesson.Title, SearchText.OfLesson(lesson.Title, JsonNode.Parse(body))), cancellationToken);
                indexed++;
            }
            catch (AiClientException error) when (error.Code is "Ai.WorkerRefused" or "Ai.IndexText")
            {
                // This one page cannot be indexed (for example it has no text of its own); the rest still go.
                logger.LogWarning("Lesson {Item} could not be indexed: {Code}", lesson.Id, error.Code);
                failed++;
            }
        }
        var keep = wanted.Select(lesson => DocumentId(lesson.Id)).ToHashSet();
        foreach (var id in held.Keys.Where(id => !keep.Contains(id)))
        {
            // Unpublished, retired, or moved out of the platform library.
            await ai.RemoveDocumentAsync(id, cancellationToken);
            removed++;
        }
        return new SearchIndexResult(indexed, removed, unchanged, failed);
    }
}

/// <summary>Runs the sync on a timer where Content:SearchIndex:Enabled is true and ai-service is connected.</summary>
public sealed class SearchIndexWorker(IServiceScopeFactory scopes, IConfiguration configuration, ILogger<SearchIndexWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var minutes = Math.Clamp(configuration.GetValue("Content:SearchIndex:IntervalMinutes", 15), 1, 1440);
        await Task.Delay(TimeSpan.FromSeconds(30), stoppingToken).ContinueWith(_ => { }, TaskScheduler.Default);
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                if (scope.ServiceProvider.GetRequiredService<IAiClient>().Enabled)
                {
                    var result = await scope.ServiceProvider.GetRequiredService<SearchIndexSync>().RunOnceAsync(stoppingToken);
                    if (result.Indexed + result.Removed + result.Failed > 0)
                        logger.LogInformation("Search index: {Indexed} indexed, {Removed} removed, {Failed} failed, {Unchanged} unchanged", result.Indexed, result.Removed, result.Failed, result.Unchanged);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { return; }
            catch (AiClientException error)
            {
                // The search worker is off or the GPU server is away: nothing is lost, the next run catches up.
                logger.LogDebug("Search index sync skipped: {Code}", error.Code);
            }
            catch (Exception exception)
            {
                logger.LogError(exception, "Search index sync failed");
            }
            await Task.Delay(TimeSpan.FromMinutes(minutes), stoppingToken).ContinueWith(_ => { }, TaskScheduler.Default);
        }
    }
}
