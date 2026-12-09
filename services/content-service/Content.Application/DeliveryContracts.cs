using System.Text.Json;
using Content.Domain;
using Content.Domain.Bodies;

namespace Content.Application;

/// <summary>A published version as a student's device may see it (no answer key).</summary>
public sealed record DeliveryResponse(Guid ContentId, int VersionNo, ContentType Type, string Title, JsonElement Body);

/// <param name="Response">The student's answer: <c>{"parts": {"p1": …}}</c>.</param>
/// <param name="Record">Count the answer in the item statistics (false for previews and practice the learning service does not count).</param>
public sealed record ScoreRequest(Guid ContentId, int VersionNo, JsonElement Response, long? DurationMs = null, bool Record = true);

public sealed record ScoreResponse(Guid ContentId, int VersionNo, double Score, double Max, bool NeedsManual, IReadOnlyList<PartScore> Parts);

public sealed record ItemStatisticResponse(int VersionNo, int Attempts, double? Difficulty, int CorrectCount, int ManualCount, double? MeanSeconds,
    IReadOnlyDictionary<string, int> ChoiceCounts, DateTime UpdatedAt);

/// <summary>A published item placed on a topic, as maxöğren's editors pick it for a topic package (ADR-004 L1.1).</summary>
public sealed record TopicItemResponse(Guid ContentId, int VersionNo, ContentType Type, string Title, QuestionPurpose? Purpose,
    int? Difficulty, int? EstimatedSeconds, Guid? PrimaryOutcomeId, DateTime UpdatedAt);

/// <summary>How many published items of each type a topic has; topics without any are left out.</summary>
public sealed record TopicSummaryResponse(Guid TopicId, IReadOnlyDictionary<ContentType, int> Counts);

public sealed record TopicSummaryRequest(IReadOnlyList<Guid> TopicIds);

/// <summary>ADR-004 L4.3: an item of a teacher's own library, with the teacher who wrote it.</summary>
public sealed record TeacherTopicItemResponse(Guid ContentId, int VersionNo, ContentType Type, string Title, Guid TeacherId, DateTime UpdatedAt);

public sealed record TeacherTopicRequest(Guid TopicId, IReadOnlyList<Guid> TeacherIds);

/// <summary>ADR-004 L5.1: where a published question sits: its topic and primary outcome (null when it has none).</summary>
public sealed record ContentOutcomeResponse(Guid ContentId, Guid? TopicId, Guid? OutcomeId, int? Difficulty);

public sealed record ContentOutcomesRequest(IReadOnlyList<Guid> ContentIds);

/// <param name="Kind">file (the file itself), hls (a video's playlist) or sandbox (an HTML5 or H5P package).</param>
public sealed record MediaLinkResponse(Guid AssetId, string Kind, string Url, string MediaType, DateTime ExpiresAt);

/// <summary>Signed, short-lived addresses for every file a published version points at (ADR-004 L1.1).</summary>
public sealed record DeliveryMediaResponse(Guid ContentId, int VersionNo, IReadOnlyList<MediaLinkResponse> Assets);

/// <summary>
/// ADR-002 F5: what the learning service asks of the content service: published versions without answers, scoring on the
/// server (the key never leaves it) and the item statistics those answers feed. ADR-004 L1.1: what a topic has, and signed
/// addresses for a version's files.
/// </summary>
public interface IContentDelivery
{
    Task<DeliveryResponse?> GetAsync(Guid contentId, int versionNo, CancellationToken cancellationToken);
    /// <summary>Published, not retired items of the platform libraries placed on the topic.</summary>
    Task<IReadOnlyList<TopicItemResponse>> ListTopicAsync(Guid topicId, CancellationToken cancellationToken);
    /// <summary>ADR-004 L4.3: published items of these teachers' libraries on the topic ("Öğretmeninden"); closed libraries are left out.</summary>
    Task<IReadOnlyList<TeacherTopicItemResponse>> ListTeacherTopicAsync(Guid topicId, IReadOnlyCollection<Guid> teacherIds, CancellationToken cancellationToken);
    /// <summary>ADR-004 L5.1: the topic and primary outcome of each item (any library), for mastery.</summary>
    Task<IReadOnlyList<ContentOutcomeResponse>> OutcomesAsync(IReadOnlyCollection<Guid> contentIds, CancellationToken cancellationToken);
    Task<IReadOnlyList<TopicSummaryResponse>> SummarizeTopicsAsync(IReadOnlyCollection<Guid> topicIds, CancellationToken cancellationToken);
    Task<DeliveryMediaResponse?> MediaAsync(Guid contentId, int versionNo, CancellationToken cancellationToken);
    /// <summary>ADR-004 L1.5: a published question with its key and solution, shown to a student after the test is submitted.</summary>
    Task<DeliveryResponse?> SolutionAsync(Guid contentId, int versionNo, CancellationToken cancellationToken);
    Task<ScoreResponse?> ScoreAsync(ScoreRequest request, CancellationToken cancellationToken);
    Task<IReadOnlyList<ItemStatisticResponse>> StatisticsAsync(Guid contentId, CancellationToken cancellationToken);
}
