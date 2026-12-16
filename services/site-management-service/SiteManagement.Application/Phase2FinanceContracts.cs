using SiteManagement.Domain;

namespace SiteManagement.Application;

public sealed record RecordManualPaymentRequest(
    Guid UnitId,
    Guid FinancialAccountId,
    PaymentMethod PaymentMethod,
    long AmountMinorUnits,
    DateOnly PaymentDate,
    string Description);

public sealed record RecordExpenseRequest(
    Guid FinancialAccountId,
    string Category,
    string Title,
    string? VendorName,
    long AmountMinorUnits,
    DateOnly ExpenseDate,
    bool HasDocument,
    string? NoDocumentReason);

public sealed record UpdateExpenseDetailsRequest(
    string Title,
    string? VendorName,
    string? NoDocumentReason);

public sealed record ExpenseListItemDto(
    Guid Id,
    Guid FinancialAccountId,
    string Category,
    string Title,
    string? VendorName,
    long AmountMinorUnits,
    DateOnly ExpenseDate,
    bool HasDocument,
    string? NoDocumentReason,
    DateTimeOffset CreatedAtUtc,
    Guid? LedgerEntryId = null,
    bool IsReversed = false,
    bool SharedWithResidents = false);

public sealed record PropertyFinanceSummaryDto(
    long TotalCashAndBankMinorUnits,
    long TotalAssessedMinorUnits,
    long TotalCollectedMinorUnits,
    long TotalExpenseMinorUnits,
    long TotalOverdueMinorUnits,
    int DocumentedExpenseCount,
    int UndocumentedExpenseCount,
    decimal CollectionRatePercent,
    long TotalOpenMinorUnits = 0);
