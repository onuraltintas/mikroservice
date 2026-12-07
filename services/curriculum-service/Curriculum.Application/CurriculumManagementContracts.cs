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
/// Creates or edits a node. Only curriculum fields: topic minutes, yield weight, exam sessions and duration estimates are
/// Koçluk's and are edited there. <see cref="Fingerprint"/> is the one <see cref="CurriculumNode"/> showed (edits only).
/// </summary>
public sealed record CurriculumSaveRequest(string Name, string Reason, string? Fingerprint = null, Guid? ParentId = null,
    int? GradeNumber = null, string? ExamCode = null, int? DisplayOrder = null, string? Code = null, Guid? OfficialTopicId = null,
    int? SourcePage = null, string? Notes = null, bool MoveParentOutcomes = false, int? AcademicYearStart = null, int? AcademicYearEnd = null,
    string? SourceUrl = null, string? DocumentSha256 = null, string? ScopeEvidenceUrl = null, int? OutcomeCount = null, int? LessonPeriods = null,
    Guid? CurriculumVersionId = null, string? SourceKind = null, Guid? ParentOutcomeId = null);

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
