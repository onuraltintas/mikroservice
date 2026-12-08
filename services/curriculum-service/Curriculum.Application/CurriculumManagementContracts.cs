namespace Curriculum.Application;

/// <summary>The kinds of the "Müfredat Yönetimi" tree (the same names Koçluk's screen used).</summary>
public static class CurriculumKinds
{
    public const string Exams = "exams";
    public const string Programs = "programs";
    public const string ProgramTopics = "programTopics";
    public const string Lessons = "lessons";
    public const string Units = "units";
    public const string Topics = "topics";
    public const string Outcomes = "outcomes";
    public static readonly IReadOnlyList<string> All = [Exams, Programs, ProgramTopics, Lessons, Units, Topics, Outcomes];
}

/// <summary>
/// Creates or edits a node. Since 07.12.2026 topic minutes and yield weight are curriculum data too: for a topic,
/// <see cref="YieldWeight"/> set means both study fields are sent (minutes may be null). <see cref="Fingerprint"/> is the
/// one <see cref="CurriculumNode"/> showed (edits only).
/// </summary>
public sealed record CurriculumSaveRequest(string Name, string Reason, string? Fingerprint = null, Guid? ParentId = null,
    int? GradeNumber = null, string? ExamCode = null, int? DisplayOrder = null, string? Code = null, Guid? OfficialTopicId = null,
    int? SourcePage = null, string? Notes = null, bool MoveParentOutcomes = false, int? AcademicYearStart = null, int? AcademicYearEnd = null,
    string? SourceUrl = null, string? DocumentSha256 = null, string? ScopeEvidenceUrl = null, int? OutcomeCount = null, int? LessonPeriods = null,
    Guid? CurriculumVersionId = null, string? SourceKind = null, Guid? ParentOutcomeId = null, int? EstimatedMinutes = null,
    int? YieldWeight = null);

public sealed record CurriculumExamSessionView(Guid Id, DateOnly Date, string Label, DateOnly? ApplicationStart, DateOnly? ApplicationEnd);

public sealed record CurriculumExamSessionsView(Guid ExamId, string ExamCode, IReadOnlyList<CurriculumExamSessionView> Sessions, long? ChangeSet = null);

/// <summary>An exam's sittings, replaced as a whole (decision 07.12.2026: the exam calendar lives with the exam).</summary>
public sealed record CurriculumExamSessionInput(Guid? Id, DateOnly Date, string Label, DateOnly? ApplicationStart, DateOnly? ApplicationEnd);

public sealed record CurriculumExamSessionsRequest(IReadOnlyList<CurriculumExamSessionInput> Sessions, string Reason);

/// <param name="Copy">
/// For units and topics: false moves the node itself (same ids, so Koçluk's study records follow it); true leaves a deactivated
/// node where it was and creates a copy at the destination (study records keep pointing at the old place). The admin chooses;
/// the curriculum service does not look at Koçluk's study records.
/// </param>
public sealed record CurriculumMoveRequest(Guid? DestinationId, string Fingerprint, string Reason, Guid? SourceTopicId = null, bool Copy = false);

public sealed record CurriculumStatusRequest(string Fingerprint, string Reason, bool IsActive);

public sealed record CurriculumChildrenQuery(string Kind = CurriculumKinds.Exams, Guid? ParentId = null, string? Search = null, int Page = 1,
    bool All = false, string? Level = null, string? ExamCode = null, Guid? LessonId = null, bool? Active = null, int? PageSize = null);

public sealed record CurriculumMapping(Guid TopicId, string Path, string Status, string Evidence);

public sealed record CurriculumSourceId(string Source, string SourceId);

