using EduPlatform.Shared.Kernel.Primitives;

namespace Coaching.Domain.Entities;

/// <summary>The numbers are stored: never renumber.</summary>
public enum CoachingExpenseCategory { Rent = 1, Bills = 2, Materials = 3, Transport = 4, Staff = 5, TaxAndAccounting = 6, Advertising = 7, Software = 8, Other = 9 }

/// <summary>
/// An expense of a coach or an institution. User decisions 23.12.2026: a monthly expense is entered once for up to twelve
/// months, one record a month; a record is never changed or deleted, it is cancelled with a reason and entered again.
/// </summary>
public sealed class CoachingExpense : AggregateRoot
{
    public const int MaxMonths = 12;
    public Guid? InstitutionId { get; private set; }
    public Guid? CoachId { get; private set; }
    public Guid CreatedByUserId { get; private set; }
    /// <summary>The records entered together share the request's id; a single expense is a series of one.</summary>
    public Guid SeriesId { get; private set; }
    public int Sequence { get; private set; }
    public CoachingExpenseCategory Category { get; private set; }
    public string? Description { get; private set; }
    public decimal Amount { get; private set; }
    public DateOnly SpentOn { get; private set; }
    public bool IsCancelled { get; private set; }
    public Guid? CancelledByUserId { get; private set; }
    public string? CancellationReason { get; private set; }
    public DateTime? CancelledAt { get; private set; }
    private CoachingExpense() { }

    public static IReadOnlyList<CoachingExpense> CreateSeries(Guid requestId, Guid? institutionId, Guid? coachId, Guid actorId,
        CoachingExpenseCategory category, string? description, decimal amount, DateOnly spentOn, int months, DateTime now)
    {
        if (requestId == Guid.Empty || actorId == Guid.Empty || institutionId == Guid.Empty || coachId == Guid.Empty
            || institutionId.HasValue == coachId.HasValue) throw new ArgumentException("An expense requires an operator and exactly one institution or coach.");
        if (!Enum.IsDefined(category)) throw new ArgumentOutOfRangeException(nameof(category));
        if (amount is <= 0 or > 999_999_999.99m || decimal.Round(amount, 2) != amount)
            throw new ArgumentOutOfRangeException(nameof(amount), "Money must be positive with at most two decimal places.");
        if (months is < 1 or > MaxMonths) throw new ArgumentOutOfRangeException(nameof(months));
        if (spentOn.Year is < 2000 or > 9000) throw new ArgumentException("An expense requires a valid date.");
        if (now.Kind != DateTimeKind.Utc) throw new ArgumentException("A UTC timestamp is required.");
        var text = string.IsNullOrWhiteSpace(description) ? null : StudyCatalogText.Require(description, 200);
        if (category == CoachingExpenseCategory.Other && text is null) throw new ArgumentException("Describe an expense of the other category.");
        // Every month is counted from the first date, so the 31st comes back after a shorter month.
        return Enumerable.Range(0, months).Select(month => new CoachingExpense { Id = month == 0 ? requestId : Guid.NewGuid(), InstitutionId = institutionId,
            CoachId = coachId, CreatedByUserId = actorId, SeriesId = requestId, Sequence = month + 1, Category = category, Description = text, Amount = amount,
            SpentOn = spentOn.AddMonths(month), CreatedAt = now }).ToArray();
    }

    public void Cancel(Guid actorId, string reason, DateTime now)
    {
        if (actorId == Guid.Empty) throw new ArgumentException("An operator is required.");
        if (now.Kind != DateTimeKind.Utc) throw new ArgumentException("A UTC timestamp is required.");
        var note = StudyCatalogText.Require(reason, 300);
        if (IsCancelled) throw new InvalidOperationException("The expense is already cancelled.");
        IsCancelled = true; CancelledByUserId = actorId; CancellationReason = note; CancelledAt = now; UpdatedAt = now;
    }

    /// <summary>End of the retention period of an erased coach: the amounts stay, the person and the words go.</summary>
    public void Anonymize(Guid surrogate, DateTime now)
    {
        CoachId = surrogate; CreatedByUserId = surrogate; CreatedBy = null; UpdatedBy = null; Description = null;
        if (IsCancelled) { CancelledByUserId = surrogate; CancellationReason = "-"; }
        UpdatedAt = now;
    }
}
