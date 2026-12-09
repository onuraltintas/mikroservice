using EduPlatform.Shared.Kernel.Exceptions;

namespace Content.Domain;

/// <summary>
/// ADR-002 F1 (09.12.2026): an uploaded file a body points at (<c>attrs.assetId</c>): images now, audio and PDF later. The
/// bytes live in object storage (MinIO, S3-compatible) under their SHA-256, never in the database; the same file uploaded
/// twice to a library is one asset. An asset never changes: a corrected image is a new asset.
/// </summary>
public sealed class ContentAsset
{
    public const int MaxNameLength = 200;

    private ContentAsset() { }

    public Guid Id { get; private set; } = Guid.NewGuid();
    public Guid LibraryId { get; private set; }
    public string Sha256 { get; private set; } = string.Empty;
    public string MediaType { get; private set; } = string.Empty;
    public long SizeBytes { get; private set; }
    public int? Width { get; private set; }
    public int? Height { get; private set; }
    public string OriginalName { get; private set; } = string.Empty;
    public Guid CreatedBy { get; private set; }
    public DateTime CreatedAt { get; private set; }

    /// <summary>Object-storage key: content-addressed, two-character fan-out.</summary>
    public string StorageKey => $"{Sha256[..2]}/{Sha256}";

    public static ContentAsset Create(Guid libraryId, string sha256, string mediaType, long sizeBytes, int? width, int? height,
        string? originalName, Guid createdBy, DateTime now)
    {
        if (libraryId == Guid.Empty) throw Invalid("Kütüphane seçilmemiş.");
        if (sha256.Length != 64 || !sha256.All(Uri.IsHexDigit) || sha256 != sha256.ToLowerInvariant()) throw Invalid("Dosya özeti geçersiz.");
        if (!ContentAssetRules.Limits.TryGetValue(mediaType, out var limit)) throw Invalid("Bu dosya türü yüklenemez.");
        if (sizeBytes < 1 || sizeBytes > limit) throw Invalid($"Dosya en çok {limit / 1024 / 1024} MB olabilir.");
        if (width is < 1 or > 20_000 || height is < 1 or > 20_000) throw Invalid("Görsel boyutu geçersiz.");
        var name = Path.GetFileName((originalName ?? "").Trim());
        if (name.Length > MaxNameLength) name = name[..MaxNameLength];
        return new ContentAsset
        {
            LibraryId = libraryId, Sha256 = sha256, MediaType = mediaType, SizeBytes = sizeBytes, Width = width, Height = height,
            OriginalName = name.Length == 0 ? "dosya" : name, CreatedBy = createdBy, CreatedAt = now
        };
    }

    private static BusinessRuleException Invalid(string message) => new("Content.AssetInvalid", message);
}

/// <summary>
/// What may be uploaded and how big (onaylanan varsayılanlar, 07.12.2026: görsel 10 MB, ses 200 MB, PDF 50 MB, video 4 GB).
/// F3 (09.12.2026): MP4 video (turned into HLS by the content worker), M4A audio and WebVTT captions.
/// </summary>
public static class ContentAssetRules
{
    public const long ImageLimit = 10L * 1024 * 1024;
    public const long AudioLimit = 200L * 1024 * 1024;
    public const long PdfLimit = 50L * 1024 * 1024;
    public const long VideoLimit = 4L * 1024 * 1024 * 1024;
    public const long CaptionLimit = 2L * 1024 * 1024;

    public static readonly IReadOnlyDictionary<string, long> Limits = new Dictionary<string, long>(StringComparer.Ordinal)
    {
        ["image/png"] = ImageLimit, ["image/jpeg"] = ImageLimit, ["image/gif"] = ImageLimit, ["image/webp"] = ImageLimit,
        ["audio/mpeg"] = AudioLimit, ["audio/mp4"] = AudioLimit, ["application/pdf"] = PdfLimit, ["video/mp4"] = VideoLimit,
        ["text/vtt"] = CaptionLimit, ["application/zip"] = PackageRules.ZipLimit
    };

    public static bool IsPackage(string mediaType) => mediaType == "application/zip";

    public static bool IsVideo(string mediaType) => mediaType == "video/mp4";

    /// <summary>
    /// The type from the file's first bytes, never from its name or the browser's claim. SVG is refused (scripts inside an
    /// image); a vector drawing is drawn with the graph tools instead.
    /// </summary>
    public static (string MediaType, int? Width, int? Height)? Sniff(ReadOnlySpan<byte> head)
    {
        if (head.Length >= 24 && head[..8].SequenceEqual(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }))
            return ("image/png", BigEndian(head[16..20]), BigEndian(head[20..24]));
        if (head.Length >= 3 && head[0] == 0xFF && head[1] == 0xD8 && head[2] == 0xFF)
        {
            var size = JpegSize(head);
            return ("image/jpeg", size?.W, size?.H);
        }
        if (head.Length >= 10 && (head[..6].SequenceEqual("GIF87a"u8) || head[..6].SequenceEqual("GIF89a"u8)))
            return ("image/gif", head[6] | head[7] << 8, head[8] | head[9] << 8);
        if (head.Length >= 16 && head[..4].SequenceEqual("RIFF"u8) && head[8..12].SequenceEqual("WEBP"u8)) return ("image/webp", null, null);
        if (head.Length >= 5 && head[..5].SequenceEqual("%PDF-"u8)) return ("application/pdf", null, null);
        // ADR-002 F4: ZIP (HTML5 and H5P packages); unpacked and checked before it is kept.
        if (head.Length >= 4 && head[..4].SequenceEqual(new byte[] { 0x50, 0x4B, 0x03, 0x04 })) return ("application/zip", null, null);
        // ISO base media (MP4): a "ftyp" box first; the M4A brand is audio, every other brand video.
        if (head.Length >= 12 && head[4..8].SequenceEqual("ftyp"u8))
            return (head[8..12].SequenceEqual("M4A "u8) || head[8..12].SequenceEqual("M4B "u8) ? "audio/mp4" : "video/mp4", null, null);
        var text = head.Length >= 3 && head[..3].SequenceEqual(new byte[] { 0xEF, 0xBB, 0xBF }) ? head[3..] : head;
        if (text.Length >= 6 && text[..6].SequenceEqual("WEBVTT"u8) && (text.Length == 6 || text[6] is (byte)'\n' or (byte)'\r' or (byte)' ' or (byte)'\t'))
            return ("text/vtt", null, null);
        if (head.Length >= 3 && (head[..3].SequenceEqual("ID3"u8) || head[0] == 0xFF && (head[1] & 0xE0) == 0xE0)) return ("audio/mpeg", null, null);
        return null;
    }

    private static int BigEndian(ReadOnlySpan<byte> b) => b[0] << 24 | b[1] << 16 | b[2] << 8 | b[3];

    /// <summary>The first start-of-frame marker of a JPEG within the bytes read.</summary>
    private static (int W, int H)? JpegSize(ReadOnlySpan<byte> data)
    {
        var i = 2;
        while (i + 9 < data.Length)
        {
            if (data[i] != 0xFF) { i++; continue; }
            var marker = data[i + 1];
            if (marker is >= 0xC0 and <= 0xCF and not 0xC4 and not 0xC8 and not 0xCC)
                return (data[i + 7] << 8 | data[i + 8], data[i + 5] << 8 | data[i + 6]);
            i += 2 + (data[i + 2] << 8 | data[i + 3]);
        }
        return null;
    }
}