public sealed record CurriculumNode
{
    public string Kind { get; init; } = "";
    public Guid Id { get; init; }
    public string Name { get; init; } = "";
    public Guid? ParentId { get; init; }
    public string? ParentKind { get; init; }
    public bool IsActive { get; init; }
    public int? DisplayOrder { get; init; }
    public int? GradeNumber { get; init; }
    public string? ExamCode { get; init; }
    public string? Code { get; init; }
    public Guid? OfficialTopicId { get; init; }
    public Guid? ParentOutcomeId { get; init; }
    public int? SourcePage { get; init; }
    public string? Notes { get; init; }
    public string? SourceKind { get; init; }
    public string? SourceUrl { get; init; }
    public Guid? CurriculumVersionId { get; init; }
    public int? AcademicYearStart { get; init; }
    public int? AcademicYearEnd { get; init; }
    public string? DocumentSha256 { get; init; }
    public string? ScopeEvidenceUrl { get; init; }
    public int? OutcomeCount { get; init; }
    public int? LessonPeriods { get; init; }
    public int? PendingLinkCount { get; init; }
    public int? EstimatedMinutes { get; init; }
    public int? YieldWeight { get; init; }
    public string Path { get; init; } = "";
    /// <summary>Changes whenever the node or its links change; an edit must send the one it was shown.</summary>
    public string Fingerprint { get; init; } = "";
    public IReadOnlyList<CurriculumMapping> Mappings { get; init; } = [];
    public IReadOnlyList<CurriculumSourceId> SourceIds { get; init; } = [];
    /// <summary>The change set an edit was recorded in; null on reads.</summary>
    public long? ChangeSet { get; init; }
}

public sealed record CurriculumPage(IReadOnlyList<CurriculumNode> Items, int Total, int Page, int PageSize);

/// <summary>A conflict the admin resolves by reopening the record (HTTP 409): it changed, or the change would break a rule of its links.</summary>
public sealed class CurriculumConflictException(string code, string message) : Exception(message)
{
    public string Code { get; } = code;
}

/// <summary>"Müfredat Yönetimi" (ADR-003, step 4b): the tree's nodes; every edit is recorded as one change set.</summary>
public interface ICurriculumManagement
{
    Task<CurriculumPage> ChildrenAsync(CurriculumChildrenQuery query, CancellationToken cancellationToken);
    Task<CurriculumNode> GetAsync(string kind, Guid id, CancellationToken cancellationToken);
    Task<CurriculumNode> SaveAsync(string kind, Guid? id, CurriculumSaveRequest request, Guid user, CancellationToken cancellationToken);
    Task<CurriculumNode> MoveAsync(string kind, Guid id, CurriculumMoveRequest request, Guid user, CancellationToken cancellationToken);
    Task<CurriculumNode> SetActiveAsync(string kind, Guid id, CurriculumStatusRequest request, Guid user, CancellationToken cancellationToken);
}

// ---------------------------------------------------------------- step 4b, second part: links, sources, YKS scopes, bulk status

public sealed record CurriculumLinkQuery(string? Status = "pending", string? ExamCode = null, Guid? LessonId = null, string? Source = null,
    string? Search = null, int Page = 1, int PageSize = 50);

public sealed record CurriculumLinkRow(Guid TopicId, string TopicPath, string LessonName, string? ExamCode, Guid OutcomeId, string OutcomeCode,
    string OutcomeText, string Evidence, string Source, string Status, DateTime? ReviewedAt);

public sealed record CurriculumLinkPage(IReadOnlyList<CurriculumLinkRow> Items, int TotalCount);

public sealed record CurriculumLinkKey(Guid TopicId, Guid OutcomeId);

/// <param name="Decision">approve, unapprove (back to the queue) or reject.</param>
public sealed record CurriculumLinkReviewRequest(IReadOnlyList<CurriculumLinkKey> Items, string Decision, string Reason);

public sealed record CurriculumSkip(Guid Id, Guid? OtherId, string Reason);

/// <param name="ChangeSet">The change set that recorded the changes; null when nothing changed.</param>
public sealed record CurriculumBatchResult(int Changed, IReadOnlyList<CurriculumSkip> Skipped, long? ChangeSet);

public sealed record CurriculumOutcomeTopic(Guid TopicId, string TopicPath, string Status, bool IsActive);

public sealed record CurriculumOutcomeSourceRequest(string? SourceUrl, IReadOnlyList<CurriculumSourceId>? SourceIds, string Reason);

