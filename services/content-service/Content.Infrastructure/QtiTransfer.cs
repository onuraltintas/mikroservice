using System.Text.Json;
using System.Text.Json.Nodes;
using Content.Application;
using Content.Domain;
using Content.Domain.Bodies;
using EduPlatform.Shared.Kernel.Exceptions;
using Microsoft.EntityFrameworkCore;

namespace Content.Infrastructure;

public sealed class QtiTransfer(ContentDbContext db, IAssetStorage storage, IContentItems items) : IQtiTransfer
{
    public const int MaxBytes = 20 * 1024 * 1024;

    public async Task<(byte[] Zip, string FileName)?> ExportAsync(Guid id, int? versionNo, CancellationToken ct)
    {
        var item = await db.Items.AsNoTracking().Include(x => x.Versions).AsSplitQuery().FirstOrDefaultAsync(x => x.Id == id, ct);
        if (item is null || item.Type != ContentType.Question) return null;
        var version = versionNo is { } n ? item.Versions.FirstOrDefault(v => v.VersionNo == n) : item.PublishedVersion ?? item.OpenVersion ?? item.Versions.MaxBy(v => v.VersionNo);
        if (version is null) return null;
        var body = JsonNode.Parse(version.Body)!;

        var assetIds = new HashSet<Guid>();
        Collect(body, assetIds);
        var assets = await db.Assets.AsNoTracking().Where(a => assetIds.Contains(a.Id)).ToListAsync(ct);
        var names = assets.ToDictionary(a => a.Id, a => $"assets/{a.Id:N}{Extension(a.MediaType)}");
        var identifier = $"eduivme-{id:N}-v{version.VersionNo}";
        var xml = Qti.Item(identifier, item.Title, body, assetId => names.GetValueOrDefault(assetId) ?? $"assets/{assetId:N}");
        var files = new Dictionary<string, byte[]>();
        foreach (var asset in assets)
        {
            await using var stream = await storage.OpenAsync(asset.StorageKey, ct);
            if (stream is null) continue;
            using var memory = new MemoryStream();
            await stream.CopyToAsync(memory, ct);
            files[names[asset.Id]] = memory.ToArray();
        }
        return (Qti.Package(identifier, xml, files), $"{identifier}.zip");
    }

    public async Task<QtiImportResult> ImportAsync(QuestionImportPlacement placement, Stream file, Guid by, CancellationToken ct)
    {
        using var copy = new MemoryStream();
        await file.CopyToAsync(copy, ct);
        if (copy.Length is 0 or > MaxBytes) throw new BusinessRuleException("Content.QtiFile", "Dosya boş ya da 20 MB'den büyük.");
        var read = Qti.Read(copy.ToArray());
        var skipped = read.Where(r => r.Body is null).Select(r => new QtiSkipped(r.Title, r.Problem!)).ToList();
        var classification = (ContentClassification.Empty with
        {
            ExamCodes = (placement.ExamCodes ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries),
            Grade = placement.Grade, LessonId = placement.LessonId, UnitId = placement.UnitId, TopicId = placement.TopicId
        }).Normalize();
        var created = new List<Guid>();
        foreach (var item in read.Where(r => r.Body is not null))
        {
            var structure = QuestionBody.Check(item.Body).Items.Where(i => i.Level == BodyIssueLevel.Structure).Select(i => i.Message).ToArray();
            if (structure.Length > 0) { skipped.Add(new QtiSkipped(item.Title, string.Join(" ", structure))); continue; }
            var request = new CreateContentItemRequest(placement.LibraryId, ContentType.Question, item.Title.Length > 0 ? item.Title : "QTI sorusu",
                QuestionBody.SchemaVersion, JsonSerializer.SerializeToElement(item.Body), classification);
            created.Add((await items.CreateAsync(request, by, ct)).Id);
        }
        return new QtiImportResult(created.Count, created, skipped);
    }

    private static void Collect(JsonNode? node, HashSet<Guid> into)
    {
        switch (node)
        {
            case JsonObject obj:
                foreach (var (key, value) in obj)
                    if (key == "assetId" && value is JsonValue v && v.TryGetValue<string>(out var s) && Guid.TryParse(s, out var id)) into.Add(id);
                    else Collect(value, into);
                break;
            case JsonArray array: foreach (var child in array) Collect(child, into); break;
        }
    }

    private static string Extension(string mediaType) => mediaType switch
    {
        "image/png" => ".png", "image/jpeg" => ".jpg", "image/gif" => ".gif", "image/webp" => ".webp", "audio/mpeg" => ".mp3", _ => ""
    };
}
