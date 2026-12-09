using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Content.Domain.Bodies;
using EduPlatform.Shared.Kernel.Exceptions;

namespace Content.Domain;

/// <summary>Where a content item comes from (decision 07.12.2026: source and license are required on every item).</summary>
public enum ContentSourceKind
{
    /// <summary>Written by the eduivme team; the default.</summary>
    Original,
    /// <summary>Taken from an outside source; publishing needs a source link and a license.</summary>
    External
}

/// <summary>
/// One content item in a library (plan, "Domain modeli"). Its id never changes; every change lives in a numbered
/// <see cref="ContentVersion"/>. At most one version is open for editing (draft, in review or approved) at a time;
/// published versions never change again, so a correction is a new draft version.
/// </summary>
public sealed class ContentItem
{
    public const int MaxTitleLength = 300;
    public const int MaxSourceUrlLength = 1000;
    public const int MaxLicenseLength = 200;
    public const string OriginalLicense = "eduivme özgün";

    private readonly List<ContentVersion> _versions = [];

    private ContentItem() { }

    public Guid Id { get; private set; } = Guid.NewGuid();
    public Guid LibraryId { get; private set; }
    public ContentType Type { get; private set; }
    public string Title { get; private set; } = string.Empty;
    /// <summary>The item this one was copied from, if any (kept for lineage; the copy is independent).</summary>
    public Guid? OriginContentId { get; private set; }
    /// <summary>ADR-004 L4.1: a teacher or kurum offered the item to the platform; the editors' queue shows it.</summary>
    public DateTime? SuggestedAt { get; private set; }
    public Guid? SuggestedBy { get; private set; }
    public ContentSourceKind SourceKind { get; private set; }
    public string? SourceUrl { get; private set; }
    public string License { get; private set; } = OriginalLicense;
    public Guid CreatedBy { get; private set; }
    public DateTime CreatedAt { get; private set; }
    public DateTime? UpdatedAt { get; private set; }
    /// <summary>The version learners see; null until the first publish and after the item is retired.</summary>
    public int? PublishedVersionNo { get; private set; }
    public bool IsRetired { get; private set; }
    /// <summary>Goes up by one on every change; editors send it back so a stale screen gets a 409 instead of overwriting.</summary>
    public int Revision { get; private set; } = 1;
    /// <summary>Where the item sits in the curriculum and what kind of item it is; not versioned.</summary>
    public ContentClassification Classification
    {
        get => _classification;
        private set
        {
            _classification = value;
            LessonId = value.LessonId;
            UnitId = value.UnitId;
            TopicId = value.TopicId;
            Grade = value.Grade;
            Difficulty = value.Difficulty;
            PrimaryOutcomeId = value.PrimaryOutcomeId;
            OutcomeIds = value.Outcomes.Select(outcome => outcome.NodeId).ToArray();
        }
    }
    private ContentClassification _classification = ContentClassification.Empty;

    // Copies of the classification's main keys as columns, so lists filter and sort on indexes.
    public Guid? LessonId { get; private set; }
    public Guid? UnitId { get; private set; }
    public Guid? TopicId { get; private set; }
    public Guid? PrimaryOutcomeId { get; private set; }
    /// <summary>Every linked outcome, primary and secondary, for "questions of this outcome".</summary>
    public Guid[] OutcomeIds { get; private set; } = [];
    public int? Grade { get; private set; }
    public int? Difficulty { get; private set; }

    public IReadOnlyList<ContentVersion> Versions => _versions;

    /// <summary>The version open for editing or review, if any.</summary>
    public ContentVersion? OpenVersion => _versions.SingleOrDefault(v => !ContentLifecycle.IsFrozen(v.Status));

    public ContentVersion? PublishedVersion =>
        PublishedVersionNo is { } no ? _versions.Single(v => v.VersionNo == no) : null;

    /// <summary>
    /// Creates an item with its first draft. Questions and stimuli are placed in the curriculum first: a lesson at
    /// least; topic, primary outcome and difficulty are needed before review.
    /// </summary>
    public static ContentItem Create(Guid libraryId, ContentType type, string title, int schemaVersion, string body,
        Guid createdBy, DateTime now, ContentClassification? classification = null, Guid? originContentId = null) =>
        New(libraryId, type, title, schemaVersion, body, createdBy, now, classification, originContentId, requireLesson: true);

