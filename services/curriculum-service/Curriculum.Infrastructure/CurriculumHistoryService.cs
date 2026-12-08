using System.Text.Json;
using Curriculum.Application;
using EduPlatform.Shared.Kernel.Exceptions;
using Microsoft.EntityFrameworkCore;

namespace Curriculum.Infrastructure;

/// <summary>
/// ADR-003 A4 (09.12.2026): the change history of the curriculum as the panel shows it. Every edit, import and content pack
/// records one change set; this reads them back, newest first, with per-list counts and the changed rows.
/// </summary>
public sealed class CurriculumHistoryService(CurriculumDbContext db) : ICurriculumHistory
{
    public const int MaxRows = 500;

    public async Task<CurriculumChangeSetPage> ListAsync(string? search, string? list, int page, int pageSize, CancellationToken ct)
    {
        page = Math.Max(1, page);
        pageSize = pageSize is < 1 or > 100 ? 25 : pageSize;
        var text = search?.Trim();
        if (text?.Length > 200) throw new BusinessRuleException("Curriculum.Invalid", "Arama en çok 200 karakter olabilir.");
        if (list is not null && CurriculumChangeSql.Lists.All(x => x.Name != list))
            throw new BusinessRuleException("Curriculum.Invalid", "Liste adı geçerli değil.");

        var query = db.ChangeSets.AsNoTracking();
        if (!string.IsNullOrEmpty(text)) query = query.Where(x => EF.Functions.ILike(x.Summary, "%" + EscapeLike(text) + "%"));
        if (list is not null)
        {
            // jsonb containment: an empty array is contained in any array, so this finds change sets that name the list.
            var kept = JsonSerializer.Serialize(new Dictionary<string, object> { ["upserts"] = new Dictionary<string, object[]> { [list] = [] } });
            var removed = JsonSerializer.Serialize(new Dictionary<string, object> { ["deletes"] = new Dictionary<string, object[]> { [list] = [] } });
            query = query.Where(x => EF.Functions.JsonContains(x.Payload, kept) || EF.Functions.JsonContains(x.Payload, removed));
        }
        var total = await query.CountAsync(ct);
        var rows = await query.OrderByDescending(x => x.Sequence).Skip((page - 1) * pageSize).Take(pageSize)
            .Select(x => new { x.Sequence, x.PublishedAt, x.PublishedBy, x.Summary, x.Payload }).ToListAsync(ct);
        return new CurriculumChangeSetPage(rows.Select(x => Summarize(x.Sequence, x.PublishedAt, x.PublishedBy, x.Summary, x.Payload)).ToArray(),
            total, page, pageSize);
    }

    public async Task<CurriculumChangeSetDetail> GetAsync(long sequence, CancellationToken ct)
    {
        var row = await db.ChangeSets.AsNoTracking().Where(x => x.Sequence == sequence)
                      .Select(x => new { x.Sequence, x.PublishedAt, x.PublishedBy, x.Summary, x.Payload }).SingleOrDefaultAsync(ct)
                  ?? throw new KeyNotFoundException("Değişiklik paketi bulunamadı.");
        var summary = Summarize(row.Sequence, row.PublishedAt, row.PublishedBy, row.Summary, row.Payload);
        var rows = new List<CurriculumChangeSetRow>();
        var truncated = false;
        using var document = Parse(row.Payload);
        if (document?.RootElement is { ValueKind: JsonValueKind.Object } root)
        {
            foreach (var (section, action) in new[] { ("upserts", "Upsert"), ("deletes", "Delete") })
            {
                if (!root.TryGetProperty(section, out var lists) || lists.ValueKind != JsonValueKind.Object) continue;
                foreach (var list in lists.EnumerateObject())
                {
                    if (list.Value.ValueKind != JsonValueKind.Array) continue;
                    var keys = CurriculumChangeSql.Lists.SingleOrDefault(x => x.Name == list.Name)?.Keys ?? ["Id"];
                    foreach (var item in list.Value.EnumerateArray())
                    {
                        if (rows.Count == MaxRows) { truncated = true; break; }
                        rows.Add(new CurriculumChangeSetRow(list.Name, action, string.Join('/', keys.Select(k => Text(item, k) ?? "?")),
                            Text(item, "Name") ?? Text(item, "Code"), item.ValueKind == JsonValueKind.Object && item.TryGetProperty("IsActive", out var active)
                                && active.ValueKind is JsonValueKind.True or JsonValueKind.False ? active.GetBoolean() : null));
                    }
                }
            }
        }
        return new CurriculumChangeSetDetail(summary, rows, truncated);
    }

    internal static CurriculumChangeSetSummary Summarize(long sequence, DateTime at, Guid? by, string summary, string payload)
    {
        var upserts = new Dictionary<string, int>(StringComparer.Ordinal);
        var deletes = new Dictionary<string, int>(StringComparer.Ordinal);
        var kind = "other";
        using var document = Parse(payload);
        if (document?.RootElement is { ValueKind: JsonValueKind.Object } root)
        {
            kind = root.TryGetProperty("kind", out var k) && k.ValueKind == JsonValueKind.String ? k.GetString()! : "other";
            Count(root, "upserts", upserts);
            Count(root, "deletes", deletes);
        }
        return new CurriculumChangeSetSummary(sequence, at, by, summary, kind, upserts, deletes);
    }

    private static void Count(JsonElement root, string section, Dictionary<string, int> into)
    {
        if (!root.TryGetProperty(section, out var lists) || lists.ValueKind != JsonValueKind.Object) return;
        foreach (var list in lists.EnumerateObject())
            if (list.Value.ValueKind == JsonValueKind.Array && list.Value.GetArrayLength() > 0) into[list.Name] = list.Value.GetArrayLength();
    }

    private static JsonDocument? Parse(string payload)
    {
        try { return JsonDocument.Parse(payload); }
        catch (JsonException) { return null; }
    }

    private static string? Text(JsonElement item, string property) =>
        item.ValueKind == JsonValueKind.Object && item.TryGetProperty(property, out var value) && value.ValueKind != JsonValueKind.Null
            ? value.ValueKind == JsonValueKind.String ? value.GetString() : value.GetRawText()
            : null;

    private static string EscapeLike(string value) => value.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_");
}
