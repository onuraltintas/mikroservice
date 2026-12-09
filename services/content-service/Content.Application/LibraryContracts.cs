using Content.Domain;

namespace Content.Application;

public sealed record LibraryResponse(
    Guid Id,
    string Code,
    string Name,
    LibraryOwnerType OwnerType,
    Guid? InstitutionId,
    bool IsActive,
    DateTime CreatedAt,
    DateTime? UpdatedAt,
    Guid? OwnerUserId = null,
    DateTime? ClosedAt = null)
{
    public static LibraryResponse From(ContentLibrary library) => new(library.Id, library.Code, library.Name, library.OwnerType,
        library.InstitutionId, library.IsActive, library.CreatedAt, library.UpdatedAt, library.OwnerUserId, library.ClosedAt);
}

/// <summary>Creates a platform library. Institution libraries open later (decision 07.12.2026).</summary>
public sealed record CreateLibraryRequest(string? Code, string? Name);

public interface IContentLibraries
{
    Task<IReadOnlyList<LibraryResponse>> ListAsync(CancellationToken cancellationToken);
    Task<LibraryResponse?> GetAsync(Guid id, CancellationToken cancellationToken);
    Task<LibraryResponse> CreatePlatformAsync(CreateLibraryRequest request, CancellationToken cancellationToken);
}

public sealed record ContentTypeInfo(ContentType Code, string Name);

/// <summary>What this build of the service knows; the admin screens read it instead of hard-coding the lists.</summary>
public sealed record CapabilitiesResponse(IReadOnlyList<ContentTypeInfo> ContentTypes, IReadOnlyList<ContentStatus> Statuses)
{
    public static CapabilitiesResponse Current { get; } = new(
        Enum.GetValues<ContentType>().Select(type => new ContentTypeInfo(type, Domain.ContentTypes.DisplayName(type))).ToArray(),
        Enum.GetValues<ContentStatus>());
}