    private static ContentItem New(Guid libraryId, ContentType type, string title, int schemaVersion, string body,
        Guid createdBy, DateTime now, ContentClassification? classification, Guid? originContentId, bool requireLesson)
    {
        if (libraryId == Guid.Empty)
            throw new BusinessRuleException("Content.LibraryRequired", "İçerik bir kütüphaneye bağlı olmalıdır.");
        var item = new ContentItem
        {
            LibraryId = libraryId, Type = type, Title = NormalizeTitle(title), CreatedBy = createdBy, CreatedAt = now,
            OriginContentId = originContentId,
            Classification = requireLesson ? Placed(type, classification ?? ContentClassification.Empty) : (classification ?? ContentClassification.Empty).Normalize()
        };
        var draft = ContentVersion.Draft(item.Id, 1, schemaVersion, body, createdBy, now);
        RejectBrokenStructure(type, draft.SchemaVersion, draft.Body);
        item._versions.Add(draft);
        return item;
    }

    /// <summary>
    /// ADR-002 F5 (09.12.2026): content that was already reviewed and live in another service (Hızlı Okuma) comes in published,
    /// with its origin id and a note on the version saying where it came from. Its body must be complete; curriculum rules do
    /// not apply (reading passages are placed by age and level, not in the curriculum).
    /// </summary>
    public static ContentItem ImportPublished(Guid libraryId, ContentType type, string title, int schemaVersion, string body, Guid by, DateTime now,
        ContentClassification? classification, Guid originContentId, string note)
    {
        var item = New(libraryId, type, title, schemaVersion, body, by, now, classification, originContentId, requireLesson: false);
        var incomplete = ContentBodies.Check(type, schemaVersion, body).Items.Where(issue => issue.Level == BodyIssueLevel.Completeness).ToArray();
        if (incomplete.Length > 0)
            throw new ContentBodyRejectedException("Content.ImportIncomplete", $"\"{item.Title}\" eksik: {incomplete[0].Message}", incomplete);
        var open = item.OpenVersion!;
        open.MarkSubmitted(by, now);
        open.MoveTo(ContentStatus.InReview, now);
        open.MarkReviewed(by, note, now);
        open.MoveTo(ContentStatus.Approved, now);
        item.Publish(by, now);
        return item;
    }

    public void Classify(ContentClassification classification, DateTime now)
    {
        EnsureNotRetired();
        Classification = Placed(Type, classification);
        Touch(now);
    }

    /// <summary>
    /// Everything that keeps the working version from going to review: body issues of both levels and what the
    /// classification still lacks. The editor shows this list; submitting is refused while it has completeness issues.
    /// </summary>
    public IReadOnlyList<BodyIssue> ReviewIssues()
    {
        var working = OpenVersion ?? PublishedVersion ?? _versions.MaxBy(v => v.VersionNo)!;
        var issues = ContentBodies.Check(Type, working.SchemaVersion, working.Body);
        Classification.CheckReadyForReview(Type, issues);
        return issues.Items;
    }

    public void Rename(string title, DateTime now)
    {
        Title = NormalizeTitle(title);
        Touch(now);
    }

