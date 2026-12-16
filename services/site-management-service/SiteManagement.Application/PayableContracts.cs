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
    IReadOnlyList<PayablePaymentDto> Payments,
    IReadOnlyList<PayableFileDto>? Files = null);

public sealed record PayableFileDto(Guid Id, string FileName, string ContentType, long SizeBytes, DateTimeOffset UploadedAtUtc);

/// <summary>
/// 16.12.2026: what was read from an uploaded bill for the manager's form. Source: xml, qr, pdf, ocr (or several joined by +), none.
/// Uncertain: fields found by text rules that the manager should check (payeeName, amount, dueDate, invoiceNumber, subscriberNo).
/// </summary>
public sealed record InvoiceScanDto(
    Guid FileId,
    string FileName,
    string Source,
    string? PayeeName,
    string? TaxNumber,
    string? SubscriberNo,
    string? InvoiceNumber,
    DateOnly? InvoiceDate,
    DateOnly? DueDate,
    long? AmountMinorUnits,
    string? Category,
    string? Title,
    IReadOnlyList<string> Uncertain,
    bool KnownVendor,
    Guid? DuplicatePayableId,
    string? Message);

public sealed record PayablePaymentDto(Guid Id, Guid ExpenseId, long AmountMinorUnits, DateOnly PaidOn, string ExpenseTitle);

public sealed record UpsertPayableRequest(
    string PayeeName,
    string Category,
    string Title,
    long AmountMinorUnits,
    DateOnly DueDate,
    string? InvoiceNumber,
    string? Note,
    IReadOnlyList<Guid>? FileIds = null);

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
