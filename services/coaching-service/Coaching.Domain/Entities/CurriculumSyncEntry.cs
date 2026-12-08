namespace Coaching.Domain.Entities;

public static class CurriculumSyncKinds
{
    /// <summary>The copy matched the curriculum at this sequence (a shadow run said so); applying starts after it.</summary>
    public const string Start = "Start";
    /// <summary>The change set with this sequence was applied to the copy.</summary>
    public const string Applied = "Applied";
}

/// <summary>
/// ADR-003, step 4a: Koçluk's place in the curriculum service's change feed. The highest sequence is the last change set its
/// copy holds; each applied change set leaves one entry.
/// </summary>
public sealed class CurriculumSyncEntry
{
    public long Sequence { get; private set; }
    public string Kind { get; private set; } = string.Empty;
    public DateTime RecordedAt { get; private set; }
    public Guid? RecordedBy { get; private set; }
    public int Upserted { get; private set; }
    public int Deleted { get; private set; }
    public string Summary { get; private set; } = string.Empty;

    private CurriculumSyncEntry() { }

    public static CurriculumSyncEntry Started(long sequence, DateTime recordedAt, Guid? recordedBy) =>
        Create(sequence, CurriculumSyncKinds.Start, recordedAt, recordedBy, 0, 0, "Gölge karşılaştırması eşleşti; uygulama başladı.");

    public static CurriculumSyncEntry Applied(long sequence, DateTime recordedAt, int upserted, int deleted, string summary) =>
        Create(sequence, CurriculumSyncKinds.Applied, recordedAt, null, upserted, deleted, summary);

    private static CurriculumSyncEntry Create(long sequence, string kind, DateTime recordedAt, Guid? recordedBy, int upserted, int deleted, string summary)
    {
        if (sequence < 0 || upserted < 0 || deleted < 0 || recordedAt.Kind != DateTimeKind.Utc)
            throw new ArgumentException("A curriculum sync entry needs a sequence, counts and a UTC time.");
        var text = string.IsNullOrWhiteSpace(summary) ? "-" : summary.Trim();
        return new()
        {
            Sequence = sequence, Kind = kind, RecordedAt = recordedAt, RecordedBy = recordedBy == Guid.Empty ? null : recordedBy,
            Upserted = upserted, Deleted = deleted, Summary = text.Length <= 500 ? text : text[..500],
        };
    }
}
