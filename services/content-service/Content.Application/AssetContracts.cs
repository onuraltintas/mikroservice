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
