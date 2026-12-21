using System.Text.Json;
using SiteManagement.API.Security;

namespace SiteManagement.API;

/// <summary>
/// 21.12.2026: the legislation (mevzuat) page. Law texts are embedded JSON files (Content/legislation), taken from
/// mevzuat.gov.tr; a changed law only needs a new file, not a new app. The list is per site so a site's own
/// management plan (yönetim planı) can join it later.
/// </summary>
public static class LegislationEndpoints
{
    public sealed record LegislationSummary(string Id, string Kind, string Title, string? Number, string RetrievedAt, int ArticleCount);

    private sealed record Document(LegislationSummary Summary, byte[] Json);

    private const string Prefix = "legislation.";

    private static readonly Lazy<IReadOnlyDictionary<string, Document>> Documents = new(() =>
    {
        var assembly = typeof(LegislationEndpoints).Assembly;
        var docs = new Dictionary<string, Document>(StringComparer.Ordinal);
        foreach (var name in assembly.GetManifestResourceNames().Where(n => n.StartsWith(Prefix, StringComparison.Ordinal)).Order())
        {
            using var stream = assembly.GetManifestResourceStream(name)!;
            using var buffer = new MemoryStream();
            stream.CopyTo(buffer);
            var bytes = buffer.ToArray();
            using var json = JsonDocument.Parse(bytes);
            var root = json.RootElement;
            var articles = root.GetProperty("sections").EnumerateArray().Sum(s => s.GetProperty("articles").GetArrayLength());
            var summary = new LegislationSummary(root.GetProperty("id").GetString()!, root.GetProperty("kind").GetString()!,
                root.GetProperty("title").GetString()!, root.TryGetProperty("number", out var n) ? n.GetString() : null,
                root.GetProperty("retrievedAt").GetString()!, articles);
            docs.Add(summary.Id, new Document(summary, bytes));
        }
        return docs;
    });

    public static void MapLegislationEndpoints(this WebApplication app)
    {
        var members = app.MapGroup("/api/site-management/v1/properties/{propertyId:guid}/legislation")
            .RequireAuthorization("SiteManagement")
            .RequirePropertyRoles(PropertyRoleSets.AnyMember);

        members.MapGet("", (Guid propertyId) => Results.Ok(Documents.Value.Values.Select(d => d.Summary)));
        members.MapGet("/{documentId}", (Guid propertyId, string documentId, HttpContext http) =>
        {
            if (!Documents.Value.TryGetValue(documentId, out var doc)) return Results.NotFound();
            // The text changes only with a release; clients may keep it for a day.
            http.Response.Headers.CacheControl = "private, max-age=86400";
            return Results.Bytes(doc.Json, "application/json; charset=utf-8");
        });
    }
}
