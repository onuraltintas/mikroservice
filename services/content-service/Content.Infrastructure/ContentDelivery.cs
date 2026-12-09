using System.Text.Json;
using System.Text.Json.Nodes;
using Content.Application;
using Content.Domain;
using Content.Domain.Bodies;
using Microsoft.EntityFrameworkCore;

namespace Content.Infrastructure;

public sealed class ContentDelivery(ContentDbContext db, TimeProvider clock) : IContentDelivery
{
    public async Task<DeliveryResponse?> GetAsync(Guid contentId, int versionNo, CancellationToken cancellationToken)
    {
        var row = await Published(contentId, versionNo, cancellationToken);
        if (row is null) return null;
        var body = JsonNode.Parse(row.Value.Body)!;
        if (row.Value.Type == ContentType.Question) ContentPreview.StripAnswers(body);
        return new DeliveryResponse(contentId, versionNo, row.Value.Type, row.Value.Title, JsonSerializer.SerializeToElement(body));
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
