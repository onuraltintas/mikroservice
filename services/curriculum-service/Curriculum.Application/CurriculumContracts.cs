namespace Curriculum.Application;

public sealed record ExamResponse(Guid Id, string Code, string Name, int DisplayOrder, bool IsActive);

public sealed record LessonResponse(Guid Id, string Name, int? GradeNumber, string? ExamCode, Guid? CurriculumVersionId, bool IsActive);

public sealed record TopicNode(Guid Id, string Name, int? DisplayOrder, bool IsActive, IReadOnlyList<TopicNode> Children);

public sealed record UnitNode(Guid Id, string Name, int? DisplayOrder, bool IsActive, IReadOnlyList<TopicNode> Topics);

/// <summary>A lesson with its units and topics: upper topics with their study topics underneath, in display order.</summary>
public sealed record LessonTreeResponse(LessonResponse Lesson, IReadOnlyList<UnitNode> Units);

public sealed record OutcomeResponse(Guid Id, string Code, string Name, Guid? ParentOutcomeId, string SourceKind, bool IsArchived);

/// <summary>One publication of the tree, as read copies receive it (ADR-003, decision 5).</summary>
public sealed record ChangeSetResponse(long Sequence, DateTime PublishedAt, string Summary, string Payload);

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
