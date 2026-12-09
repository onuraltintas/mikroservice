using System.Text.Json;

namespace Content.Domain;

/// <summary>
/// ADR-002 F5 (09.12.2026): classical item statistics of one published question version, from the answers the learning
/// service sends for scoring: how many answered, the mean score share (difficulty index p), how many were fully right,
/// the mean time and, for choice questions, how often each choice was picked (distractor analysis).
/// </summary>
public sealed class ItemStatistic
{
    private ItemStatistic() { }

    public Guid ContentItemId { get; private set; }
    public int VersionNo { get; private set; }
    public int Attempts { get; private set; }
    public double ScoreSum { get; private set; }
    public double MaxSum { get; private set; }
    public int CorrectCount { get; private set; }
    public int ManualCount { get; private set; }
    public long TimeMsSum { get; private set; }
    public int TimedCount { get; private set; }
    /// <summary>Choice id → times picked, as JSON.</summary>
    public string ChoiceCounts { get; private set; } = "{}";
    public DateTime UpdatedAt { get; private set; }

    public static ItemStatistic For(Guid contentItemId, int versionNo) => new() { ContentItemId = contentItemId, VersionNo = versionNo };

    public void Record(double score, double max, bool correct, bool manual, long? durationMs, IEnumerable<string> choices, DateTime now)
    {
        Attempts++;
        if (manual) ManualCount++;
        else { ScoreSum += score; MaxSum += max; if (correct) CorrectCount++; }
        if (durationMs is > 0 and < 24L * 3600 * 1000) { TimeMsSum += durationMs.Value; TimedCount++; }
        var counts = JsonSerializer.Deserialize<Dictionary<string, int>>(ChoiceCounts) ?? [];
        foreach (var choice in choices.Where(c => c.Length is > 0 and <= 40).Distinct()) counts[choice] = counts.GetValueOrDefault(choice) + 1;
        ChoiceCounts = JsonSerializer.Serialize(counts);
        UpdatedAt = now;
    }

    /// <summary>The mean share of points of the automatically scored answers (0 hard – 1 easy), or null.</summary>
    public double? Difficulty => MaxSum > 0 ? Math.Round(ScoreSum / MaxSum, 4) : null;
    public double? MeanSeconds => TimedCount > 0 ? Math.Round(TimeMsSum / 1000.0 / TimedCount, 1) : null;
}
