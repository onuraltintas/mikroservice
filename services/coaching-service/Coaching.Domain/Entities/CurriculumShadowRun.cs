namespace Coaching.Domain.Entities;

public static class CurriculumShadowOutcomes
{
    public const string Match = "Match";
    public const string Differences = "Differences";
    public const string Failed = "Failed";
}

/// <summary>
/// One shadow-mode comparison (ADR-003, step 3): Koçluk's copy of the curriculum against the curriculum service's snapshot.
/// Only the result is kept; no catalog row is ever written by shadow mode.
/// </summary>
public sealed class CurriculumShadowRun
{
    public const int MaxErrorLength = 1000;

    public Guid Id { get; private set; }
    public DateTime StartedAt { get; private set; }
    public DateTime FinishedAt { get; private set; }
    public string Outcome { get; private set; } = string.Empty;
    /// <summary>The last change set the snapshot contained; null when the snapshot could not be read.</summary>
    public long? CurriculumSequence { get; private set; }
    public int DifferenceCount { get; private set; }
    /// <summary>Per-list counts and the first differences, as JSON.</summary>
    public string Summary { get; private set; } = "{}";
    public string? Error { get; private set; }

    private CurriculumShadowRun() { }

    public static CurriculumShadowRun Completed(DateTime startedAt, DateTime finishedAt, long curriculumSequence, int differenceCount, string summary)
    {
        Times(startedAt, finishedAt);
        if (curriculumSequence < 0 || differenceCount < 0) throw new ArgumentOutOfRangeException(nameof(differenceCount));
        if (string.IsNullOrWhiteSpace(summary)) throw new ArgumentException("A run keeps its summary.", nameof(summary));
        return new()
        {
            Id = Guid.NewGuid(), StartedAt = startedAt, FinishedAt = finishedAt, CurriculumSequence = curriculumSequence,
            DifferenceCount = differenceCount, Summary = summary,
            Outcome = differenceCount == 0 ? CurriculumShadowOutcomes.Match : CurriculumShadowOutcomes.Differences,
        };
    }

    public static CurriculumShadowRun Failed(DateTime startedAt, DateTime finishedAt, string error)
    {
        Times(startedAt, finishedAt);
        var text = string.IsNullOrWhiteSpace(error) ? "Unknown error." : error.Trim();
        return new()
        {
            Id = Guid.NewGuid(), StartedAt = startedAt, FinishedAt = finishedAt, Outcome = CurriculumShadowOutcomes.Failed,
            Error = text.Length <= MaxErrorLength ? text : text[..MaxErrorLength],
        };
    }

    private static void Times(DateTime startedAt, DateTime finishedAt)
    {
        if (startedAt.Kind != DateTimeKind.Utc || finishedAt.Kind != DateTimeKind.Utc || finishedAt < startedAt)
            throw new ArgumentException("A shadow run needs UTC times in order.");
    }
}
