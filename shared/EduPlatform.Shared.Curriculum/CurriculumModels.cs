namespace EduPlatform.Shared.Curriculum;

// The read models of curriculum-service's service routes (/internal/curriculum/v1). curriculum-service owns the data;
// these are only the shapes its answers come in (ADR-003, 07.12.2026: one source, no copies).

public sealed record CurriculumExam(Guid Id, string Code, string Name, int DisplayOrder, bool IsActive);

/// <param name="SourceId">The lesson's id at its source (a YÖKDİL lesson's field code, e.g. YOKDIL_SAGLIK).</param>
public sealed record CurriculumLesson(Guid Id, string Name, int? GradeNumber, string? ExamCode, Guid? CurriculumVersionId, bool IsActive,
    string? SourceId = null);

/// <summary>A curriculum programme with the academic years it is valid for.</summary>
public sealed record CurriculumVersionInfo(Guid Id, string Code, string Name, string VersionLabel, int ValidFromYear, int ValidToYear,
    string Source, string? SourceUrl, bool IsPublished);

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

/// <param name="IsBound">True: the programme is bound to the lesson; false: only the programme of a linked outcome.</param>
public sealed record CurriculumBundleEdition(Guid Id, string Code, string ExamCode, int? GradeNumber, string SubjectName,
    int AcademicYearStart, int AcademicYearEnd, bool IsBound = true);

/// <summary>ADR-003 B3.4: an outcome by id (a plan's saved link names it).</summary>
public sealed record CurriculumResolvedOutcome(Guid Id, string Code, string Name, int DisplayOrder, bool IsArchived);

/// <param name="HasShares">The estimate is split over topics (a topic's part is its own; otherwise the estimate is global).</param>
public sealed record CurriculumResolvedEstimate(Guid Id, Guid OutcomeId, int Number, int TotalMinutes, bool IsPublished, bool HasShares);

public sealed record CurriculumOutcomeDetails(IReadOnlyList<CurriculumResolvedOutcome> Outcomes, IReadOnlyList<CurriculumResolvedEstimate> Estimates);

/// <param name="SourceKind">Official or a supplement.</param>
/// <param name="LessonPeriods">The official topic's lesson periods.</param>
public sealed record CurriculumBundleOutcome(Guid Id, Guid EditionId, Guid OfficialTopicId, Guid? ParentOutcomeId, string Code, string Name,
    int DisplayOrder, bool IsArchived, string SourceKind = "Official", int? LessonPeriods = null);

/// <summary>An approved topic–outcome link.</summary>
public sealed record CurriculumBundleLink(Guid TopicId, Guid OutcomeId);

public sealed record CurriculumBundleYksScope(Guid TopicId, string ExamCode, string ScoreType, string TestCode, string? ForeignLanguage,
    IReadOnlyList<Guid> ExcludedOutcomeIds);

/// <summary>curriculum-service could not answer and nothing usable was cached; the caller decides what to show.</summary>
/// <summary>
/// The curriculum service refused the request (400 / 404 / 409) with its own code and Turkish message, e.g. a wizard list asked
/// without a city ("Şehri seç."). The caller shows the message; it is not an outage.
/// </summary>
public sealed class CurriculumRejectedException(int status, string code, string message) : Exception(message)
{
    public int Status { get; } = status;
    public string Code { get; } = code;
}

public sealed class CurriculumUnavailableException(string message, Exception? inner = null) : Exception(message, inner)
{
    public const string DefaultMessage = "Müfredat servisine şu an ulaşılamıyor. Biraz sonra yeniden deneyin.";

    public CurriculumUnavailableException(Exception? inner = null) : this(DefaultMessage, inner) { }
}

// Targets and placement (ADR-003 B2).

public sealed record CurriculumExamFormatSection(string Code, string Name, int QuestionCount);

public sealed record CurriculumExamFormat(string Code, string Name, int WrongAnswerDivisor, IReadOnlyList<CurriculumExamFormatSection> Sections);

public sealed record CurriculumScoreType(string Code, string Name, string Group, IReadOnlyList<string> Exams, decimal MinScore, decimal MaxScore,
    bool UsesDiplomaGrade, bool RanksRequired);

public sealed record CurriculumScoreModelCoefficient(string Exam, string Section, decimal Coefficient);

public sealed record CurriculumScoreModelRank(decimal Score, int Rank, decimal? Percentile);

public sealed record CurriculumScoreModel(Guid Id, int Year, string ScoreType, string Name, decimal BaseScore, decimal DiplomaWeight,
    decimal UncertaintyShare, decimal? UncertaintyCap, IReadOnlyList<CurriculumScoreModelCoefficient> Coefficients,
    IReadOnlyList<CurriculumScoreModelRank> Ranks, DateTime ImportedAt);

