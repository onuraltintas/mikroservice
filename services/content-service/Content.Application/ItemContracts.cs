using System.Text.Json;
using Content.Domain;
using Content.Domain.Bodies;

namespace Content.Application;

/// <summary>One row of the content list. The body is not sent here; the detail view carries it.</summary>
public sealed record ContentItemSummary(
    Guid Id,
    Guid LibraryId,
    ContentType Type,
    string Title,
    int Revision,
    int LatestVersionNo,
    ContentStatus LatestStatus,
    int? PublishedVersionNo,
    bool IsRetired,
    DateTime CreatedAt,
    DateTime? UpdatedAt,
    int? Grade,
    Guid? LessonId,
    Guid? TopicId,
    Guid? PrimaryOutcomeId,
    int? Difficulty,
    string? LessonName = null,
    string? TopicPath = null,
    string? PrimaryOutcomeCode = null);

public sealed record ContentVersionInfo(
    int VersionNo,
    int SchemaVersion,
    ContentStatus Status,
    string ContentHash,
    Guid CreatedBy,
    DateTime CreatedAt,
    DateTime? UpdatedAt,
    DateTime? PublishedAt,
    Guid? PublishedBy,
    Guid? LastEditedBy = null,
    Guid? SubmittedBy = null,
    DateTime? SubmittedAt = null,
    Guid? ReviewedBy = null,
    DateTime? ReviewedAt = null,
    string? ReviewNote = null)
{
    public static ContentVersionInfo From(ContentVersion version) => new(version.VersionNo, version.SchemaVersion,
        version.Status, version.ContentHash, version.CreatedBy, version.CreatedAt, version.UpdatedAt, version.PublishedAt,
        version.PublishedBy, version.LastEditedBy, version.SubmittedBy, version.SubmittedAt, version.ReviewedBy, version.ReviewedAt,
        version.ReviewNote);
}

/// <summary>A version with its body, as stored (a JSON object).</summary>
public sealed record ContentVersionResponse(Guid ContentItemId, ContentVersionInfo Version, JsonElement Body)
{
    public static ContentVersionResponse From(ContentVersion version)
    {
        using var document = JsonDocument.Parse(version.Body);
        return new ContentVersionResponse(version.ContentItemId, ContentVersionInfo.From(version), document.RootElement.Clone());
    }
}

/// <summary>
/// The item with every version's metadata, and the body of the version an editor works on: the open version when
/// there is one, otherwise the published one, otherwise the latest.
/// </summary>
public sealed record ContentItemResponse(
    Guid Id,
    Guid LibraryId,
    ContentType Type,
    string Title,
    Guid? OriginContentId,
    ContentSourceKind SourceKind,
    string? SourceUrl,
    string License,
    Guid CreatedBy,
    DateTime CreatedAt,
    DateTime? UpdatedAt,
    int Revision,
    int? PublishedVersionNo,
    bool IsRetired,
    IReadOnlyList<ContentVersionInfo> Versions,
    ContentVersionResponse Working,
    ClassificationView Classification,
    IReadOnlyList<BodyIssue> ReviewIssues)
{
    /// <param name="placement">What curriculum-service says about the item's place (passive nodes); null when unknown.</param>
    public static ContentItemResponse From(ContentItem item, IReadOnlyDictionary<Guid, CurriculumNode>? nodes, IEnumerable<BodyIssue>? placement)
    {
        var working = item.OpenVersion ?? item.PublishedVersion ?? item.Versions.MaxBy(v => v.VersionNo)!;
        return new ContentItemResponse(item.Id, item.LibraryId, item.Type, item.Title, item.OriginContentId,
            item.SourceKind, item.SourceUrl, item.License, item.CreatedBy, item.CreatedAt, item.UpdatedAt, item.Revision,
            item.PublishedVersionNo, item.IsRetired,
            item.Versions.OrderBy(v => v.VersionNo).Select(ContentVersionInfo.From).ToArray(),
            ContentVersionResponse.From(working), ClassificationView.From(item.Classification, nodes),
            item.ReviewIssues().Concat(placement ?? []).ToArray());
    }
}