public sealed record CurriculumOutcomeSourceView(Guid OutcomeId, string SourceKind, string? SourceUrl, IReadOnlyList<CurriculumSourceId> SourceIds,
    long? ChangeSet = null);

public sealed record CurriculumYksScopeItem(string ScoreType, string TestCode, string ExamCode, string? ForeignLanguage, IReadOnlyList<Guid>? ExcludedOutcomeIds);

public sealed record CurriculumYksScopeRequest(IReadOnlyList<CurriculumYksScopeItem> Scopes, string Reason);

public sealed record CurriculumYksScopeView(IReadOnlyList<CurriculumYksScopeItem> Scopes, long? ChangeSet = null);

public sealed record CurriculumYksTestCode(string Code, string ExamCode, string Label);

/// <param name="Kind">exams, lessons, units, topics or outcomes.</param>
public sealed record CurriculumBulkStatusRequest(string Kind, IReadOnlyList<Guid> Ids, bool Active, bool IncludeDescendants, string Reason);

public sealed record CurriculumVersionView(Guid Id, string Code, string Name, string VersionLabel, int ValidFromYear, int ValidToYear, string Source,
    string? SourceUrl, bool IsPublished, int LessonCount, string Fingerprint, long? ChangeSet = null);

/// <summary>A new curriculum version for 1–500 lessons that have none yet (Koçluk's "Ders programları").</summary>
public sealed record CurriculumVersionCreateRequest(string Code, string Name, string VersionLabel, int ValidFromYear, int ValidToYear, string Source,
    string? SourceUrl, IReadOnlyList<Guid> LessonIds, string Reason);

public sealed record CurriculumVersionPublishRequest(string Fingerprint, bool IsPublished, string Reason);

/// <summary>"Müfredat Yönetimi" tools moved from Koçluk (CoachingCatalogAdminToolsService), curriculum data only.</summary>
// ---------------------------------------------------------------- ADR-003 A4a: duration estimates, topic study fields, quality

/// <param name="TopicShares">The estimate's split over the outcome's approved topics; null takes the latest published split, rescaled.</param>
public sealed record CurriculumEstimateRequest(int LearningMinutes, int PracticeMinutes, int CheckMinutes, string? Confidence, string? Evidence,
    string? Reason, IReadOnlyList<CurriculumEstimateShareInput>? TopicShares = null);
public sealed record CurriculumEstimateShareInput(Guid TopicId, int LearningMinutes, int PracticeMinutes, int CheckMinutes, string? ScopeDescription);
public sealed record CurriculumEstimatePublicationRequest(bool IsPublished, string? Reason);
public sealed record CurriculumEstimateShareView(Guid TopicId, string TopicPath, int LearningMinutes, int PracticeMinutes, int CheckMinutes,
    string ScopeDescription);
public sealed record CurriculumEstimateView(Guid Id, int Number, int LearningMinutes, int PracticeMinutes, int CheckMinutes, string Method,
    string Confidence, string Evidence, DateTime? ReviewedAt, bool IsPublished, IReadOnlyList<CurriculumEstimateShareView> Shares);
public sealed record CurriculumEstimatesView(Guid OutcomeId, IReadOnlyList<CurriculumEstimateView> Estimates, long? ChangeSet = null);

/// <param name="ExpectedMinutes">What the screen showed (the edit is skipped as a conflict when the topic changed meanwhile).</param>
public sealed record CurriculumTopicPatchItem(Guid Id, int? ExpectedMinutes, int ExpectedYieldWeight, int? EstimatedMinutes, int? YieldWeight);
public sealed record CurriculumTopicPatchRequest(IReadOnlyList<CurriculumTopicPatchItem>? Items, string? Reason);

public sealed record CurriculumQualityLesson(Guid LessonId, string LessonName, string? ExamCode, IReadOnlyDictionary<string, int> Counts);
public sealed record CurriculumQualityItem(Guid TopicId, string TopicPath, string Issue);
public sealed record CurriculumQualityReport(IReadOnlyDictionary<string, int> Counts, IReadOnlyList<CurriculumQualityLesson> Lessons,
    IReadOnlyList<CurriculumQualityItem> Items, int TotalCount);

