using SiteManagement.Domain;

namespace SiteManagement.Application;

public enum AssessmentDistributionMethod
{
    Equal = 1,
    LandShare = 2,
    SquareMeters = 3,
    FixedPerUnit = 4
}

public sealed record AssessmentPreviewRequest(
    ChargeScope ChargeScope,
    AssessmentDistributionMethod Method,
    long TotalOrPerUnitAmountMinorUnits,
    DateOnly EntryDate,
    DateOnly DueDate,
    string Description,
    IReadOnlyList<Guid>? BlockIds);

public sealed record AssessmentUnitPreviewItem(
    Guid UnitId,
    string BlockName,
    string UnitNumber,
    Guid? TargetOccupancyId,
    string TargetPersonName,
    OccupancyRole? TargetRole,
    long AmountMinorUnits);

public sealed record AssessmentPreviewResult(
    ChargeScope ChargeScope,
    AssessmentDistributionMethod Method,
    long TotalAmountMinorUnits,
    int UnitCount,
    IReadOnlyList<AssessmentUnitPreviewItem> Items);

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
    DateTimeOffset CreatedAtUtc);

public sealed record ImportBankStatementRequest(
    Guid FinancialAccountId,
    string SourceFileName,
    string CsvContent);

public sealed record BankStatementLinePreviewDto(
    Guid LineId,
    DateOnly TransactionDate,
    BankLineDirection Direction,
    long AmountMinorUnits,
    string Description,
    string? CounterpartyName,
    string? CounterpartyIban,
    BankLineMatchStatus MatchStatus,
    Guid? SuggestedUnitId,
    string? SuggestedUnitLabel,
    string? SuggestedExpenseCategory);

public sealed record ImportBankStatementResult(
    Guid ImportId,
    int ImportedLineCount,
    int SkippedDuplicateCount,
    IReadOnlyList<BankStatementLinePreviewDto> Lines);

public sealed record ApplyBankStatementLineSelection(
    Guid LineId,
    Guid? TargetUnitId,
    string? ExpenseCategory,
    bool SaveAsRule,
    bool Ignore);

public sealed record ApplyBankStatementRequest(
    IReadOnlyList<ApplyBankStatementLineSelection> Selections);

public sealed record ApplyBankStatementResult(
    int AppliedPayments,
    int AppliedExpenses,
    int SavedRules,
    int IgnoredLines);

public sealed record PropertyFinanceSummaryDto(
    long TotalCashAndBankMinorUnits,
    long TotalAssessedMinorUnits,
    long TotalCollectedMinorUnits,
    long TotalExpenseMinorUnits,
    long TotalOverdueMinorUnits,
    int DocumentedExpenseCount,
    int UndocumentedExpenseCount,
    decimal CollectionRatePercent);
