namespace Content.Domain;

/// <summary>
/// Studio-wide settings the system admin changes in the panel (11.12.2026); a single row (<see cref="SingletonId"/>).
/// <see cref="AllowSelfApproval"/>: off keeps the four-eyes rule ("yazar kendi içeriğini onaylayamaz"); on lets whoever wrote or
/// sent a version approve it too. The approval is recorded either way.
/// </summary>
public sealed class ContentStudioSettings
{
    public const int SingletonId = 1;

    public int Id { get; private set; } = SingletonId;
    public bool AllowSelfApproval { get; private set; }
    public DateTime? UpdatedAt { get; private set; }
    public Guid? UpdatedBy { get; private set; }

    public static ContentStudioSettings Default() => new();

    public void SetSelfApproval(bool allow, Guid by, DateTime now)
    {
        AllowSelfApproval = allow;
        UpdatedBy = by;
        UpdatedAt = now;
    }
}
