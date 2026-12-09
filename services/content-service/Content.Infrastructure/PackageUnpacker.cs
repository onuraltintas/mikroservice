using System.IO.Compression;
using System.Text.Json;
using Content.Application;
using Content.Domain;
using EduPlatform.Shared.Kernel.Exceptions;

namespace Content.Infrastructure;

/// <summary>
/// ADR-002 F4: checks a ZIP activity (paths, file types, counts and sizes) and writes its files to object storage under
/// pkg/{assetId}/. Nothing is written when any entry is refused. The archive's own sizes are not trusted: every entry is read
/// and counted while it is copied.
/// </summary>
public static class PackageUnpacker
{
    public sealed record Plan(PackageKind Kind, string Entry, IReadOnlyList<(ZipArchiveEntry Entry, string Path)> Files, string? MainLibrary, string? Title);

    public static Plan Check(ZipArchive zip, string? entryFile = null)
    {
        var files = new List<(ZipArchiveEntry, string)>();
        var refused = new List<string>();
        foreach (var entry in zip.Entries)
        {
            if (entry.FullName.EndsWith('/') || entry.FullName.EndsWith('\\')) continue; // folder
            var path = PackageRules.SafePath(entry.FullName);
            if (path is null) { refused.Add($"{entry.FullName}: geçersiz yol"); continue; }
            if (path.StartsWith("__MACOSX/", StringComparison.Ordinal) || Path.GetFileName(path) is ".DS_Store" or "Thumbs.db") continue;
            // Unix mode bits in the high word: a symbolic link (0xA000) is refused.
            if (((entry.ExternalAttributes >> 16) & 0xF000) == 0xA000) { refused.Add($"{path}: bağlantı dosyası"); continue; }
            if (PackageRules.MediaType(path) is null) { refused.Add($"{path}: bu dosya türüne izin yok"); continue; }
            files.Add((entry, path));
        }
        if (refused.Count > 0)
            throw new BusinessRuleException("Content.PackageRefused", "Paket kabul edilmedi: " + string.Join("; ", refused.Take(10)) + (refused.Count > 10 ? $" (+{refused.Count - 10})" : ""));
        if (files.Count == 0) throw new BusinessRuleException("Content.PackageEmpty", "Paket boş.");
        if (files.Count > PackageRules.MaxFiles) throw new BusinessRuleException("Content.PackageTooBig", $"Pakette en çok {PackageRules.MaxFiles} dosya olabilir.");
        if (files.Sum(f => f.Item1.Length) > PackageRules.UnpackedLimit) throw new BusinessRuleException("Content.PackageTooBig", "Paketin açılmış hâli 1 GB'ı aşıyor.");

        var paths = files.Select(f => f.Item2).ToHashSet(StringComparer.Ordinal);
        if (paths.Contains("h5p.json"))
        {
            using var stream = files.First(f => f.Item2 == "h5p.json").Item1.Open();
            using var json = JsonDocument.Parse(stream);
            var root = json.RootElement;
            var main = root.TryGetProperty("mainLibrary", out var m) ? m.GetString() : null;
            if (string.IsNullOrWhiteSpace(main) || !paths.Contains("content/content.json"))
                throw new BusinessRuleException("Content.PackageH5P", "H5P dosyası eksik: h5p.json'da mainLibrary ve content/content.json olmalı.");
            var title = root.TryGetProperty("title", out var t) ? t.GetString() : null;
            return new Plan(PackageKind.H5P, "h5p.json", files, main, title);
        }
        var entryPath = PackageRules.SafePath(entryFile ?? "index.html") ?? "index.html";
        if (!paths.Contains(entryPath))
            throw new BusinessRuleException("Content.PackageEntry", $"Paketin kökünde {entryPath} yok. HTML5 etkinliği index.html ile açılır; H5P dosyasında h5p.json olmalı.");
        return new Plan(PackageKind.Html5, entryPath, files, null, null);
    }

    public static async Task<ContentPackage> UnpackAsync(string zipPath, Guid assetId, IAssetStorage storage, DateTime now, CancellationToken ct)
    {
        using var zip = ZipFile.OpenRead(zipPath);
        var plan = Check(zip);
        long total = 0;
        foreach (var (entry, path) in plan.Files)
        {
            var temp = Path.GetTempFileName();
            try
            {
                long size = 0;
                await using (var source = entry.Open())
                await using (var target = File.Create(temp))
                {
                    var buffer = new byte[81920]; int read;
                    while ((read = await source.ReadAsync(buffer, ct)) > 0)
                    {
                        size += read; total += read;
                        if (total > PackageRules.UnpackedLimit) throw new BusinessRuleException("Content.PackageTooBig", "Paketin açılmış hâli 1 GB'ı aşıyor.");
                        await target.WriteAsync(buffer.AsMemory(0, read), ct);
                    }
                }
                await using var stored = File.OpenRead(temp);
                await storage.PutAsync(ContentPackage.Folder(assetId) + path, stored, size, PackageRules.MediaType(path)!, ct);
            }
            finally { File.Delete(temp); }
        }
        return ContentPackage.Create(assetId, plan.Kind, plan.Entry, plan.Files.Count, total, plan.MainLibrary, plan.Title, now);
    }
}