    /// <summary>Sets where the item comes from. Original content always carries the eduivme license.</summary>
    public void SetSource(ContentSourceKind kind, string? sourceUrl, string? license, DateTime now)
    {
        if (kind == ContentSourceKind.Original)
        {
            SourceKind = kind;
            SourceUrl = null;
            License = OriginalLicense;
        }
        else
        {
            var url = (sourceUrl ?? string.Empty).Trim();
            var text = (license ?? string.Empty).Trim();
            if (url.Length == 0 || url.Length > MaxSourceUrlLength
                || !Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https"))
                throw new BusinessRuleException("Content.SourceUrlInvalid", "Dış kaynaklı içerikte geçerli bir kaynak bağlantısı (http/https) gerekir.");
            if (text.Length == 0 || text.Length > MaxLicenseLength)
                throw new BusinessRuleException("Content.LicenseRequired", $"Dış kaynaklı içerikte lisans 1–{MaxLicenseLength} karakter olmalıdır.");
            SourceKind = kind;
            SourceUrl = url;
            License = text;
        }
        Touch(now);
    }

    /// <summary>Replaces the body of the open draft version.</summary>
    public void EditDraft(int schemaVersion, string body, Guid by, DateTime now)
    {
        var open = OpenVersion;
        if (open is null || open.Status != ContentStatus.Draft)
            throw new BusinessRuleException("Content.NoDraft", "Düzenlenecek taslak sürüm yok; önce yeni bir taslak açın.");
        var canonical = ContentVersion.Canonicalize(body);
        RejectBrokenStructure(Type, schemaVersion, canonical);
        open.ReplaceBody(schemaVersion, canonical, by, now);
        Touch(now);
    }

    /// <summary>Opens a new draft from the latest version. Only one version may be open at a time.</summary>
    public ContentVersion StartNewDraft(Guid by, DateTime now)
    {
        EnsureNotRetired();
        if (OpenVersion is not null)
            throw new BusinessRuleException("Content.DraftAlreadyOpen", "Bu içerikte açık bir sürüm zaten var.");
        var latest = _versions.MaxBy(v => v.VersionNo)!;
        var draft = ContentVersion.Draft(Id, latest.VersionNo + 1, latest.SchemaVersion, latest.Body, by, now);
        _versions.Add(draft);
        Touch(now);
        return draft;
    }

    /// <summary>ADR-004 L4.1: only a published item is offered to the platform; offering again keeps the first date.</summary>
    public void SuggestToPlatform(Guid by, DateTime now)
    {
        if (PublishedVersion is null)
            throw new BusinessRuleException("Content.SuggestNeedsPublished", "Platforma önermeden önce içeriği yayımlayın.");
        SuggestedAt ??= now;
        SuggestedBy ??= by;
        Touch(now);
    }

    public void WithdrawSuggestion(DateTime now)
    {
        SuggestedAt = null;
        SuggestedBy = null;
        Touch(now);
    }

    public void SubmitForReview(Guid by, DateTime now)
    {
        if (OpenVersion is { Status: ContentStatus.Draft })
        {
            var issues = ReviewIssues();
            if (issues.Count > 0)
                throw new ContentBodyRejectedException("Content.NotReadyForReview",
                    $"İncelemeye gönderilmeden önce {issues.Count} eksik tamamlanmalı.", issues);
        }
        MoveOpen(ContentStatus.InReview, now);
        OpenVersion!.MarkSubmitted(by, now);
    }

    /// <summary>Sends the version back to its author with the reviewer's note (kept on the version).</summary>
    public void RequestChanges(Guid by, string? note, DateTime now)
    {
        var text = (note ?? "").Trim();
        if (text.Length is < 5 or > ContentVersion.MaxReviewNoteLength)
            throw new BusinessRuleException("Content.ReviewNoteRequired", $"Geri göndermenin nedenini 5–{ContentVersion.MaxReviewNoteLength} karakterle yazın.");
        EnsureReviewer(by, allowSelfReview: true);
        MoveOpen(ContentStatus.Draft, now);
        OpenVersion!.MarkReviewed(by, text, now);
    }

    /// <summary>
    /// ADR-002 F1 (07.12.2026, "yazar kendi içeriğini onaylayamaz"): whoever wrote, last edited or sent the version cannot
    /// approve it. A one-person team can allow it (Content:Review:AllowSelfApproval); the approval is still recorded.
    /// </summary>
    public void Approve(Guid by, bool allowSelfApproval, string? note, DateTime now)
    {
        EnsureReviewer(by, allowSelfApproval);
        MoveOpen(ContentStatus.Approved, now);
        var text = (note ?? "").Trim();
        OpenVersion!.MarkReviewed(by, text.Length == 0 ? null : text.Length <= ContentVersion.MaxReviewNoteLength ? text
            : throw new BusinessRuleException("Content.ReviewNoteTooLong", $"Not en çok {ContentVersion.MaxReviewNoteLength} karakter olabilir."), now);
    }

    private void EnsureReviewer(Guid by, bool allowSelfReview)
    {
        var open = OpenVersion;
        if (open is null || open.Status != ContentStatus.InReview)
            throw new BusinessRuleException("Content.NotInReview", "İncelemede bekleyen sürüm yok.");
        if (!allowSelfReview && (by == open.CreatedBy || by == open.LastEditedBy || by == open.SubmittedBy))
            throw new BusinessRuleException("Content.SelfReview", "Yazdığınız ya da düzenlediğiniz sürümü onaylayamazsınız; başka bir inceleyici onaylamalı.");
    }

    /// <summary>
    /// Publishes the approved version. Its body is frozen; earlier published versions stay as they were so that
    /// tests pinned to them (contentId@versionNo) keep working.
    /// </summary>
    public ContentVersion Publish(Guid by, DateTime now)
    {
        EnsureNotRetired();
        if (SourceKind == ContentSourceKind.External && (SourceUrl is null || License.Length == 0))
            throw new BusinessRuleException("Content.SourceRequired", "Dış kaynaklı içerik, kaynak bağlantısı ve lisans seçilmeden yayımlanamaz.");
        var open = OpenVersion ?? throw new BusinessRuleException("Content.NothingToPublish", "Yayımlanacak onaylı sürüm yok.");
        open.MarkPublished(by, now);
        PublishedVersionNo = open.VersionNo;
        Touch(now);
        return open;
    }

    /// <summary>Takes the item off the shelf. Its versions stay readable for pinned references.</summary>
    public void Retire(DateTime now)
    {
        EnsureNotRetired();
        if (OpenVersion is { } open)
            throw new BusinessRuleException("Content.RetireWithOpenVersion",
                $"Açık sürüm ({open.VersionNo}, {ContentLifecycle.Label(open.Status)}) varken içerik emekliye ayrılamaz.");
        PublishedVersion?.MarkRetired(now);
        PublishedVersionNo = null;
        IsRetired = true;
        Touch(now);
    }

    private void MoveOpen(ContentStatus to, DateTime now)
    {
        EnsureNotRetired();
        var open = OpenVersion ?? throw new BusinessRuleException("Content.NoOpenVersion", "Açık sürüm yok.");
        open.MoveTo(to, now);
        Touch(now);
    }

    private static ContentClassification Placed(ContentType type, ContentClassification classification)
    {
        var normalized = classification.Normalize();
        if (type is ContentType.Question or ContentType.Stimulus && normalized.LessonId is null)
            throw new BusinessRuleException("Content.LessonRequired", "Soru ve bağlam yazmadan önce en az ders seçilmelidir.");
        return normalized;
    }

    private static void RejectBrokenStructure(ContentType type, int schemaVersion, string canonicalBody)
    {
        var issues = ContentBodies.Check(type, schemaVersion, canonicalBody);
        if (issues.HasStructureIssues)
            throw new ContentBodyRejectedException("Content.BodyStructure", "İçerik gövdesi bu türün şemasına uymuyor.",
                issues.Items.Where(issue => issue.Level == BodyIssueLevel.Structure).ToArray());
    }

    private void Touch(DateTime now)
    {
        UpdatedAt = now;
        Revision++;
    }

    private void EnsureNotRetired()
    {
        if (IsRetired)
            throw new BusinessRuleException("Content.Retired", "Emekliye ayrılmış içerik değiştirilemez.");
    }

    private static string NormalizeTitle(string? title)
    {
        var value = (title ?? string.Empty).Trim();
        return value.Length is > 0 and <= MaxTitleLength
            ? value
            : throw new BusinessRuleException("Content.TitleInvalid", $"İçerik başlığı 1–{MaxTitleLength} karakter olmalıdır.");
    }
}

/// <summary>
/// A numbered snapshot of a content item. The type-specific body is a JSON object with a schema number; its
/// <see cref="ContentHash"/> is the SHA-256 of the canonical form (object keys sorted, no whitespace), so the same
/// content always has the same hash whatever key order the editor sent.
/// </summary>
public sealed class ContentVersion
{
    public const int MaxBodyLength = 1_000_000;

