using System.Text.Json;
using System.Text.Json.Nodes;
using Content.Domain;

namespace Content.Application;

/// <param name="Assets">The files the body points at, with the address the studio reads them from.</param>
public sealed record ContentPreviewResponse(Guid ContentItemId, int VersionNo, ContentType Type, string Title, bool WithAnswers, JsonElement Body,
    IReadOnlyList<Guid> Assets);

/// <summary>
/// ADR-002 F1 (09.12.2026): "önizleme" — a version as the student will see it. ADR-002 rule 7: the answer key never goes to
/// the student's device, so the student view drops every answer field of every part and the worked solution; the author's
/// view keeps them.
/// </summary>
public static class ContentPreview
{
    /// <summary>Answer fields of interactions and gaps (question/1).</summary>
    public static readonly IReadOnlySet<string> AnswerFields = new HashSet<string>(StringComparer.Ordinal)
    {
        "correct", "accepted", "answer", "answers", "tolerance", "expected", "solutionValue", "scoring"
    };

    public static ContentPreviewResponse For(ContentItem item, ContentVersion version, bool withAnswers)
    {
        var body = JsonNode.Parse(version.Body)!;
        if (!withAnswers && item.Type == ContentType.Question) StripAnswers(body);
        var assets = new HashSet<Guid>();
        CollectAssets(body, assets);
        return new ContentPreviewResponse(item.Id, version.VersionNo, item.Type, item.Title, withAnswers,
            JsonSerializer.SerializeToElement(body), assets.ToArray());
    }

    public static void StripAnswers(JsonNode body)
    {
        if (body is not JsonObject root) return;
        root.Remove("solution");
        if (root["parts"] is JsonArray parts)
            foreach (var part in parts) Strip(part);
    }

    private static void Strip(JsonNode? node)
    {
        switch (node)
        {
            case JsonObject obj:
                foreach (var key in obj.Select(x => x.Key).Where(AnswerFields.Contains).ToArray()) obj.Remove(key);
                foreach (var (_, child) in obj.ToArray()) Strip(child);
                break;
            case JsonArray array:
                foreach (var child in array) Strip(child);
                break;
        }
    }

    private static void CollectAssets(JsonNode? node, HashSet<Guid> into)
    {
        switch (node)
        {
            case JsonObject obj:
                foreach (var (key, child) in obj)
                    if (key == "assetId" && child is JsonValue value && value.TryGetValue<string>(out var text) && Guid.TryParse(text, out var id)) into.Add(id);
                    else CollectAssets(child, into);
                break;
            case JsonArray array:
                foreach (var child in array) CollectAssets(child, into);
                break;
        }
    }
}
