using EduPlatform.Shared.Kernel.Results;
using Identity.Domain.Enums;

namespace Identity.Application.ParentLinks;

/// <summary>
/// Self-service parent links: the student issues a code, the parent requests a link with it and the student
/// approves. A verified link lets the parent read the child's Coaching data (roadmap Y7).
/// </summary>
public interface IParentLinkService
{
    Task<Result<ParentLinkCodeIssued>> CreateCodeAsync(Guid studentUserId, CancellationToken ct);
    /// <summary>
    /// E4 #18/#21: the student's newest unused code that a newer one has not replaced, if any; Expired when its week is over. Only a
    /// hash is stored, so the code itself is shown only when it is created; this says that one exists and until when (Profilim and
    /// a resumed first-login wizard).
    /// </summary>
    Task<Result<ParentLinkCodeStatus?>> GetActiveCodeAsync(Guid studentUserId, CancellationToken ct);
    Task<Result<ParentLinkView>> RequestAsync(Guid parentUserId, string code, ParentRelationship relationship, CancellationToken ct);
    Task<Result<IReadOnlyList<ParentLinkView>>> ListAsync(Guid userId, CancellationToken ct);
    Task<Result> ApproveAsync(Guid studentUserId, Guid linkId, CancellationToken ct);
    Task<Result> RevokeAsync(Guid userId, Guid linkId, CancellationToken ct);
    Task<ParentSummaryRecipientPage> GetWeeklySummaryRecipientsAsync(int pageNumber, int pageSize, CancellationToken ct);
    /// <summary>Roadmap O3: verified links of the given children, and of the given parent (for Coaching messaging).</summary>
    Task<IReadOnlyList<VerifiedParentLink>> GetVerifiedLinksAsync(IReadOnlyCollection<Guid> studentUserIds, Guid? parentUserId, CancellationToken ct);
    /// <summary>V1: the student chooses per product what the parent sees (pending or verified links only).</summary>
    Task<Result> SetProductVisibilityAsync(Guid studentUserId, Guid linkId, bool coaching, bool speedReading, CancellationToken ct, bool? learning = null);
    /// <summary>
    /// V1: may this parent read this child's data of this product? Needs a verified Mother/Father/Guardian link, both users
    /// active, the child's active access to the product and the product left visible. Null means no.
    /// </summary>
    Task<ParentReadAuthorization?> AuthorizeReadAsync(Guid parentUserId, Guid studentUserId, PlatformProduct product, CancellationToken ct);
}

public sealed record ParentLinkCodeIssued(string Code, DateTime ExpiresAt);
/// <summary>E4: the newest unused code without the code itself (it is never shown again); Expired once it can no longer be used.</summary>
public sealed record ParentLinkCodeStatus(DateTime CreatedAt, DateTime ExpiresAt, bool Expired);

public sealed record ParentLinkView(Guid Id, Guid ParentUserId, string ParentName, Guid StudentUserId, string StudentName,
    string Relationship, string Status, DateTime RequestedAt, DateTime? VerifiedAt, IReadOnlyList<ParentLinkProductView> Products);

/// <summary>V1: every product, Coaching first. Product is "Coaching", "SpeedReading" or (ADR-004 L2.4) "Learning".</summary>
public sealed record ParentLinkProductView(string Product, bool StudentHasAccess, bool VisibleToParent);

public sealed record ParentReadAuthorization(Guid RelationshipId, string Relationship);

public sealed record ParentSummaryRecipient(Guid ParentUserId, string ParentEmail, string ParentName, Guid StudentUserId, string StudentName,
    bool CoachingVisible, bool SpeedReadingVisible, bool StudentHasCoaching, bool StudentHasSpeedReading);

/// <summary>V1: tells the other side of a link what happened (outbox, consumed by Notification).</summary>
public interface IParentLinkEventPublisher
{
    Task PublishAsync(EduPlatform.Shared.Contracts.Events.Identity.ParentLinkNotificationV1 message, CancellationToken ct);
}
/// <summary>CoachingVisible: the child uses Coaching and left it visible to this parent (messaging does not depend on it).</summary>
public sealed record VerifiedParentLink(Guid ParentUserId, string ParentName, Guid StudentUserId, string StudentName, string Relationship,
    bool CoachingVisible = false);
public sealed record ParentSummaryRecipientPage(IReadOnlyList<ParentSummaryRecipient> Items, int TotalCount);

public static class ParentLinkErrors
{
    public static readonly Error Forbidden = new("ParentLink.Forbidden", "Bu işlem için öğrenci ya da veli hesabıyla giriş yapmalısın.");
    public static readonly Error InvalidCode = new("ParentLink.InvalidCode", "Kod geçersiz, kullanılmış veya süresi dolmuş. Öğrenciden yeni bir kod iste.");
    public static readonly Error InvalidRelationship = new("ParentLink.InvalidRelationship", "Yakınlık olarak anne, baba ya da vasi seçilmelidir.");
    public static readonly Error AlreadyLinked = new("ParentLink.AlreadyLinked", "Bu öğrenciyle zaten bir bağlantın ya da bekleyen bir isteğin var.");
    public static readonly Error NotFound = new("ParentLink.NotFound", "Veli bağlantısı bulunamadı.");
    public static readonly Error NotPending = new("ParentLink.NotPending", "Bu bağlantı onay beklemiyor.");
}