public sealed record CurriculumTargetProgram(Guid Id, string Source, string? ProgramCode, string UniversityName, string Name, string? FacultyName,
    string? ProgramType, string? ScoreType, string? City, string? District, string? InstitutionType, string? Language, string? Scholarship,
    string? EducationType, int? Quota, int? Placed, decimal? MinimumScore, decimal? MaximumScore, int? Rank, decimal? Percentile,
    int? CatalogYear, int? ScoreYear, string? PlacementStage, string? SourceUrl, bool IsActive, bool OpenToEveryone);

public sealed record CurriculumTargetSchool(Guid Id, string Source, string SourceId, string Name, string City, string District, string? ProvinceId,
    string? DistrictId, string? InstitutionType, string? Language, string? Field, int? Quota, decimal? MinimumScore, decimal? Percentile,
    int? ScoreYear, bool IsActive, int? Rank = null, int? CatalogYear = null, string? PlacementStage = null);

public sealed record CurriculumTargetPage<T>(IReadOnlyList<T> Items, int Total, int Page, int PageSize);

public sealed record CurriculumTargets(IReadOnlyList<CurriculumTargetProgram> Programs, IReadOnlyList<CurriculumTargetSchool> Schools);

public sealed record CurriculumProgramSearch(string? Search = null, string? ScoreType = null, string? City = null, string? District = null,
    string? University = null, string? ProgramType = null, string? InstitutionType = null, string? Language = null, decimal? MinScore = null,
    decimal? MaxScore = null, decimal? MaxPercentile = null, bool? Active = true, bool OpenToEveryone = true, string? Sort = null, int Page = 1,
    int PageSize = 50, int? ScoreYear = null);

public sealed record CurriculumSchoolSearch(string? Search = null, string? City = null, string? District = null, string? ProvinceId = null,
    string? DistrictId = null, bool? Active = true, int Page = 1, int PageSize = 50);

public sealed record CurriculumScoreSectionNet(string Code, decimal Net);

public sealed record CurriculumScoreSitting(string ExamCode, IReadOnlyList<CurriculumScoreSectionNet> Sections);

public sealed record CurriculumScoreRequest(string ScoreType, IReadOnlyList<CurriculumScoreSitting> Sittings, decimal? DiplomaGrade = null,
    int? Year = null);

public sealed record CurriculumScoreRawValue(string Code, string Name, decimal RawScore);

public sealed record CurriculumScoreCondition(IReadOnlyList<CurriculumScoreRawValue> AnyOf);

public sealed record CurriculumScore(string ScoreType, string Name, string Group, int Year, bool Computed, decimal? Score, decimal? Low,
    decimal? High, int? Rank, int? RankHigh, int? RankLow, decimal? Percentile, decimal? Margin, decimal ScaleMin, decimal ScaleMax,
    bool UsedDiplomaGrade, decimal MinimumRawScore, IReadOnlyList<CurriculumScoreCondition> FailedConditions, int Sittings);

/// <summary>The student-facing target search (ADR-003 B3.0). ExamCode YKS searches programmes, LGS schools.</summary>
public sealed record CurriculumAdmissionFilter(string ExamCode = "YKS", int Year = 2026, string? ProgramType = null, string? University = null,
    string? Faculty = null, string? ProgramName = null, string? ScoreType = null, string? Search = null, string? City = null, string? District = null,
    string? InstitutionType = null, decimal? MinimumScore = null, decimal? MaximumScore = null, decimal? MaximumPercentile = null, int PageNumber = 1,
    int PageSize = 20, string Sort = "name", string? Language = null, string? Field = null);

public sealed record CurriculumAdmission(Guid Id, Guid TargetId, string Name, string Institution, string ExternalCode, string ScoreType,
    string? City, string? District, string? InstitutionType, string? Degree, string? Language, string? Scholarship, string? EducationType,
    string? Field, int? Quota, int? Placed, decimal? MinimumScore, decimal? MaximumScore, int? Rank, decimal? Percentile, int? Year,
    string? Stage, string SourceUrl);

// The first-login wizard's target lists (ADR-003 B3.2b).

/// <summary>Value is the catalog's own spelling (sent back as the filter); Label is the same name for display.</summary>
public sealed record CurriculumListOption(string Value, int Count, string Label);

public sealed record CurriculumSchoolListItem(Guid Id, string Name, string? District, decimal? MinimumScore, int? ScoreYear, bool InHomeDistrict,
    string? Type);

public sealed record CurriculumProgramListItem(Guid Id, string Name, string University, string? Faculty, string? ScoreType, string? ProgramType,
    decimal? MinimumScore, int? Rank, int? ScoreYear, string? EducationType, string? Scholarship, string? Language);

public sealed record CurriculumProgramField(string Name, string ScoreType);
