using System.Text.Json;
using Content.Application;
using Content.Domain;
using EduPlatform.Shared.Kernel.Exceptions;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Content.Infrastructure;

public sealed class ContentItems(ContentDbContext db, TimeProvider clock) : IContentItems
{
    public const int MaxPageSize = 200;

    public async Task<ContentItemPage> ListAsync(ContentItemQuery query, CancellationToken cancellationToken)
    {
        var page = Math.Max(1, query.Page);
        var pageSize = Math.Clamp(query.PageSize, 1, MaxPageSize);
        var items = db.Items.AsNoTracking();
        if (query.LibraryId is { } libraryId) items = items.Where(item => item.LibraryId == libraryId);
        if (query.Type is { } type) items = items.Where(item => item.Type == type);
        if (query.LessonId is { } lessonId) items = items.Where(item => item.LessonId == lessonId);
        if (query.TopicId is { } topicId) items = items.Where(item => item.TopicId == topicId);
        if (query.Grade is { } grade) items = items.Where(item => item.Grade == grade);
        if (query.Difficulty is { } difficulty) items = items.Where(item => item.Difficulty == difficulty);
        if (query.Status is { } status)
            items = items.Where(item => item.Versions.OrderByDescending(v => v.VersionNo).Select(v => v.Status).First() == status);
        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var pattern = "%" + query.Search.Trim().Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_") + "%";
            items = items.Where(item => EF.Functions.ILike(item.Title, pattern));
        }

        var total = await items.CountAsync(cancellationToken);
        var rows = await items
            .OrderByDescending(item => item.UpdatedAt ?? item.CreatedAt).ThenBy(item => item.Id)
            .Skip((page - 1) * pageSize).Take(pageSize)
            .Select(item => new
            {
                Item = item,
                Latest = item.Versions.OrderByDescending(v => v.VersionNo).Select(v => new { v.VersionNo, v.Status }).First()
            })
            .ToListAsync(cancellationToken);
        return new ContentItemPage(rows.Select(row => new ContentItemSummary(row.Item.Id, row.Item.LibraryId, row.Item.Type,
            row.Item.Title, row.Item.Revision, row.Latest.VersionNo, row.Latest.Status, row.Item.PublishedVersionNo,
            row.Item.IsRetired, row.Item.CreatedAt, row.Item.UpdatedAt, row.Item.Grade, row.Item.Classification.Lesson?.Name,
            row.Item.Classification.Topic?.Name,
            row.Item.Classification.Outcomes.FirstOrDefault(outcome => outcome.Role == OutcomeRole.Primary)?.Code,
            row.Item.Difficulty)).ToArray(), total, page, pageSize);
    }

    public async Task<ContentItemResponse?> GetAsync(Guid id, CancellationToken cancellationToken) =>
        await db.Items.AsNoTracking().Include(item => item.Versions).AsSplitQuery()
            .FirstOrDefaultAsync(item => item.Id == id, cancellationToken) is { } item
            ? ContentItemResponse.From(item)
            : null;

    public async Task<ContentVersionResponse?> GetVersionAsync(Guid id, int versionNo, CancellationToken cancellationToken) =>
        await db.Versions.AsNoTracking()
            .FirstOrDefaultAsync(v => v.ContentItemId == id && v.VersionNo == versionNo, cancellationToken) is { } version
            ? ContentVersionResponse.From(version)
            : null;

    public async Task<ContentItemResponse> CreateAsync(CreateContentItemRequest request, Guid by, CancellationToken cancellationToken)
    {
        var library = await db.Libraries.AsNoTracking().FirstOrDefaultAsync(item => item.Id == request.LibraryId, cancellationToken)
            ?? throw new BusinessRuleException("Content.LibraryNotFound", "Kütüphane bulunamadı.");
        if (!library.IsActive)
            throw new BusinessRuleException("Content.LibraryInactive", "Pasif kütüphaneye içerik eklenemez.");
        var item = ContentItem.Create(library.Id, request.Type, request.Title ?? string.Empty, request.SchemaVersion,
            BodyText(request.Body), by, Now(), request.Classification);
        db.Items.Add(item);
        await SaveAsync(item.Id, cancellationToken);
        return ContentItemResponse.From(item);
    }

    public Task<ContentItemResponse> EditDraftAsync(Guid id, EditDraftRequest request, CancellationToken cancellationToken) =>
        ChangeAsync(id, request.Revision, (item, now) => item.EditDraft(request.SchemaVersion, BodyText(request.Body), now), cancellationToken);

    public Task<ContentItemResponse> EditDetailsAsync(Guid id, EditItemDetailsRequest request, CancellationToken cancellationToken) =>
        ChangeAsync(id, request.Revision, (item, now) =>
        {
            if (!string.Equals(item.Title, request.Title?.Trim(), StringComparison.Ordinal)) item.Rename(request.Title ?? string.Empty, now);
            item.SetSource(request.SourceKind, request.SourceUrl, request.License, now);
        }, cancellationToken);

    public Task<ContentItemResponse> ClassifyAsync(Guid id, ClassifyItemRequest request, CancellationToken cancellationToken) =>
        ChangeAsync(id, request.Revision, (item, now) => item.Classify(request.Classification ?? ContentClassification.Empty, now), cancellationToken);

    public Task<ContentItemResponse> ActAsync(Guid id, ContentItemAction action, ContentItemActionRequest request, Guid by,
        CancellationToken cancellationToken) =>
        ChangeAsync(id, request.Revision, (item, now) =>
        {
            switch (action)
            {
                case ContentItemAction.Submit: item.SubmitForReview(now); break;
                case ContentItemAction.RequestChanges: item.RequestChanges(now); break;
                case ContentItemAction.Approve: item.Approve(now); break;
                case ContentItemAction.Publish: item.Publish(by, now); break;
                case ContentItemAction.NewDraft: item.StartNewDraft(by, now); break;
                case ContentItemAction.Retire: item.Retire(now); break;
                default: throw new BusinessRuleException("Content.ActionUnknown", "Bilinmeyen içerik işlemi.");
            }
        }, cancellationToken);

    private async Task<ContentItemResponse> ChangeAsync(Guid id, int revision, Action<ContentItem, DateTime> change,
        CancellationToken cancellationToken)
    {
        var item = await db.Items.Include(entry => entry.Versions).AsSplitQuery()
            .FirstOrDefaultAsync(entry => entry.Id == id, cancellationToken)
            ?? throw new NotFoundException("ContentItem", id);
        if (item.Revision != revision) throw new ConcurrencyException("ContentItem", id);
        change(item, Now());
        await SaveAsync(id, cancellationToken);
        return ContentItemResponse.From(item);
    }

    private async Task SaveAsync(Guid id, CancellationToken cancellationToken)
    {
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            // Someone saved the same item between our read and our write.
            throw new ConcurrencyException("ContentItem", id);
        }
        catch (DbUpdateException exception) when (exception.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            // Two editors opened a new version at the same moment.
            throw new ConcurrencyException("ContentItem", id);
        }
    }

    private DateTime Now() => clock.GetUtcNow().UtcDateTime;

    private static string BodyText(JsonElement body) =>
        body.ValueKind == JsonValueKind.Object
            ? body.GetRawText()
            : throw new BusinessRuleException("Content.BodyInvalid", "İçerik gövdesi bir JSON nesnesi olmalıdır.");
}