    private ContentVersion() { }

    public Guid Id { get; private set; } = Guid.NewGuid();
    public Guid ContentItemId { get; private set; }
    public int VersionNo { get; private set; }
    public int SchemaVersion { get; private set; }
    public string Body { get; private set; } = "{}";
    public string ContentHash { get; private set; } = string.Empty;
    public ContentStatus Status { get; private set; }
    public Guid CreatedBy { get; private set; }
    public DateTime CreatedAt { get; private set; }
    public DateTime? UpdatedAt { get; private set; }
    public DateTime? PublishedAt { get; private set; }
    public Guid? PublishedBy { get; private set; }
    /// <summary>ADR-002 F1: who last changed the body (the author unless a colleague edited it).</summary>
    public Guid? LastEditedBy { get; private set; }
    public Guid? SubmittedBy { get; private set; }
    public DateTime? SubmittedAt { get; private set; }
    public Guid? ReviewedBy { get; private set; }
    public DateTime? ReviewedAt { get; private set; }
    /// <summary>The reviewer's note: why it went back, or a remark on approval.</summary>
    public string? ReviewNote { get; private set; }
    public const int MaxReviewNoteLength = 2000;

    internal static ContentVersion Draft(Guid itemId, int versionNo, int schemaVersion, string body, Guid by, DateTime now)
    {
        var version = new ContentVersion
        {
            ContentItemId = itemId, VersionNo = versionNo, Status = ContentStatus.Draft, CreatedBy = by, CreatedAt = now
        };
        version.SetBody(schemaVersion, body);
        return version;
    }

