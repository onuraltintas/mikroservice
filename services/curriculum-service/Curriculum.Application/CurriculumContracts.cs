namespace Curriculum.Application;

public sealed record ExamResponse(Guid Id, string Code, string Name, int DisplayOrder, bool IsActive);

/// <param name="SourceId">The lesson's id at its source (ADR-003 B3.4: Koçluk shows a YÖKDİL student their own field's lesson).</param>
public sealed record LessonResponse(Guid Id, string Name, int? GradeNumber, string? ExamCode, Guid? CurriculumVersionId, bool IsActive,
    string SourceId);

/// <summary>A curriculum programme (ADR-003 B3.4: Koçluk picks the published one valid for the student's academic year).</summary>
public sealed record CurriculumVersionResponse(Guid Id, string Code, string Name, string VersionLabel, int ValidFromYear, int ValidToYear,
    string Source, string? SourceUrl, bool IsPublished);

public sealed record TopicNode(Guid Id, string Name, int? DisplayOrder, bool IsActive, IReadOnlyList<TopicNode> Children);

public sealed record UnitNode(Guid Id, string Name, int? DisplayOrder, bool IsActive, IReadOnlyList<TopicNode> Topics);

/// <summary>A lesson with its units and topics: upper topics with their study topics underneath, in display order.</summary>
public sealed record LessonTreeResponse(LessonResponse Lesson, IReadOnlyList<UnitNode> Units);

public sealed record OutcomeResponse(Guid Id, string Code, string Name, Guid? ParentOutcomeId, string SourceKind, bool IsArchived);

/// <summary>One publication of the tree, as read copies receive it (ADR-003, decision 5).</summary>
public sealed record ChangeSetResponse(long Sequence, DateTime PublishedAt, string Summary, string Payload);

/// <summary>
/// Everything a consumer needs about one lesson, in one answer: its tree, the outcomes of its programmes, the approved
/// topic–outcome links, YKS scopes and programme bindings. Koçluk plans with it; <see cref="Sequence"/> is the last
/// change set, so a consumer's cache can tell whether it is current (ADR-003, 07.12.2026: no copies, ask and cache).
/// </summary>
public sealed record LessonBundle(
    LessonResponse Lesson,
    IReadOnlyList<BundleUnit> Units,
    IReadOnlyList<BundleTopic> Topics,
    IReadOnlyList<BundleEdition> Editions,
    IReadOnlyList<BundleOutcome> Outcomes,
    IReadOnlyList<BundleLink> Links,
    IReadOnlyList<BundleYksScope> YksScopes,
    IReadOnlyList<BundleEstimate> Estimates,
    IReadOnlyList<BundleShare> Shares,
    long Sequence);

public sealed record BundleUnit(Guid Id, string Name, int? DisplayOrder, bool IsActive);

public sealed record BundleTopic(Guid Id, Guid UnitId, Guid? ParentId, string Name, int? DisplayOrder, bool IsActive, int? EstimatedMinutes,
    int YieldWeight);

/// <summary>A duration estimate of one of the bundle's outcomes (published or not; consumers choose).</summary>
public sealed record BundleEstimate(Guid Id, Guid OutcomeId, int Number, int LearningMinutes, int PracticeMinutes, int CheckMinutes, string Method,
    string Confidence, bool IsPublished);

/// <summary>The part of an estimate that falls on a topic: every share of the bundle's topics and of its outcomes' estimates.</summary>
public sealed record BundleShare(Guid TopicId, Guid OutcomeId, Guid EstimateId, int LearningMinutes, int PracticeMinutes, int CheckMinutes,
    string ScopeDescription);

/// <summary>One sitting of an exam, with the exam's code.</summary>
public sealed record ExamSessionResponse(Guid Id, Guid ExamId, string ExamCode, DateOnly Date, string Label, DateOnly? ApplicationStart,
    DateOnly? ApplicationEnd);

/// <param name="IsBound">True: the programme is bound to the lesson; false: the edition of a linked outcome only (ADR-003 B3.4: consumers
/// check whether such an outcome's programme fits the lesson and the academic year).</param>
public sealed record BundleEdition(Guid Id, string Code, string ExamCode, int? GradeNumber, string SubjectName, int AcademicYearStart, int AcademicYearEnd,
    bool IsBound);

/// <summary>ADR-003 B3.4: outcomes and duration estimates by id (a plan's saved links name them).</summary>
public sealed record OutcomeResolveRequest(IReadOnlyList<Guid>? OutcomeIds, IReadOnlyList<Guid>? EstimateIds);
public sealed record ResolvedOutcome(Guid Id, string Code, string Name, int DisplayOrder, bool IsArchived);
/// <param name="HasShares">The estimate is split over topics (a topic's part is its own; otherwise the estimate is global).</param>
public sealed record ResolvedEstimate(Guid Id, Guid OutcomeId, int Number, int TotalMinutes, bool IsPublished, bool HasShares);
public sealed record OutcomeResolveResponse(IReadOnlyList<ResolvedOutcome> Outcomes, IReadOnlyList<ResolvedEstimate> Estimates);

