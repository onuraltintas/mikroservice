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

/// <summary>
/// ADR-002 F5: what the learning service asks of the content service: published versions without answers, scoring on the
/// server (the key never leaves it) and the item statistics those answers feed.
/// </summary>
public interface IContentDelivery
{
    Task<DeliveryResponse?> GetAsync(Guid contentId, int versionNo, CancellationToken cancellationToken);
    Task<ScoreResponse?> ScoreAsync(ScoreRequest request, CancellationToken cancellationToken);
    Task<IReadOnlyList<ItemStatisticResponse>> StatisticsAsync(Guid contentId, CancellationToken cancellationToken);
}
