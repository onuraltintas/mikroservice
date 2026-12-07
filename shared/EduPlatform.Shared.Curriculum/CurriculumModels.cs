namespace EduPlatform.Shared.Curriculum;

// The read models of curriculum-service's service routes (/internal/curriculum/v1). curriculum-service owns the data;
// these are only the shapes its answers come in (ADR-003, 07.12.2026: one source, no copies).

public sealed record CurriculumExam(Guid Id, string Code, string Name, int DisplayOrder, bool IsActive);

public sealed record CurriculumLesson(Guid Id, string Name, int? GradeNumber, string? ExamCode, Guid? CurriculumVersionId, bool IsActive);

/// <summary>A node by id: lesson, unit, topic or outcome, with its human-readable path.</summary>
public sealed record CurriculumNode(Guid Id, string Kind, string? Code, string Name, bool IsActive, string Path, Guid? LessonId,
    int? GradeNumber, string? ExamCode, Guid? ParentOutcomeId);

public sealed record CurriculumPlacement(Guid? LessonId, Guid? UnitId, Guid? TopicId, IReadOnlyList<Guid> OutcomeIds);

/// <param name="Blocking">True: the place is wrong and must not be stored. False: right place, node no longer in use.</param>
public sealed record CurriculumPlacementIssue(string Field, string Code, string Message, bool Blocking);

public sealed record CurriculumPlacementCheck(bool Valid, IReadOnlyList<CurriculumPlacementIssue> Issues, IReadOnlyList<CurriculumNode> Nodes);

/// <summary>Everything about one lesson in one consistent answer; what planning needs.</summary>
public sealed record CurriculumLessonBundle(
    CurriculumLesson Lesson,
    IReadOnlyList<CurriculumBundleUnit> Units,
    IReadOnlyList<CurriculumBundleTopic> Topics,
    IReadOnlyList<CurriculumBundleEdition> Editions,
    IReadOnlyList<CurriculumBundleOutcome> Outcomes,
    IReadOnlyList<CurriculumBundleLink> Links,
    IReadOnlyList<CurriculumBundleYksScope> YksScopes,
    IReadOnlyList<CurriculumBundleEstimate> Estimates,
    IReadOnlyList<CurriculumBundleShare> Shares,
    long Sequence);

public sealed record CurriculumBundleUnit(Guid Id, string Name, int? DisplayOrder, bool IsActive);

public sealed record CurriculumBundleTopic(Guid Id, Guid UnitId, Guid? ParentId, string Name, int? DisplayOrder, bool IsActive,
    int? EstimatedMinutes, int YieldWeight);

public sealed record CurriculumBundleEstimate(Guid Id, Guid OutcomeId, int Number, int LearningMinutes, int PracticeMinutes, int CheckMinutes,
    string Method, string Confidence, bool IsPublished)
{
    public int TotalMinutes => LearningMinutes + PracticeMinutes + CheckMinutes;
}

public sealed record CurriculumBundleShare(Guid TopicId, Guid OutcomeId, Guid EstimateId, int LearningMinutes, int PracticeMinutes, int CheckMinutes,
    string ScopeDescription)
{
    public int TotalMinutes => LearningMinutes + PracticeMinutes + CheckMinutes;
}

public sealed record CurriculumExamSession(Guid Id, Guid ExamId, string ExamCode, DateOnly Date, string Label, DateOnly? ApplicationStart,
    DateOnly? ApplicationEnd);

public sealed record CurriculumBundleEdition(Guid Id, string Code, string ExamCode, int? GradeNumber, string SubjectName,
    int AcademicYearStart, int AcademicYearEnd);

public sealed record CurriculumBundleOutcome(Guid Id, Guid EditionId, Guid OfficialTopicId, Guid? ParentOutcomeId, string Code, string Name,
    int DisplayOrder, bool IsArchived);

/// <summary>An approved topic–outcome link.</summary>
public sealed record CurriculumBundleLink(Guid TopicId, Guid OutcomeId);

public sealed record CurriculumBundleYksScope(Guid TopicId, string ExamCode, string ScoreType, string TestCode, string? ForeignLanguage,
    IReadOnlyList<Guid> ExcludedOutcomeIds);

/// <summary>curriculum-service could not answer and nothing usable was cached; the caller decides what to show.</summary>
public sealed class CurriculumUnavailableException(string message, Exception? inner = null) : Exception(message, inner)
{
    public const string DefaultMessage = "Müfredat servisine şu an ulaşılamıyor. Biraz sonra yeniden deneyin.";

    public CurriculumUnavailableException(Exception? inner = null) : this(DefaultMessage, inner) { }
}
