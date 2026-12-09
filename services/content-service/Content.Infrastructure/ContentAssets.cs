using System.Security.Cryptography;
using Content.Application;
using Content.Domain;
using EduPlatform.Shared.Kernel.Exceptions;
using Microsoft.EntityFrameworkCore;

namespace Content.Infrastructure;

/// <summary>
/// ADR-002 F1 (09.12.2026): uploads. The file is read once into a temporary file while its SHA-256 is computed and its type
/// is taken from its first bytes; then it goes to object storage under its hash and one row records it.
/// </summary>
public sealed class ContentAssets(ContentDbContext db, IAssetStorage storage, TimeProvider clock) : IContentAssets
{
    public const int MaxPageSize = 100;
    private const int HeadLength = 64 * 1024;

    public async Task<(AssetResponse Asset, bool Created)> UploadAsync(Guid libraryId, string? fileName, Stream content, long length, Guid by,
        CancellationToken ct)
    {
        if (!await db.Libraries.AnyAsync(x => x.Id == libraryId && x.IsActive, ct))
            throw new BusinessRuleException("Content.LibraryNotFound", "Kütüphane bulunamadı ya da kapalı.");
        var largest = ContentAssetRules.Limits.Values.Max();
        if (length < 1 || length > largest) throw new BusinessRuleException("Content.AssetInvalid", "Dosya boş ya da çok büyük.");

        var temp = Path.GetTempFileName();
        try
        {
            byte[] head; string sha; long size;
            await using (var file = new FileStream(temp, FileMode.Create, FileAccess.ReadWrite, FileShare.None, 81920, FileOptions.Asynchronous))
            {
                using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                var buffer = new byte[81920];
                var first = new MemoryStream();
                size = 0;
                int read;
                while ((read = await content.ReadAsync(buffer, ct)) > 0)
                {
                    size += read;
                    if (size > largest) throw new BusinessRuleException("Content.AssetInvalid", "Dosya çok büyük.");
                    hash.AppendData(buffer, 0, read);
                    if (first.Length < HeadLength) first.Write(buffer, 0, (int)Math.Min(read, HeadLength - first.Length));
                    await file.WriteAsync(buffer.AsMemory(0, read), ct);
                }
                head = first.ToArray();
                sha = Convert.ToHexString(hash.GetHashAndReset()).ToLowerInvariant();
            }

            var sniffed = ContentAssetRules.Sniff(head)
                ?? throw new BusinessRuleException("Content.AssetType", "Yalnız PNG, JPEG, GIF, WebP görsel, MP3/M4A ses, MP4 video, WebVTT altyazı, PDF ve ZIP etkinlik paketi (HTML5, H5P) yüklenebilir.");
            var existing = await db.Assets.AsNoTracking().FirstOrDefaultAsync(x => x.LibraryId == libraryId && x.Sha256 == sha, ct);
            if (existing is not null) return (AssetResponse.From(existing), false);

            var asset = ContentAsset.Create(libraryId, sha, sniffed.MediaType, size, sniffed.Width, sniffed.Height, fileName, by,
                clock.GetUtcNow().UtcDateTime);
            // ADR-002 F4: a ZIP is an activity package: checked and unpacked first, refused as a whole if anything is wrong.
            ContentPackage? package = null;
            if (ContentAssetRules.IsPackage(asset.MediaType))
                package = await PackageUnpacker.UnpackAsync(temp, asset.Id, storage, clock.GetUtcNow().UtcDateTime, ct);
            if (!await storage.ExistsAsync(asset.StorageKey, ct))
            {
                await using var stored = File.OpenRead(temp);
                await storage.PutAsync(asset.StorageKey, stored, size, asset.MediaType, ct);
            }
            db.Assets.Add(asset);
            // ADR-002 F3: a video goes to the content worker for HLS.
            if (ContentAssetRules.IsVideo(asset.MediaType)) db.MediaJobs.Add(MediaJob.ForVideo(asset.Id, clock.GetUtcNow().UtcDateTime));
            if (package is not null) db.Packages.Add(package);
            try { await db.SaveChangesAsync(ct); }
            catch (DbUpdateException)
            {
                // The same file arrived twice at once: the other upload's row stands.
                db.ChangeTracker.Clear();
                var other = await db.Assets.AsNoTracking().FirstOrDefaultAsync(x => x.LibraryId == libraryId && x.Sha256 == sha, ct);
                if (other is null) throw;
                return (AssetResponse.From(other), false);
            }
            return (AssetResponse.From(asset), true);
        }
        finally
        {
            File.Delete(temp);
        }
    }

    public async Task<AssetResponse?> GetAsync(Guid id, CancellationToken ct) =>
        await db.Assets.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct) is { } asset ? AssetResponse.From(asset) : null;

    public async Task<AssetPage> ListAsync(Guid? libraryId, string? mediaType, int page, int pageSize, CancellationToken ct)
    {
        page = Math.Max(1, page);
        pageSize = Math.Clamp(pageSize, 1, MaxPageSize);
        var query = db.Assets.AsNoTracking();
        if (libraryId is { } library) query = query.Where(x => x.LibraryId == library);
        if (!string.IsNullOrWhiteSpace(mediaType))
            query = mediaType.EndsWith("/*", StringComparison.Ordinal)
                ? query.Where(x => x.MediaType.StartsWith(mediaType.Substring(0, mediaType.Length - 1)))
                : query.Where(x => x.MediaType == mediaType);
        var total = await query.CountAsync(ct);
        var items = await query.OrderByDescending(x => x.CreatedAt).ThenBy(x => x.Id).Skip((page - 1) * pageSize).Take(pageSize).ToListAsync(ct);
        return new AssetPage(items.Select(AssetResponse.From).ToArray(), total, page, pageSize);
    }

    public async Task<(ContentAsset Asset, Stream Content)?> OpenAsync(Guid id, CancellationToken ct)
    {
        var asset = await db.Assets.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct);
        if (asset is null) return null;
        var content = await storage.OpenAsync(asset.StorageKey, ct);
        return content is null ? null : (asset, content);
    }

    public async Task<IReadOnlyList<Guid>> MissingAsync(Guid libraryId, IReadOnlyCollection<Guid> ids, CancellationToken ct)
    {
        if (ids.Count == 0) return [];
        var known = await db.Assets.AsNoTracking().Where(x => x.LibraryId == libraryId && ids.Contains(x.Id)).Select(x => x.Id).ToListAsync(ct);
        return ids.Except(known).ToArray();
    }
}
