using Coaching.Domain.Entities;

namespace Coaching.Application.Finance;

public sealed record CoachingExpenseCreate(Guid RequestId, CoachingExpenseCategory Category, string? Description, decimal Amount, DateOnly SpentOn, int Months = 1);
/// <summary>AndLater also cancels the records of the following months entered together with this one.</summary>
public sealed record CoachingExpenseCancel(int ExpectedVersion, string Reason, bool AndLater = false);
public sealed record CoachingExpenseView(Guid Id, int Version, CoachingExpenseCategory Category, string? Description, decimal Amount, DateOnly SpentOn,
    int Sequence, int SeriesCount, bool IsCancelled, string? CancellationReason, DateTime? CancelledAt, DateTime CreatedAt);
public sealed record CoachingExpenseCategoryTotal(CoachingExpenseCategory Category, decimal Amount);
/// <summary>Cancelled records are listed but not counted in the totals.</summary>
public sealed record CoachingExpenseList(decimal Total, IReadOnlyList<CoachingExpenseCategoryTotal> Categories, IReadOnlyList<CoachingExpenseView> Items,
    int TotalCount, int PageNumber, int PageSize);
public sealed record CoachingNetMonth(int Year, int Month, decimal Collected, decimal Spent, decimal Net);
/// <summary>The last twelve months up to today; expenses dated after today are only planned and stay out of the net amounts.</summary>
public sealed record CoachingNetIncome(IReadOnlyList<CoachingNetMonth> Months, decimal Collected, decimal Spent, decimal Net, decimal Planned, int PlannedCount);