    internal void ReplaceBody(int schemaVersion, string body, Guid by, DateTime now)
    {
        SetBody(schemaVersion, body);
        LastEditedBy = by;
        UpdatedAt = now;
    }

    internal void MarkSubmitted(Guid by, DateTime now)
    {
        SubmittedBy = by; SubmittedAt = now;
    }

    internal void MarkReviewed(Guid by, string? note, DateTime now)
    {
        ReviewedBy = by; ReviewedAt = now; ReviewNote = note;
    }

    internal void MoveTo(ContentStatus to, DateTime now)
    {
        if (to == ContentStatus.Published)
            throw new BusinessRuleException("Content.StatusMoveNotAllowed", "Yayım yalnız yayım işlemiyle yapılır.");
        Status = ContentLifecycle.Move(Status, to);
        UpdatedAt = now;
    }

    internal void MarkPublished(Guid by, DateTime now)
    {
        Status = ContentLifecycle.Move(Status, ContentStatus.Published);
        PublishedAt = now;
        PublishedBy = by;
        UpdatedAt = now;
    }

    internal void MarkRetired(DateTime now)
    {
        Status = ContentLifecycle.Move(Status, ContentStatus.Retired);
        UpdatedAt = now;
    }

    private void SetBody(int schemaVersion, string body)
    {
        if (schemaVersion < 1)
            throw new BusinessRuleException("Content.SchemaVersionInvalid", "Şema numarası 1 ya da daha büyük olmalıdır.");
        var canonical = Canonicalize(body);
        SchemaVersion = schemaVersion;
        Body = canonical;
        ContentHash = Hash(canonical);
    }

    /// <summary>Parses the body as a JSON object and writes it back with object keys in ordinal order.</summary>
    public static string Canonicalize(string? body)
    {
        if (string.IsNullOrWhiteSpace(body) || body.Length > MaxBodyLength)
            throw new BusinessRuleException("Content.BodyInvalid", "İçerik gövdesi boş olamaz ve 1 MB'ı aşamaz.");
        JsonNode? node;
        try
        {
            node = JsonNode.Parse(body);
        }
        catch (JsonException)
        {
            throw new BusinessRuleException("Content.BodyInvalid", "İçerik gövdesi geçerli JSON değil.");
        }
        if (node is not JsonObject)
            throw new BusinessRuleException("Content.BodyInvalid", "İçerik gövdesi bir JSON nesnesi olmalıdır.");
        return Sort(node)!.ToJsonString();
    }

    public static string Hash(string canonicalBody) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(canonicalBody)));

    private static JsonNode? Sort(JsonNode? node) => node switch
    {
        JsonObject obj => new JsonObject(obj
            .OrderBy(p => p.Key, StringComparer.Ordinal)
            .Select(p => KeyValuePair.Create(p.Key, Sort(p.Value)))),
        JsonArray array => new JsonArray(array.Select(Sort).ToArray()),
        null => null,
        _ => JsonNode.Parse(node.ToJsonString())
    };
}