/// <summary>A new item: questions and stimuli come with their place in the curriculum (at least the lesson).</summary>
public sealed record CreateContentItemRequest(Guid LibraryId, ContentType Type, string? Title, int SchemaVersion, JsonElement Body,
    ContentClassification? Classification);

public sealed record ClassifyItemRequest(int Revision, ContentClassification Classification);

/// <summary>Every change carries the revision the editor last saw; a different one is a 409.</summary>
public sealed record EditDraftRequest(int Revision, int SchemaVersion, JsonElement Body);

public sealed record EditItemDetailsRequest(int Revision, string? Title, ContentSourceKind SourceKind, string? SourceUrl, string? License);

/// <param name="Note">The reviewer's note: required when sending back, optional on approval.</param>
public sealed record ContentItemActionRequest(int Revision, string? Note = null);

public enum ContentItemAction
{
    Submit,
    RequestChanges,
    Approve,
    Publish,
    NewDraft,
    Retire,
    /// <summary>ADR-004 L4.1: teacher and kurum libraries publish without review (the checks of Submit still apply).</summary>
    PublishOwn,
    /// <summary>ADR-004 L4.1: offer a published teacher or kurum item to the platform's editors.</summary>
    Suggest
}

public sealed record ContentItemQuery(
    Guid? LibraryId,
    ContentType? Type,
    ContentStatus? Status,
    string? Search,
    Guid? LessonId = null,
    Guid? TopicId = null,
    Guid? OutcomeId = null,
    int? Grade = null,
    int? Difficulty = null,
    int Page = 1,
    int PageSize = 50);

public sealed record ContentItemPage(IReadOnlyList<ContentItemSummary> Items, int Total, int Page, int PageSize);

public interface IContentItems
{
    Task<ContentItemPage> ListAsync(ContentItemQuery query, CancellationToken cancellationToken);
    Task<ContentItemResponse?> GetAsync(Guid id, CancellationToken cancellationToken);
    Task<ContentVersionResponse?> GetVersionAsync(Guid id, int versionNo, CancellationToken cancellationToken);
    /// <summary>The working version (or the given one) as the student sees it, or with its answers for the author.</summary>
    Task<ContentPreviewResponse?> PreviewAsync(Guid id, int? versionNo, bool withAnswers, CancellationToken cancellationToken);
    Task<ContentItemResponse> CreateAsync(CreateContentItemRequest request, Guid by, CancellationToken cancellationToken);
    Task<ContentItemResponse> EditDraftAsync(Guid id, EditDraftRequest request, Guid by, CancellationToken cancellationToken);
    Task<ContentItemResponse> EditDetailsAsync(Guid id, EditItemDetailsRequest request, CancellationToken cancellationToken);
    Task<ContentItemResponse> ClassifyAsync(Guid id, ClassifyItemRequest request, CancellationToken cancellationToken);
    Task<ContentItemResponse> ActAsync(Guid id, ContentItemAction action, ContentItemActionRequest request, Guid by, CancellationToken cancellationToken);
}

/// <summary>
/// ADR-002 F1: whether whoever wrote or sent a version may also approve it. Off by default ("yazar kendi içeriğini
/// onaylayamaz"). Since 11.12.2026 the system admin turns it on or off in the panel (<see cref="IContentStudioSettings"/>);
/// Content:Review:AllowSelfApproval on the server still forces it on.
/// </summary>
public sealed record ContentReviewOptions(bool AllowSelfApproval);

/// <summary>The studio settings as the panel shows them. <paramref name="ForcedByServer"/>: the server setting keeps self-approval on.</summary>
public sealed record StudioSettingsResponse(bool AllowSelfApproval, bool ForcedByServer, DateTime? UpdatedAt);

public sealed record StudioSettingsRequest(bool AllowSelfApproval);

public interface IContentStudioSettings
{
    Task<StudioSettingsResponse> GetAsync(CancellationToken cancellationToken);
    Task<StudioSettingsResponse> SetAsync(StudioSettingsRequest request, Guid by, CancellationToken cancellationToken);
    /// <summary>Whether the four-eyes rule is off now (the panel's switch or the server setting).</summary>
    Task<bool> AllowSelfApprovalAsync(CancellationToken cancellationToken);
}
