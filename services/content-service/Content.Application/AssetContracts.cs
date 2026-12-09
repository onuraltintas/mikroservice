using Content.Domain;

namespace Content.Application;

/// <summary>Where asset bytes are kept (MinIO / S3 in production, a folder in development and tests).</summary>
public interface IAssetStorage
{
    Task<bool> ExistsAsync(string key, CancellationToken cancellationToken);
    /// <summary>Writes the bytes under the key; writing the same content-addressed key again is harmless.</summary>
    Task PutAsync(string key, Stream content, long length, string mediaType, CancellationToken cancellationToken);
    /// <summary>The bytes, or null when the key is not there.</summary>
    Task<Stream?> OpenAsync(string key, CancellationToken cancellationToken);
    /// <summary>ADR-004 L4.1: removes the object; a key that is not there is not an error.</summary>
    Task DeleteAsync(string key, CancellationToken cancellationToken);
}

public sealed record AssetResponse(Guid Id, Guid LibraryId, string Sha256, string MediaType, long SizeBytes, int? Width, int? Height,
    string OriginalName, Guid CreatedBy, DateTime CreatedAt, string Url)
{
    public static AssetResponse From(ContentAsset asset) => new(asset.Id, asset.LibraryId, asset.Sha256, asset.MediaType, asset.SizeBytes,
        asset.Width, asset.Height, asset.OriginalName, asset.CreatedBy, asset.CreatedAt, $"/api/content/v1/assets/{asset.Id}/file");
}

public sealed record AssetPage(IReadOnlyList<AssetResponse> Items, int Total, int Page, int PageSize);

public interface IContentAssets
{
    /// <summary>Stores an upload; the same bytes in the same library return the existing asset.</summary>
    Task<(AssetResponse Asset, bool Created)> UploadAsync(Guid libraryId, string? fileName, Stream content, long length, Guid by,
        CancellationToken cancellationToken);
    Task<AssetResponse?> GetAsync(Guid id, CancellationToken cancellationToken);
    Task<AssetPage> ListAsync(Guid? libraryId, string? mediaType, int page, int pageSize, CancellationToken cancellationToken);
    Task<(ContentAsset Asset, Stream Content)?> OpenAsync(Guid id, CancellationToken cancellationToken);
    /// <summary>Asset ids a body points at that do not exist in the item's library.</summary>
    Task<IReadOnlyList<Guid>> MissingAsync(Guid libraryId, IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken);
}

public sealed record MediaJobResponse(Guid AssetId, MediaJobStatus Status, int Attempts, string? Error, double? DurationSeconds,
    IReadOnlyList<string> Renditions, DateTime CreatedAt, DateTime? FinishedAt, string? HlsUrl)
{
    public static MediaJobResponse From(MediaJob job) => new(job.AssetId, job.Status, job.Attempts, job.Error, job.DurationSeconds,
        string.IsNullOrEmpty(job.Renditions) ? [] : job.Renditions.Split(','), job.CreatedAt, job.FinishedAt,
        job.Status == MediaJobStatus.Done ? $"/api/content/v1/assets/{job.AssetId}/hls/master.m3u8" : null);
}

/// <summary>A claimed video job: the source to read and where the renditions go.</summary>
public sealed record ClaimedMediaJob(Guid JobId, Guid AssetId, string SourceKey, string OutputFolder);

/// <summary>ADR-002 F3: the video jobs of the content worker.</summary>
public interface IMediaJobs
{
    Task<MediaJobResponse?> ForAssetAsync(Guid assetId, CancellationToken cancellationToken);
    Task<MediaJobResponse?> RetryAsync(Guid assetId, CancellationToken cancellationToken);
    /// <summary>Takes the oldest queued job (or one whose worker's lease ran out), or null when there is none.</summary>
    Task<ClaimedMediaJob?> ClaimAsync(TimeSpan lease, CancellationToken cancellationToken);
    Task FinishAsync(Guid jobId, double? durationSeconds, IReadOnlyList<string> renditions, CancellationToken cancellationToken);
    Task FailAsync(Guid jobId, string error, CancellationToken cancellationToken);
}

/// <summary>Result of turning one video into HLS.</summary>
public sealed record TranscodeResult(double? DurationSeconds, IReadOnlyList<string> Renditions);

/// <summary>Turns a video file into HLS renditions and a master playlist in a folder (ffmpeg in production).</summary>
public interface IMediaTranscoder
{
    Task<TranscodeResult> TranscodeAsync(string inputPath, string outputFolder, CancellationToken cancellationToken);
}
