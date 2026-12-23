using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;
using Coaching.Domain.Entities;

namespace Coaching.Application.Finance;

public sealed record CoachingFeeCreate([property: JsonRequired] Guid RequestId, [Required, MaxLength(200)] string Title,
    [property: JsonRequired] decimal TotalAmount, [Required] IReadOnlyList<CoachingFeeInstallmentInput> Installments);
public sealed record CoachingFeePaymentInput([property: JsonRequired] Guid RequestId,
    [property: JsonRequired] [Range(0, int.MaxValue)] int ExpectedVersion, [property: JsonRequired] decimal Amount,
    [property: JsonRequired] CoachingFeePaymentMethod Method, [property: JsonRequired] DateOnly ReceivedOn, [MaxLength(300)] string? Reference);
public sealed record CoachingFeeReversalInput([property: JsonRequired] Guid RequestId,
    [property: JsonRequired] [Range(0, int.MaxValue)] int ExpectedVersion, [property: JsonRequired] DateOnly ReceivedOn, [Required, MaxLength(300)] string Reason);
public sealed record CoachingFeeCancelInput([property: JsonRequired] [Range(0, int.MaxValue)] int ExpectedVersion, [Required, MaxLength(300)] string Reason);
public sealed record CoachingFeeInstallmentView(Guid Id, int Sequence, DateOnly DueOn, decimal Amount, decimal Balance, bool IsOverdue);
public sealed record CoachingFeeView(Guid Id, Guid StudentId, Guid? InstitutionId, Guid? CoachId, int Version, string Title,
    string Currency, decimal TotalAmount, decimal PaidAmount, decimal Balance, decimal OverdueAmount, bool IsCancelled,
    string? CancellationReason, DateTime? CancelledAt, IReadOnlyList<CoachingFeeInstallmentView> Installments)
{
    /// <summary>Filled only in the staff lists; null when the directory does not know the student.</summary>
    public string? StudentName { get; init; }
}
public sealed record CoachingFeeAccountView(decimal TotalAmount, decimal PaidAmount, decimal Balance, decimal OverdueAmount,
    bool CanManage, bool CanCreate, int TotalCount, int PageNumber, int PageSize, IReadOnlyList<CoachingFeeView> Agreements);
public sealed record CoachingFeePaymentView(Guid Id, Guid AgreementId, Guid StudentId, Guid RecordedByUserId,
    Guid? ReversalOfPaymentId, CoachingFeePaymentMethod Method, decimal Amount, DateOnly ReceivedOn, string? Reference, DateTime CreatedAt)
{
    /// <summary>Filled only in the staff cash statement; null when the directory does not know the student.</summary>
    public string? StudentName { get; init; }
}
public sealed record CoachingFeePaymentPage(IReadOnlyList<CoachingFeePaymentView> Items, int TotalCount, int PageNumber, int PageSize);
public sealed record CoachingCashStatement(decimal CashTotal, decimal BankTransferTotal,
    IReadOnlyList<CoachingFeePaymentView> Items, int TotalCount, int PageNumber, int PageSize);
/// <summary>Net receipts of one month (reversals subtract in the month they were recorded for).</summary>
public sealed record CoachingCollectedMonth(int Year, int Month, decimal CashTotal, decimal BankTransferTotal, decimal Total);
/// <summary>What is still unpaid of the installments due in one month, from today on.</summary>
public sealed record CoachingExpectedMonth(int Year, int Month, decimal Amount, int InstallmentCount);
public sealed record CoachingFinanceSummary(IReadOnlyList<CoachingCollectedMonth> Collected, decimal CollectedTotal,
    IReadOnlyList<CoachingExpectedMonth> Expected, decimal ExpectedLater, decimal OverdueAmount);
/// <summary>A student with a fee record in the viewer's scope, for the list filter.</summary>
public sealed record CoachingFinanceStudent(Guid StudentId, string? Name);
public enum CoachingFinanceCoachRowKind { Coach = 1, SeveralCoaches = 2, NoCoach = 3 }
/// <summary>User decision 23.12.2026: money belongs to the student's coach of today; a student with several coaches is counted
/// once, in a row of its own, so the rows add up to the institution's totals. Collected follows the dates, the debt is today's.</summary>
public sealed record CoachingFinanceCoachRow(CoachingFinanceCoachRowKind Kind, Guid? CoachId, string? CoachName, int StudentCount,
    decimal Collected, decimal Balance, decimal OverdueAmount);
public sealed record CoachingReceivablesView(decimal Balance, decimal OverdueAmount,
    IReadOnlyList<CoachingFeeView> Items, int TotalCount, int PageNumber, int PageSize);