public interface ICurriculumTools
{
    /// <summary>An outcome's duration estimates, newest first, with their topic shares.</summary>
    Task<CurriculumEstimatesView> EstimatesAsync(Guid outcomeId, CancellationToken cancellationToken);
    /// <summary>A new reviewed estimate (not published); numbers follow the outcome's last one.</summary>
    Task<CurriculumEstimatesView> CreateEstimateAsync(Guid outcomeId, CurriculumEstimateRequest request, Guid user, CancellationToken cancellationToken);
    /// <summary>Publishes or withdraws an estimate; estimates are never deleted (plans keep the ids they used).</summary>
    Task<CurriculumEstimatesView> SetEstimatePublicationAsync(Guid outcomeId, Guid estimateId, CurriculumEstimatePublicationRequest request, Guid user,
        CancellationToken cancellationToken);
    /// <summary>Minutes and yield weight of up to 200 topics; a topic changed meanwhile is skipped.</summary>
    Task<CurriculumBatchResult> PatchTopicsAsync(CurriculumTopicPatchRequest request, Guid user, CancellationToken cancellationToken);
    Task<CurriculumQualityReport> QualityAsync(string? examCode, Guid? lessonId, string? issue, int page, int pageSize, CancellationToken cancellationToken);
    /// <summary>The whole report as a CSV for spreadsheets (UTF-8 with BOM, semicolons).</summary>
    Task<byte[]> QualityCsvAsync(string? examCode, Guid? lessonId, string? issue, CancellationToken cancellationToken);

    Task<CurriculumLinkPage> LinksAsync(CurriculumLinkQuery query, CancellationToken cancellationToken);
    Task<IReadOnlyList<string>> LinkSourcesAsync(CancellationToken cancellationToken);
    Task<CurriculumBatchResult> ReviewLinksAsync(CurriculumLinkReviewRequest request, Guid user, CancellationToken cancellationToken);
    Task<IReadOnlyList<CurriculumOutcomeTopic>> OutcomeTopicsAsync(Guid outcomeId, CancellationToken cancellationToken);
    Task<CurriculumOutcomeSourceView> OutcomeSourceAsync(Guid outcomeId, CancellationToken cancellationToken);
    Task<CurriculumOutcomeSourceView> SaveOutcomeSourceAsync(Guid outcomeId, CurriculumOutcomeSourceRequest request, Guid user, CancellationToken cancellationToken);
    Task<IReadOnlyList<CurriculumYksTestCode>> YksTestCodesAsync(CancellationToken cancellationToken);
    Task<CurriculumYksScopeView> YksScopesAsync(Guid topicId, CancellationToken cancellationToken);
    Task<CurriculumYksScopeView> SaveYksScopesAsync(Guid topicId, CurriculumYksScopeRequest request, Guid user, CancellationToken cancellationToken);
    Task<CurriculumBatchResult> BulkStatusAsync(CurriculumBulkStatusRequest request, Guid user, CancellationToken cancellationToken);
    Task<CurriculumExamSessionsView> ExamSessionsAsync(Guid examId, CancellationToken cancellationToken);
    /// <summary>Replaces an exam's sittings: kept ids are updated in place, new ones added, missing ones removed.</summary>
    Task<CurriculumExamSessionsView> SaveExamSessionsAsync(Guid examId, CurriculumExamSessionsRequest request, Guid user, CancellationToken cancellationToken);
    Task<IReadOnlyList<CurriculumVersionView>> VersionsAsync(CancellationToken cancellationToken);
    Task<CurriculumVersionView> CreateVersionAsync(CurriculumVersionCreateRequest request, Guid user, CancellationToken cancellationToken);
    Task<CurriculumVersionView> PublishVersionAsync(Guid id, CurriculumVersionPublishRequest request, Guid user, CancellationToken cancellationToken);
}
