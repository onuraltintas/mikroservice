using System.Text.Json;

namespace Learning.Application;

// What maxöğren reads from the other services. Only the shapes it uses; the owners keep the data (ADR-004 3).

/// <summary>A published content item on a topic (content service, /internal/content/v1/topics/{id}/items).</summary>
public sealed record ContentTopicItem(Guid ContentId, int VersionNo, string Type, string Title, string? Purpose, int? Difficulty,
    int? EstimatedSeconds, Guid? PrimaryOutcomeId, DateTime UpdatedAt);

public sealed record ContentTopicSummary(Guid TopicId, IReadOnlyDictionary<string, int> Counts);

/// <summary>A published version without its answer key.</summary>
public sealed record ContentDelivery(Guid ContentId, int VersionNo, string Type, string Title, JsonElement Body);

public sealed record ContentOutcome(Guid ContentId, Guid? TopicId, Guid? OutcomeId, int? Difficulty);

public sealed record CurriculumOutcomeName(Guid Id, string Code, string Name);

public sealed record ContentTeacherLibrary(Guid OwnerUserId, DateTime? ClosedAt);

public sealed record ContentTeacherItem(Guid ContentId, int VersionNo, string Type, string Title, Guid TeacherId, DateTime UpdatedAt);

public sealed record ContentMediaLink(Guid AssetId, string Kind, string Url, string MediaType, DateTime ExpiresAt);

public sealed record ContentMedia(Guid ContentId, int VersionNo, IReadOnlyList<ContentMediaLink> Assets);

public sealed record ContentPartScore(string PartId, double Score, double Max, bool? Correct, bool Manual);

public sealed record ContentScore(Guid ContentId, int VersionNo, double Score, double Max, bool NeedsManual, IReadOnlyList<ContentPartScore> Parts);

/// <summary>The content service, called with the shared service key.</summary>
public interface IContentCatalog
{
    Task<IReadOnlyList<ContentTopicItem>> ListTopicAsync(Guid topicId, CancellationToken cancellationToken);
    Task<IReadOnlyList<ContentTopicSummary>> SummarizeTopicsAsync(IReadOnlyCollection<Guid> topicIds, CancellationToken cancellationToken);
    /// <summary>ADR-004 L5.1: the topic and primary outcome of each answered question.</summary>
    Task<IReadOnlyList<ContentOutcome>> OutcomesAsync(IReadOnlyCollection<Guid> contentIds, CancellationToken cancellationToken);
    /// <summary>ADR-004 L4.1: the teachers who have a library on the content service, and whether it is closed.</summary>
    Task<IReadOnlyList<ContentTeacherLibrary>> TeacherLibrariesAsync(CancellationToken cancellationToken);
    Task SetTeacherLibraryOpenAsync(Guid ownerUserId, bool open, CancellationToken cancellationToken);
    /// <summary>ADR-004 L4.3: the published items of these teachers' own libraries on the topic.</summary>
    Task<IReadOnlyList<ContentTeacherItem>> TeacherItemsAsync(Guid topicId, IReadOnlyCollection<Guid> teacherIds, CancellationToken cancellationToken);
    Task<ContentDelivery?> GetAsync(Guid contentId, int versionNo, CancellationToken cancellationToken);
    Task<ContentMedia?> MediaAsync(Guid contentId, int versionNo, CancellationToken cancellationToken);
    /// <summary>The question with its key; shown only after a test is submitted.</summary>
    Task<ContentDelivery?> SolutionAsync(Guid contentId, int versionNo, CancellationToken cancellationToken);
    /// <summary>Scores an answer on the content service (the key never leaves it); <paramref name="record"/> counts it in the item statistics.</summary>
    Task<ContentScore?> ScoreAsync(Guid contentId, int versionNo, JsonElement response, long? durationMs, bool record, CancellationToken cancellationToken);
}

public sealed record CurriculumLessonInfo(Guid Id, string Name, string? ExamCode, int? Grade, bool IsActive);

public sealed record CurriculumUnitInfo(Guid Id, string Name, int Order, bool IsActive);

public sealed record CurriculumTopicInfo(Guid Id, Guid UnitId, Guid? ParentId, string Name, int Order, bool IsActive);

public sealed record CurriculumLessonTree(CurriculumLessonInfo Lesson, IReadOnlyList<CurriculumUnitInfo> Units, IReadOnlyList<CurriculumTopicInfo> Topics);

/// <summary>The part of the curriculum service maxöğren reads: lessons and a lesson's units and topics.</summary>
public interface ICurriculumTree
{
    Task<IReadOnlyList<CurriculumLessonInfo>> ListLessonsAsync(CancellationToken cancellationToken);
    Task<CurriculumLessonTree?> GetLessonAsync(Guid lessonId, CancellationToken cancellationToken);
    /// <summary>ADR-004 L5.1: the code and name of outcomes (kazanım).</summary>
    Task<IReadOnlyList<CurriculumOutcomeName>> OutcomeNamesAsync(IReadOnlyCollection<Guid> outcomeIds, CancellationToken cancellationToken);
}

/// <summary>What a student may study now, from billing's entitlements (ADR-004 4).</summary>
public interface ILearningAccess
{
    Task<Domain.LearningAccessScope> GetScopeAsync(Guid userId, CancellationToken cancellationToken);
}
