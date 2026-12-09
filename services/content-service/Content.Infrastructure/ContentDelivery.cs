using System.Text.Json;
using System.Text.Json.Nodes;
using Content.Application;
using Content.Domain;
using Content.Domain.Bodies;
using Microsoft.EntityFrameworkCore;

namespace Content.Infrastructure;

public sealed class ContentDelivery(ContentDbContext db, TimeProvider clock, SandboxOptions sandbox, SandboxTokens sandboxTokens,
    MediaTokens mediaTokens) : IContentDelivery
{
    /// <summary>The most topics one summary may ask about.</summary>
    public const int MaxSummaryTopics = 2_000;

    public async Task<IReadOnlyList<TopicItemResponse>> ListTopicAsync(Guid topicId, CancellationToken cancellationToken)
    {
        var items = await PlatformPublished().Where(item => item.TopicId == topicId)
            .OrderBy(item => item.Type).ThenBy(item => item.Title).ToListAsync(cancellationToken);
        return items.Select(item => new TopicItemResponse(item.Id, item.PublishedVersionNo!.Value, item.Type, item.Title,
            item.Classification.Purpose, item.Difficulty, item.Classification.EstimatedSeconds, item.PrimaryOutcomeId,
            item.UpdatedAt ?? item.CreatedAt)).ToArray();
    }

    public const int MaxTeachers = 50;

    public async Task<IReadOnlyList<TeacherTopicItemResponse>> ListTeacherTopicAsync(Guid topicId, IReadOnlyCollection<Guid> teacherIds,
        CancellationToken cancellationToken)
    {
        var ids = teacherIds.Where(id => id != Guid.Empty).Distinct().Take(MaxTeachers).ToArray();
        if (ids.Length == 0) return [];
        var rows = await (from item in db.Items.AsNoTracking()
                          join library in db.Libraries.AsNoTracking() on item.LibraryId equals library.Id
                          where library.OwnerType == LibraryOwnerType.Teacher && library.IsActive && library.ClosedAt == null
                              && library.OwnerUserId != null && ids.Contains(library.OwnerUserId.Value)
                              && !item.IsRetired && item.PublishedVersionNo != null && item.TopicId == topicId
                          orderby item.Title
                          select new { item, Teacher = library.OwnerUserId!.Value }).ToListAsync(cancellationToken);
        return rows.Select(row => new TeacherTopicItemResponse(row.item.Id, row.item.PublishedVersionNo!.Value, row.item.Type, row.item.Title,
            row.Teacher, row.item.UpdatedAt ?? row.item.CreatedAt)).ToArray();
    }

    public const int MaxOutcomeItems = 500;

    public async Task<IReadOnlyList<ContentOutcomeResponse>> OutcomesAsync(IReadOnlyCollection<Guid> contentIds, CancellationToken cancellationToken)
    {
        var ids = contentIds.Where(id => id != Guid.Empty).Distinct().Take(MaxOutcomeItems).ToArray();
        if (ids.Length == 0) return [];
        var rows = await db.Items.AsNoTracking().Where(item => ids.Contains(item.Id)).ToListAsync(cancellationToken);
        return rows.Select(item => new ContentOutcomeResponse(item.Id, item.TopicId, item.PrimaryOutcomeId, item.Difficulty)).ToArray();
    }

    public async Task<IReadOnlyList<TopicSummaryResponse>> SummarizeTopicsAsync(IReadOnlyCollection<Guid> topicIds, CancellationToken cancellationToken)
    {
        var ids = topicIds.Where(id => id != Guid.Empty).Distinct().Take(MaxSummaryTopics).ToArray();
        if (ids.Length == 0) return [];
        var rows = await PlatformPublished().Where(item => item.TopicId != null && ids.Contains(item.TopicId.Value))
            .GroupBy(item => new { TopicId = item.TopicId!.Value, item.Type })
            .Select(group => new { group.Key.TopicId, group.Key.Type, Count = group.Count() })
            .ToListAsync(cancellationToken);
        return rows.GroupBy(row => row.TopicId)
            .Select(group => new TopicSummaryResponse(group.Key, group.ToDictionary(row => row.Type, row => row.Count)))
            .ToArray();
    }

    public async Task<DeliveryMediaResponse?> MediaAsync(Guid contentId, int versionNo, CancellationToken cancellationToken)
    {
        var row = await Published(contentId, versionNo, cancellationToken);
        if (row is null) return null;
        var ids = AssetIds(JsonNode.Parse(row.Value.Body)).ToArray();
        if (ids.Length == 0) return new DeliveryMediaResponse(contentId, versionNo, []);
        var assets = await db.Assets.AsNoTracking().Where(asset => ids.Contains(asset.Id))
            .Select(asset => new { asset.Id, asset.MediaType }).ToListAsync(cancellationToken);
        var packages = await db.Packages.AsNoTracking().Where(package => ids.Contains(package.AssetId)).ToDictionaryAsync(package => package.AssetId, cancellationToken);
        var videos = await db.MediaJobs.AsNoTracking().Where(job => ids.Contains(job.AssetId) && job.Status == MediaJobStatus.Done)
            .Select(job => job.AssetId).ToListAsync(cancellationToken);
        var mediaBase = sandbox.ResolvedMediaBaseUrl;
        var links = new List<MediaLinkResponse>();
        foreach (var asset in assets)
        {
            if (packages.TryGetValue(asset.Id, out var package))
            {
                var (token, expires) = sandboxTokens.Issue(asset.Id);
                var entry = package.Kind == PackageKind.H5P ? "__player.html" : package.EntryFile;
                links.Add(new(asset.Id, "sandbox", $"{sandbox.BaseUrl.TrimEnd('/')}/{token}/{entry}", asset.MediaType, expires));
            }
            else
            {
                var (token, expires) = mediaTokens.Issue(asset.Id);
                links.Add(videos.Contains(asset.Id)
                    ? new(asset.Id, "hls", $"{mediaBase}/{token}/hls/master.m3u8", "application/vnd.apple.mpegurl", expires)
                    : new(asset.Id, "file", $"{mediaBase}/{token}/file", asset.MediaType, expires));
            }
        }
        return new DeliveryMediaResponse(contentId, versionNo, links.OrderBy(link => Array.IndexOf(ids, link.AssetId)).ToArray());
    }

    /// <summary>Every "assetId" a body points at, in the order they appear.</summary>
    public static IEnumerable<Guid> AssetIds(JsonNode? node)
    {
        var seen = new HashSet<Guid>();
        var stack = new Stack<JsonNode?>();
        stack.Push(node);
        var found = new List<Guid>();
        while (stack.Count > 0)
        {
            switch (stack.Pop())
            {
                case JsonObject obj:
                    foreach (var (key, value) in obj.Reverse())
                    {
                        if (key == "assetId" && value is JsonValue text && text.TryGetValue<string>(out var raw)
                            && Guid.TryParse(raw, out var id) && id != Guid.Empty && seen.Add(id))
                            found.Add(id);
                        else stack.Push(value);
                    }
                    break;
                case JsonArray array:
                    for (var i = array.Count - 1; i >= 0; i--) stack.Push(array[i]);
                    break;
            }
        }
        return found;
    }

    private IQueryable<ContentItem> PlatformPublished() =>
        from item in db.Items.AsNoTracking()
        join library in db.Libraries.AsNoTracking() on item.LibraryId equals library.Id
        where library.OwnerType == LibraryOwnerType.Platform && library.IsActive && !item.IsRetired && item.PublishedVersionNo != null
        select item;

    public async Task<DeliveryResponse?> GetAsync(Guid contentId, int versionNo, CancellationToken cancellationToken)
    {
        var row = await Published(contentId, versionNo, cancellationToken);
        if (row is null) return null;
        var body = JsonNode.Parse(row.Value.Body)!;
        if (row.Value.Type == ContentType.Question) ContentPreview.StripAnswers(body);
        return new DeliveryResponse(contentId, versionNo, row.Value.Type, row.Value.Title, JsonSerializer.SerializeToElement(body));
    }

    public async Task<DeliveryResponse?> SolutionAsync(Guid contentId, int versionNo, CancellationToken cancellationToken)
    {
        var row = await Published(contentId, versionNo, cancellationToken);
        if (row is null || row.Value.Type != ContentType.Question) return null;
        return new DeliveryResponse(contentId, versionNo, row.Value.Type, row.Value.Title, JsonSerializer.SerializeToElement(JsonNode.Parse(row.Value.Body)));
    }

    public async Task<ScoreResponse?> ScoreAsync(ScoreRequest request, CancellationToken cancellationToken)
    {
        var row = await Published(request.ContentId, request.VersionNo, cancellationToken);
        if (row is null || row.Value.Type != ContentType.Question) return null;
        var body = JsonNode.Parse(row.Value.Body);
        var response = JsonNode.Parse(request.Response.GetRawText());
        var score = QuestionScoring.Score(body, response);
        if (request.Record)
        {
            await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
            // One row per version, updated under its row lock so concurrent answers all count.
            var stat = await db.ItemStatistics.FromSqlInterpolated($"""
                SELECT * FROM content.item_statistics WHERE "ContentItemId" = {request.ContentId} AND "VersionNo" = {request.VersionNo} FOR UPDATE
                """).FirstOrDefaultAsync(cancellationToken);
            if (stat is null)
            {
                await db.Database.ExecuteSqlInterpolatedAsync($$"""
                    INSERT INTO content.item_statistics ("ContentItemId", "VersionNo", "Attempts", "ScoreSum", "MaxSum", "CorrectCount", "ManualCount", "TimeMsSum", "TimedCount", "ChoiceCounts", "UpdatedAt")
                    VALUES ({{request.ContentId}}, {{request.VersionNo}}, 0, 0, 0, 0, 0, 0, 0, '{}'::jsonb, {{clock.GetUtcNow().UtcDateTime}}) ON CONFLICT DO NOTHING
                    """, cancellationToken);
                stat = await db.ItemStatistics.FromSqlInterpolated($"""
                    SELECT * FROM content.item_statistics WHERE "ContentItemId" = {request.ContentId} AND "VersionNo" = {request.VersionNo} FOR UPDATE
                    """).FirstAsync(cancellationToken);
            }
            stat.Record(score.Score, score.Max, score.Parts.All(p => p.Correct == true), score.NeedsManual, request.DurationMs, Choices(response), clock.GetUtcNow().UtcDateTime);
            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }
        return new ScoreResponse(request.ContentId, request.VersionNo, score.Score, score.Max, score.NeedsManual, score.Parts);
    }

    public async Task<IReadOnlyList<ItemStatisticResponse>> StatisticsAsync(Guid contentId, CancellationToken cancellationToken) =>
        (await db.ItemStatistics.AsNoTracking().Where(s => s.ContentItemId == contentId).OrderByDescending(s => s.VersionNo).ToListAsync(cancellationToken))
        .Select(s => new ItemStatisticResponse(s.VersionNo, s.Attempts, s.Difficulty, s.CorrectCount, s.ManualCount, s.MeanSeconds,
            JsonSerializer.Deserialize<Dictionary<string, int>>(s.ChoiceCounts) ?? [], s.UpdatedAt)).ToArray();

    /// <summary>The choices picked in a response (single: the id; multiple: the ids), "partId:choice".</summary>
    private static IEnumerable<string> Choices(JsonNode? response)
    {
        if (response?["parts"] is not JsonObject parts) yield break;
        foreach (var (part, answer) in parts)
        {
            if (answer is JsonValue value && value.TryGetValue<string>(out var single) && single.Length <= 20) yield return $"{part}:{single}";
            else if (answer is JsonArray list)
                foreach (var item in list.OfType<JsonValue>()) if (item.TryGetValue<string>(out var id) && id.Length <= 20) yield return $"{part}:{id}";
        }
    }

    private async Task<(ContentType Type, string Title, string Body)?> Published(Guid contentId, int versionNo, CancellationToken cancellationToken)
    {
        var row = await (from version in db.Versions.AsNoTracking()
                         join item in db.Items.AsNoTracking() on version.ContentItemId equals item.Id
                         where version.ContentItemId == contentId && version.VersionNo == versionNo && version.Status == ContentStatus.Published && !item.IsRetired
                         select new { item.Type, item.Title, version.Body }).FirstOrDefaultAsync(cancellationToken);
        return row is null ? null : (row.Type, row.Title, row.Body);
    }
}
