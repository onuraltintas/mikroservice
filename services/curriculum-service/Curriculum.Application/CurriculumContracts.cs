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

public interface ICurriculumReader
{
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
