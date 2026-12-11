using System.Text.Json;
using Content.Application;
using Content.Domain;
using Content.Domain.Bodies;
using EduPlatform.Shared.Kernel.Exceptions;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Content.Infrastructure;

/// <summary>
/// Content items. The curriculum place of a question is stored as ids only and checked with curriculum-service on every
/// change of place and before review; names and paths are asked when shown (ADR-003 amendment, 07.12.2026).
/// </summary>
public sealed class ContentItems(ContentDbContext db, TimeProvider clock, ICurriculumDirectory curriculum, ContentReviewOptions? review = null,
    IContentAssets? assets = null) : IContentItems
{
    private Task<bool> AllowSelfApprovalAsync(CancellationToken cancellationToken) =>
        new ContentStudioSettingsStore(db, clock, review).AllowSelfApprovalAsync(cancellationToken);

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
        if (query.OutcomeId is { } outcomeId) items = items.Where(item => item.OutcomeIds.Contains(outcomeId));
        if (query.Grade is { } grade) items = items.Where(item => item.Grade == grade);
        if (query.Difficulty is { } difficulty) items = items.Where(item => item.Difficulty == difficulty);
        if (query.Status is { } status)
            items = items.Where(item => item.Versions.OrderByDescending(v => v.VersionNo).Select(v => v.Status).First() == status);
        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            // Turkish İ, I and ı are folded to i on both sides, so "ışık" finds "Işık".
            var pattern = "%" + query.Search.Trim().Replace("İ", "i").Replace("I", "i").Replace("ı", "i")
                .Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_") + "%";
            items = items.Where(item => EF.Functions.ILike(item.Title.Replace("İ", "i").Replace("I", "i").Replace("ı", "i"), pattern));
        }

        var total = await items.CountAsync(cancellationToken);
        var rows = await items
            .OrderByDescending(item => item.UpdatedAt ?? item.CreatedAt).ThenBy(item => item.Id)
            .Skip((page - 1) * pageSize).Take(pageSize)
            .Select(item => new
            {
                item.Id, item.LibraryId, item.Type, item.Title, item.Revision, item.PublishedVersionNo, item.IsRetired, item.CreatedAt,
                item.UpdatedAt, item.Grade, item.LessonId, item.TopicId, item.PrimaryOutcomeId, item.Difficulty,
                Latest = item.Versions.OrderByDescending(v => v.VersionNo).Select(v => new { v.VersionNo, v.Status }).First()
            })
            .ToListAsync(cancellationToken);

        // One call for the page's names; the list still shows (with ids) when curriculum-service is away.
        var ids = rows.SelectMany(row => new[] { row.LessonId, row.TopicId, row.PrimaryOutcomeId }).OfType<Guid>();
        var nodes = await TryResolveAsync(ids, cancellationToken);
        return new ContentItemPage(rows.Select(row => new ContentItemSummary(row.Id, row.LibraryId, row.Type, row.Title, row.Revision,
            row.Latest.VersionNo, row.Latest.Status, row.PublishedVersionNo, row.IsRetired, row.CreatedAt, row.UpdatedAt, row.Grade,
            row.LessonId, row.TopicId, row.PrimaryOutcomeId, row.Difficulty,
            Lookup(nodes, row.LessonId)?.Name, Lookup(nodes, row.TopicId)?.Path, Lookup(nodes, row.PrimaryOutcomeId)?.Code)).ToArray(),
            total, page, pageSize);
    }

    public async Task<ContentItemResponse?> GetAsync(Guid id, CancellationToken cancellationToken) =>
        await db.Items.AsNoTracking().Include(item => item.Versions).AsSplitQuery()
            .FirstOrDefaultAsync(item => item.Id == id, cancellationToken) is { } item
            ? await RespondAsync(item, cancellationToken)
            : null;

    public async Task<ContentVersionResponse?> GetVersionAsync(Guid id, int versionNo, CancellationToken cancellationToken) =>
        await db.Versions.AsNoTracking()
            .FirstOrDefaultAsync(v => v.ContentItemId == id && v.VersionNo == versionNo, cancellationToken) is { } version
            ? ContentVersionResponse.From(version)
            : null;

    public async Task<ContentPreviewResponse?> PreviewAsync(Guid id, int? versionNo, bool withAnswers, CancellationToken cancellationToken)
    {
        var item = await db.Items.AsNoTracking().Include(entry => entry.Versions).AsSplitQuery().FirstOrDefaultAsync(entry => entry.Id == id, cancellationToken);
        if (item is null) return null;
        var version = versionNo is { } number ? item.Versions.FirstOrDefault(v => v.VersionNo == number)
            : item.OpenVersion ?? item.PublishedVersion ?? item.Versions.MaxBy(v => v.VersionNo);
        return version is null ? null : ContentPreview.For(item, version, withAnswers);
    }

    public async Task<ContentItemResponse> CreateAsync(CreateContentItemRequest request, Guid by, CancellationToken cancellationToken)
    {
        var library = await db.Libraries.AsNoTracking().FirstOrDefaultAsync(item => item.Id == request.LibraryId, cancellationToken)
            ?? throw new BusinessRuleException("Content.LibraryNotFound", "Kütüphane bulunamadı.");
        if (!library.IsActive)
            throw new BusinessRuleException("Content.LibraryInactive", "Pasif kütüphaneye içerik eklenemez.");
        var classification = (request.Classification ?? ContentClassification.Empty).Normalize();
        await RejectWrongPlaceAsync(classification, cancellationToken);
        var item = ContentItem.Create(library.Id, request.Type, request.Title ?? string.Empty, request.SchemaVersion,
            BodyText(request.Body), by, Now(), classification);
        db.Items.Add(item);
        await SaveAsync(item.Id, cancellationToken);
        return await RespondAsync(item, cancellationToken);
    }

    public Task<ContentItemResponse> EditDraftAsync(Guid id, EditDraftRequest request, Guid by, CancellationToken cancellationToken) =>
        ChangeAsync(id, request.Revision, (item, now) =>
        {
            item.EditDraft(request.SchemaVersion, BodyText(request.Body), by, now);
            return Task.CompletedTask;
        }, cancellationToken);

    public Task<ContentItemResponse> EditDetailsAsync(Guid id, EditItemDetailsRequest request, CancellationToken cancellationToken) =>
        ChangeAsync(id, request.Revision, (item, now) =>
        {
            if (!string.Equals(item.Title, request.Title?.Trim(), StringComparison.Ordinal)) item.Rename(request.Title ?? string.Empty, now);
            item.SetSource(request.SourceKind, request.SourceUrl, request.License, now);
            return Task.CompletedTask;
        }, cancellationToken);

    public Task<ContentItemResponse> ClassifyAsync(Guid id, ClassifyItemRequest request, CancellationToken cancellationToken) =>
        ChangeAsync(id, request.Revision, async (item, now) =>
        {
            var classification = (request.Classification ?? ContentClassification.Empty).Normalize();
            await RejectWrongPlaceAsync(classification, cancellationToken);
            item.Classify(classification, now);
        }, cancellationToken);

    public Task<ContentItemResponse> ActAsync(Guid id, ContentItemAction action, ContentItemActionRequest request, Guid by,
        CancellationToken cancellationToken) =>
        ChangeAsync(id, request.Revision, async (item, now) =>
        {
            switch (action)
            {
                case ContentItemAction.PublishOwn:
                    if (!await OwnLibraryAsync(item, cancellationToken))
                        throw new BusinessRuleException("Content.ReviewRequired", "Platform içerikleri incelemeden yayımlanamaz.");
                    if (item.OpenVersion is { Status: ContentStatus.Draft })
                    {
                        await EnsureReadyAsync(item, cancellationToken);
                        item.SubmitForReview(by, now);
                    }
                    item.Approve(by, allowSelfApproval: true, null, now);
                    item.Publish(by, now);
                    break;
                case ContentItemAction.Suggest:
                    if (!await OwnLibraryAsync(item, cancellationToken))
                        throw new BusinessRuleException("Content.SuggestOnlyOwn", "Yalnız öğretmen ve kurum içerikleri platforma önerilir.");
                    item.SuggestToPlatform(by, now);
                    break;
                case ContentItemAction.Submit:
                    // A place that went passive since it was chosen keeps the question out of review.
                    var placement = await PlacementIssuesAsync(item.Classification, cancellationToken);
                    placement = [.. placement, .. await AssetIssuesAsync(item, cancellationToken), .. await StimulusIssuesAsync(item, cancellationToken),
                        .. await FormItemIssuesAsync(item, cancellationToken),
                        .. await MediaIssuesAsync(item, cancellationToken)];
                    if (placement.Count > 0)
                    {
                        var all = item.ReviewIssues().Concat(placement).ToArray();
                        throw new ContentBodyRejectedException("Content.NotReadyForReview",
                            $"İncelemeye gönderilmeden önce {all.Length} eksik tamamlanmalı.", all);
                    }
                    item.SubmitForReview(by, now);
                    break;
                case ContentItemAction.RequestChanges: item.RequestChanges(by, request.Note, now); break;
                case ContentItemAction.Approve: item.Approve(by, await AllowSelfApprovalAsync(cancellationToken), request.Note, now); break;
                case ContentItemAction.Publish: item.Publish(by, now); break;
                case ContentItemAction.NewDraft: item.StartNewDraft(by, now); break;
                case ContentItemAction.Retire: item.Retire(now); break;
                default: throw new BusinessRuleException("Content.ActionUnknown", "Bilinmeyen içerik işlemi.");
            }
        }, cancellationToken);

    private async Task<bool> OwnLibraryAsync(ContentItem item, CancellationToken cancellationToken) =>
        await db.Libraries.AsNoTracking().Where(library => library.Id == item.LibraryId)
            .Select(library => library.OwnerType).SingleAsync(cancellationToken) != LibraryOwnerType.Platform;

    /// <summary>The checks of Submit, for a version that skips the review.</summary>
    private async Task EnsureReadyAsync(ContentItem item, CancellationToken cancellationToken)
    {
        var issues = await PlacementIssuesAsync(item.Classification, cancellationToken);
        issues = [.. issues, .. await AssetIssuesAsync(item, cancellationToken), .. await StimulusIssuesAsync(item, cancellationToken),
            .. await FormItemIssuesAsync(item, cancellationToken), .. await MediaIssuesAsync(item, cancellationToken)];
        var all = item.ReviewIssues().Concat(issues).ToArray();
        if (all.Length > 0)
            throw new ContentBodyRejectedException("Content.NotReadyToPublish", $"Yayımlamadan önce {all.Length} eksik tamamlanmalı.", all);
    }

    private async Task<ContentItemResponse> ChangeAsync(Guid id, int revision, Func<ContentItem, DateTime, Task> change,
        CancellationToken cancellationToken)
    {
        var item = await db.Items.Include(entry => entry.Versions).AsSplitQuery()
            .FirstOrDefaultAsync(entry => entry.Id == id, cancellationToken)
            ?? throw new NotFoundException("ContentItem", id);
        if (item.Revision != revision) throw new ConcurrencyException("ContentItem", id);
        await change(item, Now());
        await SaveAsync(id, cancellationToken);
        return await RespondAsync(item, cancellationToken);
    }

    /// <summary>The item with its curriculum names and passive-node warnings; without them when curriculum-service is away.</summary>
    private async Task<ContentItemResponse> RespondAsync(ContentItem item, CancellationToken cancellationToken)
    {
        if (!item.Classification.NodeIds.Any()) return ContentItemResponse.From(item, new Dictionary<Guid, CurriculumNode>(), null);
        try
        {
            var check = await curriculum.CheckAsync(item.Classification, cancellationToken);
            return ContentItemResponse.From(item, check.Nodes.ToDictionary(node => node.Id), ToBodyIssues(check.Issues));
        }
        catch (CurriculumUnavailableException)
        {
            return ContentItemResponse.From(item, null, null);
        }
    }

    private async Task RejectWrongPlaceAsync(ContentClassification classification, CancellationToken cancellationToken)
    {
        if (!classification.NodeIds.Any()) return;
        var check = await curriculum.CheckAsync(classification, cancellationToken);
        var issues = ToBodyIssues(check.Issues.Where(issue => issue.Blocking)).ToList();
        var lesson = classification.LessonId is { } lessonId ? check.Nodes.FirstOrDefault(node => node.Id == lessonId) : null;
        if (lesson?.GradeNumber is { } lessonGrade && classification.Grade is { } grade && grade != lessonGrade)
            issues.Add(new BodyIssue(BodyIssueLevel.Structure, "classification.grade", "Classification.GradeMismatch",
                $"Seçilen ders {lessonGrade}. sınıf dersi; sınıf {grade} seçilmiş."));
        if (issues.Count > 0)
            throw new ContentBodyRejectedException("Content.PlacementInvalid", "Seçilen müfredat yeri müfredat ağacına uymuyor.", issues);
    }

    private async Task<IReadOnlyList<BodyIssue>> PlacementIssuesAsync(ContentClassification classification, CancellationToken cancellationToken)
    {
        if (!classification.NodeIds.Any()) return [];
        var check = await curriculum.CheckAsync(classification, cancellationToken);
        return ToBodyIssues(check.Issues).ToArray();
    }

    /// <summary>Wrong places are structure issues; passive or archived nodes only keep the item out of review.</summary>
    private static IEnumerable<BodyIssue> ToBodyIssues(IEnumerable<PlacementIssue> issues) =>
        issues.Select(issue => new BodyIssue(issue.Blocking ? BodyIssueLevel.Structure : BodyIssueLevel.Completeness,
            "classification." + issue.Field, issue.Code, issue.Message));

    private async Task<IReadOnlyDictionary<Guid, CurriculumNode>?> TryResolveAsync(IEnumerable<Guid> ids, CancellationToken cancellationToken)
    {
        try
        {
            return await curriculum.ResolveAsync(ids, cancellationToken);
        }
        catch (CurriculumUnavailableException)
        {
            return null;
        }
    }

    private static CurriculumNode? Lookup(IReadOnlyDictionary<Guid, CurriculumNode>? nodes, Guid? id) =>
        id is { } key && nodes is not null ? nodes.GetValueOrDefault(key) : null;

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

    /// <summary>ADR-002 F1: every file a body points at (attrs.assetId) must be an upload of the item's library.</summary>
    private async Task<IReadOnlyList<BodyIssue>> AssetIssuesAsync(ContentItem item, CancellationToken cancellationToken)
    {
        if (assets is null || item.OpenVersion is not { } open) return [];
        var ids = new HashSet<Guid>();
        using (var document = JsonDocument.Parse(open.Body)) Collect(document.RootElement);
        var missing = await assets.MissingAsync(item.LibraryId, ids, cancellationToken);
        return missing.Select(id => new BodyIssue(BodyIssueLevel.Completeness, "assets", "Content.AssetMissing",
            $"Gövdedeki {id} dosyası bu kütüphanede yok; yeniden yükleyin.")).ToArray();

        void Collect(JsonElement element)
        {
            switch (element.ValueKind)
            {
                case JsonValueKind.Object:
                    foreach (var property in element.EnumerateObject())
                    {
                        if (property.NameEquals("assetId") && property.Value.ValueKind == JsonValueKind.String
                            && Guid.TryParse(property.Value.GetString(), out var id) && id != Guid.Empty) ids.Add(id);
                        else Collect(property.Value);
                    }
                    break;
                case JsonValueKind.Array:
                    foreach (var child in element.EnumerateArray()) Collect(child);
                    break;
            }
        }
    }

    /// <summary>
    /// ADR-002 F1: a question linked to a shared text (stimulus: contentId, versionNo) reads a published version of an
    /// existing shared text; anything else keeps it out of review.
    /// </summary>
    private async Task<IReadOnlyList<BodyIssue>> StimulusIssuesAsync(ContentItem item, CancellationToken cancellationToken)
    {
        if (item.Type != ContentType.Question || item.OpenVersion is not { } open) return [];
        Guid contentId; int versionNo;
        using (var document = JsonDocument.Parse(open.Body))
        {
            if (!document.RootElement.TryGetProperty("stimulus", out var link) || link.ValueKind != JsonValueKind.Object) return [];
            if (!link.TryGetProperty("contentId", out var idValue) || !Guid.TryParse(idValue.GetString(), out contentId)
                || !link.TryGetProperty("versionNo", out var noValue) || !noValue.TryGetInt32(out versionNo)) return [];
        }
        var linked = await (from version in db.Versions
                            join linkedItem in db.Items on version.ContentItemId equals linkedItem.Id
                            where version.ContentItemId == contentId && version.VersionNo == versionNo
                            select new { linkedItem.Type, version.Status }).FirstOrDefaultAsync(cancellationToken);
        if (linked is null || linked.Type != ContentType.Stimulus)
            return [new BodyIssue(BodyIssueLevel.Completeness, "$.stimulus", "Question.StimulusMissing", "Bağlı ortak metin bulunamadı; yeniden bağlayın.")];
        if (linked.Status != ContentStatus.Published)
            return [new BodyIssue(BodyIssueLevel.Completeness, "$.stimulus", "Question.StimulusNotPublished",
                "Bağlı ortak metnin bu sürümü yayında değil; yayımlanmış sürümüne yeniden bağlayın.")];
        return [];
    }

    /// <summary>ADR-002 F2: every question a test points at must be a published question version (contentId@version).</summary>
    private async Task<IReadOnlyList<BodyIssue>> FormItemIssuesAsync(ContentItem item, CancellationToken cancellationToken)
    {
        if (item.Type != ContentType.AssessmentForm || item.OpenVersion is not { } open) return [];
        var refs = AssessmentBody.Items(System.Text.Json.Nodes.JsonNode.Parse(open.Body));
        if (refs.Count == 0) return [];
        var ids = refs.Select(r => r.ContentId).Distinct().ToArray();
        var published = (await (from version in db.Versions
                                join question in db.Items on version.ContentItemId equals question.Id
                                where ids.Contains(version.ContentItemId) && question.Type == ContentType.Question
                                      && version.Status == ContentStatus.Published && !question.IsRetired
                                select new { version.ContentItemId, version.VersionNo }).ToListAsync(cancellationToken))
            .Select(row => (row.ContentItemId, row.VersionNo)).ToHashSet();
        return refs.Where(r => !published.Contains(r))
            .Select(r => new BodyIssue(BodyIssueLevel.Completeness, "$.sections", "Assessment.ItemNotPublished",
                $"Testteki {r.ContentId} sorusunun {r.VersionNo}. sürümü yayında değil; yayımlanmış sürümüyle değiştirin.")).ToArray();
    }

    /// <summary>
    /// ADR-002 F3: a video is a ready MP4 (its HLS made) with WebVTT captions; audio is MP3 or M4A; a document is a PDF; a lesson
    /// page shows only published content (and no other lesson page).
    /// </summary>
    private async Task<IReadOnlyList<BodyIssue>> MediaIssuesAsync(ContentItem item, CancellationToken cancellationToken)
    {
        if (item.OpenVersion is not { } open || item.Type is not (ContentType.Video or ContentType.Audio or ContentType.Document or ContentType.Lesson
                or ContentType.Html5Activity or ContentType.H5P)) return [];
        var body = System.Text.Json.Nodes.JsonNode.Parse(open.Body);
        var issues = new List<BodyIssue>();
        if (item.Type is ContentType.Html5Activity or ContentType.H5P)
        {
            // ADR-002 F4: the package must be an unpacked ZIP of the right kind.
            if (MediaBodies.MainAsset(body) is not { } packageId) return [];
            var package = await db.Packages.AsNoTracking().FirstOrDefaultAsync(p => p.AssetId == packageId, cancellationToken);
            var wantedKind = item.Type == ContentType.H5P ? PackageKind.H5P : PackageKind.Html5;
            if (package?.Kind != wantedKind)
                issues.Add(new BodyIssue(BodyIssueLevel.Completeness, "$.assetId", "Package.WrongKind", item.Type == ContentType.H5P
                    ? "Seçilen dosya bir H5P paketi değil (.h5p)." : "Seçilen dosya bir HTML5 etkinlik paketi değil (index.html içeren ZIP)."));
            return issues;
        }
        if (item.Type == ContentType.Lesson)
        {
            var refs = MediaBodies.LessonItems(body);
            var ids = refs.Select(r => r.ContentId).Distinct().ToArray();
            var published = (await (from version in db.Versions
                                    join shown in db.Items on version.ContentItemId equals shown.Id
                                    where ids.Contains(version.ContentItemId) && version.Status == ContentStatus.Published && !shown.IsRetired
                                          && shown.Type != ContentType.Lesson
                                    select new { version.ContentItemId, version.VersionNo }).ToListAsync(cancellationToken))
                .Select(row => (row.ContentItemId, row.VersionNo)).ToHashSet();
            issues.AddRange(refs.Where(r => !published.Contains(r)).Select(r => new BodyIssue(BodyIssueLevel.Completeness, "$.blocks", "Lesson.ContentNotPublished",
                $"Sayfadaki {r.ContentId} içeriğinin {r.VersionNo}. sürümü yayında değil (ya da bir ders sayfası).")));
            return issues;
        }
        if (MediaBodies.MainAsset(body) is not { } main) return [];
        var wanted = MediaBodies.Captions(body).Append(main).ToArray();
        var kinds = await db.Assets.AsNoTracking().Where(a => wanted.Contains(a.Id)).ToDictionaryAsync(a => a.Id, a => a.MediaType, cancellationToken);
        var expected = item.Type switch
        {
            ContentType.Video => new[] { "video/mp4" },
            ContentType.Audio => new[] { "audio/mpeg", "audio/mp4" },
            _ => new[] { "application/pdf" }
        };
        if (kinds.TryGetValue(main, out var kind) && !expected.Contains(kind))
            issues.Add(new BodyIssue(BodyIssueLevel.Completeness, "$.assetId", "Media.WrongKind", $"Bu dosya ({kind}) bu içerik türüne uymuyor."));
        foreach (var caption in MediaBodies.Captions(body))
            if (kinds.TryGetValue(caption, out var captionKind) && captionKind != "text/vtt")
                issues.Add(new BodyIssue(BodyIssueLevel.Completeness, "$.captions", "Video.CaptionKind", "Altyazı dosyası WebVTT olmalıdır."));
        if (item.Type == ContentType.Video && kind == "video/mp4")
        {
            var job = await db.MediaJobs.AsNoTracking().FirstOrDefaultAsync(j => j.AssetId == main, cancellationToken);
            if (job?.Status != MediaJobStatus.Done)
                issues.Add(new BodyIssue(BodyIssueLevel.Completeness, "$.assetId", "Video.NotReady", job?.Status == MediaJobStatus.Failed
                    ? "Video işlenemedi; düzenleyicide yeniden deneyin ya da başka bir dosya yükleyin."
                    : "Video henüz işleniyor (HLS); bitince incelemeye gönderebilirsiniz."));
        }
        return issues;
    }

    private static string BodyText(JsonElement body) =>
        body.ValueKind == JsonValueKind.Object
            ? body.GetRawText()
            : throw new BusinessRuleException("Content.BodyInvalid", "İçerik gövdesi bir JSON nesnesi olmalıdır.");
}
