namespace CourseManagement.Domain;

public enum ExpenseCategory { Rent = 1, Salary = 2, Utilities = 3, Materials = 4, Marketing = 5, Tax = 6, Maintenance = 7, Other = 8 }

/// <summary>
/// Money the owner spent (23.12.2026). A monthly expense is written as one record for each month, tied by SeriesId, so
/// each month can be corrected on its own. A wrong record is cancelled, not deleted.
/// </summary>
public sealed class Expense
{
    public const int MaxDescriptionLength = 200;
    public const int MaxMonths = 24;

    private Expense() { }

    public Guid Id { get; private set; }
    public Guid WorkspaceId { get; private set; }
    public Guid RecordedByUserId { get; private set; }
    public Guid? SeriesId { get; private set; }
    public ExpenseCategory Category { get; private set; }
    public decimal Amount { get; private set; }
    public DateOnly SpentOn { get; private set; }
    public string? Description { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset? CancelledAt { get; private set; }

    /// <summary>One record, or one for each month; the day stays the same and falls back to the month's last day.</summary>
    public static IReadOnlyList<Expense> Create(Guid id, Guid workspaceId, Guid recordedByUserId, ExpenseCategory category,
        decimal amount, DateOnly spentOn, string? description, int months, DateTimeOffset now)
    {
        if (id == Guid.Empty || workspaceId == Guid.Empty || recordedByUserId == Guid.Empty)
            throw new ArgumentException("Expense identifiers are required.");
        if (months is < 1 or > MaxMonths) throw new ArgumentOutOfRangeException(nameof(months));
        var text = Check(category, amount, spentOn, description);
        return Enumerable.Range(0, months).Select(index => new Expense
        {
            Id = index == 0 ? id : Guid.NewGuid(), WorkspaceId = workspaceId, RecordedByUserId = recordedByUserId,
            SeriesId = months > 1 ? id : null, Category = category, Amount = amount, SpentOn = spentOn.AddMonths(index),
            Description = text, CreatedAt = now.ToUniversalTime()
        }).ToArray();
    }

    public void Update(ExpenseCategory category, decimal amount, DateOnly spentOn, string? description)
    {
        if (CancelledAt is not null) throw new InvalidOperationException("A cancelled expense cannot be changed.");
        var text = Check(category, amount, spentOn, description);
        (Category, Amount, SpentOn, Description) = (category, amount, spentOn, text);
    }

    public void Cancel(DateTimeOffset now) => CancelledAt ??= now.ToUniversalTime();

    public static bool IsValid(ExpenseCategory category, decimal amount, DateOnly spentOn, string? description) =>
        Enum.IsDefined(category) && amount is > 0m and <= 9_999_999_999.99m && decimal.Round(amount, 2) == amount
        && spentOn.Year is >= 2000 and <= 2100 && (description?.Trim().Length ?? 0) <= MaxDescriptionLength;

    private static string? Check(ExpenseCategory category, decimal amount, DateOnly spentOn, string? description) =>
        IsValid(category, amount, spentOn, description)
            ? string.IsNullOrWhiteSpace(description) ? null : description.Trim()
            : throw new ArgumentException("The expense is not valid.");
}