/// <param name="SourceKind">Official or a supplement (ADR-003 B3.4: the student's outcome list shows it).</param>
/// <param name="LessonPeriods">The official topic's lesson periods (shown with the outcome).</param>
public sealed record BundleOutcome(Guid Id, Guid EditionId, Guid OfficialTopicId, Guid? ParentOutcomeId, string Code, string Name,
    int DisplayOrder, bool IsArchived, string SourceKind, int? LessonPeriods);

/// <summary>An approved topic–outcome link (pending and rejected links are not given to consumers).</summary>
public sealed record BundleLink(Guid TopicId, Guid OutcomeId);

public sealed record BundleYksScope(Guid TopicId, string ExamCode, string ScoreType, string TestCode, string? ForeignLanguage,
    IReadOnlyList<Guid> ExcludedOutcomeIds);

/// <summary>A curriculum node as other services see it: its kind, code, name, whether it is in use and where it sits.</summary>
/// <param name="Kind">lesson, unit, topic or outcome.</param>
/// <param name="Path">Human-readable place, e.g. "TYT Matematik › Sayılar › Temel Kavramlar".</param>
public sealed record ResolvedNode(Guid Id, string Kind, string? Code, string Name, bool IsActive, string Path, Guid? LessonId,
    int? GradeNumber, string? ExamCode, Guid? ParentOutcomeId);

public sealed record ResolveRequest(IReadOnlyList<Guid>? Ids);

/// <summary>A place in the curriculum that another service wants to store (a question's lesson, unit, topic, outcomes).</summary>
public sealed record PlacementRequest(Guid? LessonId, Guid? UnitId, Guid? TopicId, IReadOnlyList<Guid>? OutcomeIds);

/// <param name="Field">lesson, unit, topic or outcomes[i].</param>
/// <param name="Blocking">True: the choice is wrong (unknown, or not under the chosen parent) and must not be stored.
/// False: the node exists in the right place but is no longer in use (passive, archived).</param>
public sealed record PlacementIssue(string Field, string Code, string Message, bool Blocking);

public sealed record PlacementResponse(bool Valid, IReadOnlyList<PlacementIssue> Issues, IReadOnlyList<ResolvedNode> Nodes);

public interface ICurriculumReader
{
    public const int MaxResolve = 500;

    /// <summary>The lesson's bundle; null when there is no such lesson.</summary>
    Task<LessonBundle?> GetLessonBundleAsync(Guid lessonId, CancellationToken cancellationToken);

    /// <summary>Every exam's sittings, by exam then date.</summary>
    Task<IReadOnlyList<ExamSessionResponse>> ListExamSessionsAsync(CancellationToken cancellationToken);

    /// <summary>The last change-set sequence (0 before the first one).</summary>
    Task<long> CurrentSequenceAsync(CancellationToken cancellationToken);

    /// <summary>The nodes with these ids; ids that are not a lesson, unit, topic or outcome are left out.</summary>
    Task<IReadOnlyList<ResolvedNode>> ResolveAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken);

    /// <summary>
    /// Checks that a placement fits the tree: the unit is the lesson's, the topic is the unit's and the lesson's, and each
    /// outcome has an approved link to the topic, a topic above it or one below it (or, with no topic, to a topic of the
    /// lesson); a sub-outcome may also stand on its parent's link. The single place these rules live (ADR-003 amendment,
    /// 07.12.2026: other services ask, they don't copy).
    /// </summary>
    Task<PlacementResponse> CheckPlacementAsync(PlacementRequest request, CancellationToken cancellationToken);

    Task<IReadOnlyList<ExamResponse>> ListExamsAsync(CancellationToken cancellationToken);
    Task<IReadOnlyList<LessonResponse>> ListLessonsAsync(string? examCode, int? gradeNumber, CancellationToken cancellationToken);
    Task<IReadOnlyList<CurriculumVersionResponse>> ListVersionsAsync(CancellationToken cancellationToken);
    /// <summary>At most <see cref="MaxResolve"/> of each; unknown ids are left out.</summary>
    Task<OutcomeResolveResponse> ResolveOutcomesAsync(OutcomeResolveRequest request, CancellationToken cancellationToken);
    Task<LessonTreeResponse?> GetLessonTreeAsync(Guid lessonId, CancellationToken cancellationToken);
    /// <summary>The outcomes linked to a topic by an approved link; null when the topic does not exist.</summary>
    Task<IReadOnlyList<OutcomeResponse>?> ListTopicOutcomesAsync(Guid topicId, CancellationToken cancellationToken);
    /// <summary>Change sets after <paramref name="afterSequence"/>, oldest first, at most <paramref name="limit"/>.</summary>
    Task<IReadOnlyList<ChangeSetResponse>> ListChangeSetsAsync(long afterSequence, int limit, CancellationToken cancellationToken);

    /// <summary>
    /// The whole curriculum as one JSON document in the curriculum-import/v1 format, with the last change-set sequence, read in
    /// one read-only snapshot. Read copies compare against it in shadow mode (ADR-003, step 3).
    /// </summary>
    Task<string> GetSnapshotJsonAsync(CancellationToken cancellationToken);
}
