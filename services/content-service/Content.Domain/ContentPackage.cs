namespace Content.Domain;

public enum PackageKind
{
    Html5,
    H5P
}

/// <summary>
/// ADR-002 F4 (09.12.2026): an uploaded ZIP activity, unpacked once into object storage under <c>pkg/{assetId}/</c> and played
/// only from the sandbox origin. An H5P file (h5p.json at the root) is played with the H5P standalone player; any other package
/// needs an index.html (or the entry the author names).
/// </summary>
public sealed class ContentPackage
{
    private ContentPackage() { }

    public Guid AssetId { get; private set; }
    public PackageKind Kind { get; private set; }
    public string EntryFile { get; private set; } = "index.html";
    public int FileCount { get; private set; }
    public long TotalBytes { get; private set; }
    /// <summary>H5P: the main library (e.g. H5P.InteractiveVideo 1.26) and the title from h5p.json.</summary>
    public string? MainLibrary { get; private set; }
    public string? Title { get; private set; }
    public DateTime CreatedAt { get; private set; }

    public static string Folder(Guid assetId) => $"pkg/{assetId:N}/";

    public static ContentPackage Create(Guid assetId, PackageKind kind, string entryFile, int fileCount, long totalBytes, string? mainLibrary,
        string? title, DateTime now) => new()
    {
        AssetId = assetId, Kind = kind, EntryFile = entryFile, FileCount = fileCount, TotalBytes = totalBytes,
        MainLibrary = mainLibrary?.Length > 100 ? mainLibrary[..100] : mainLibrary, Title = title?.Length > 200 ? title[..200] : title, CreatedAt = now
    };
}

/// <summary>What a package may hold. Anything outside the list (server scripts, executables) refuses the whole package.</summary>
public static class PackageRules
{
    public const long ZipLimit = 200L * 1024 * 1024;
    public const long UnpackedLimit = 1024L * 1024 * 1024;
    public const int MaxFiles = 5000;
    public const int MaxPathLength = 300;

    public static readonly IReadOnlyDictionary<string, string> Types = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        [".html"] = "text/html", [".htm"] = "text/html", [".js"] = "text/javascript", [".mjs"] = "text/javascript", [".css"] = "text/css",
        [".json"] = "application/json", [".txt"] = "text/plain", [".xml"] = "application/xml", [".vtt"] = "text/vtt", [".csv"] = "text/csv",
        [".png"] = "image/png", [".jpg"] = "image/jpeg", [".jpeg"] = "image/jpeg", [".gif"] = "image/gif", [".webp"] = "image/webp",
        [".svg"] = "image/svg+xml", [".ico"] = "image/x-icon",
        [".mp3"] = "audio/mpeg", [".m4a"] = "audio/mp4", [".ogg"] = "audio/ogg", [".wav"] = "audio/wav", [".mp4"] = "video/mp4", [".webm"] = "video/webm",
        [".woff"] = "font/woff", [".woff2"] = "font/woff2", [".ttf"] = "font/ttf", [".otf"] = "font/otf", [".eot"] = "application/vnd.ms-fontobject",
        [".wasm"] = "application/wasm", [".map"] = "application/json"
    };

    /// <summary>A safe relative path inside the package, or null (absolute, "..", backslashes, control characters, too long).</summary>
    public static string? SafePath(string name)
    {
        var path = name.Replace('\\', '/');
        if (path.Length is 0 or > MaxPathLength || path.StartsWith('/') || path.Contains(':') || path.Any(char.IsControl)) return null;
        var parts = path.Split('/');
        if (parts.Any(p => p is ".." or "." or "")) return null;
        return path;
    }

    public static string? MediaType(string path) => Types.GetValueOrDefault(Path.GetExtension(path));
}
