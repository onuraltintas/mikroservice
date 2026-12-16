namespace SiteManagement.Application;

/// <summary>open, partial, paid, cancelled.</summary>
public sealed record PayableDto(
    Guid Id,
    string PayeeName,
    string Category,
    string Title,
    string? InvoiceNumber,
    string? Note,
    long AmountMinorUnits,
    long PaidMinorUnits,
    long RemainingMinorUnits,
    DateOnly DueDate,
    string Status,
    bool IsOverdue,
    int DaysToDue,
    Guid? RecurringPayableId,
    string? Period,
    DateTimeOffset CreatedAtUtc,
    IReadOnlyList<PayablePaymentDto> Payments);

public sealed record PayablePaymentDto(Guid Id, Guid ExpenseId, long AmountMinorUnits, DateOnly PaidOn, string ExpenseTitle);

public sealed record UpsertPayableRequest(
    string PayeeName,
    string Category,
    string Title,
    long AmountMinorUnits,
    DateOnly DueDate,
    string? InvoiceNumber,
    string? Note);

public sealed record PayPayableRequest(Guid FinancialAccountId, long AmountMinorUnits, DateOnly PaidOn, bool HasDocument, string? NoDocumentReason);

public sealed record LinkPayableExpenseRequest(Guid ExpenseId);

public sealed record CancelPayableRequest(string? Reason);

public sealed record PayableCandidateDto(Guid ExpenseId, string Title, string? VendorName, string Category, long AmountMinorUnits, DateOnly ExpenseDate, bool Likely);

public sealed record PayablesSummaryDto(
    int OpenCount,
    long OpenMinorUnits,
    int OverdueCount,
    long OverdueMinorUnits,
    int DueThisWeekCount,
    long DueThisWeekMinorUnits,
    IReadOnlyList<PayableDto> Upcoming);

public sealed record RecurringPayableDto(
    Guid Id,
    string PayeeName,
    string Category,
    string Title,
    long AmountMinorUnits,
    int DayOfMonth,
    string StartPeriod,
    string? LastPeriod,
    bool IsActive);

public sealed record UpsertRecurringPayableRequest(
    string PayeeName,
    string Category,
    string Title,
    long AmountMinorUnits,
    int DayOfMonth,
    string StartPeriod,
    bool IsActive = true);
