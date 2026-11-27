using SiteManagement.Domain;

namespace SiteManagement.Application.Payments;

public sealed record AccountDto(
    Guid Id, string Name, AccountType AccountType, string? BankName, string? Iban, string? AccountHolderName,
    long OpeningBalanceMinorUnits, bool ShowToResidents, bool IsActive);

public sealed record UpsertAccountRequest(
    string Name, AccountType AccountType, string? BankName, string? Iban, string? AccountHolderName,
    long OpeningBalanceMinorUnits, bool ShowToResidents, bool IsActive);

public sealed record ResidentPaymentAccountDto(Guid Id, string Name, string? BankName, string Iban, string? AccountHolderName);

public sealed record ResidentUnitReferenceDto(Guid UnitId, string BlockName, string UnitNumber, string PaymentReference);

public sealed record ResidentPaymentInfoDto(
    IReadOnlyList<ResidentPaymentAccountDto> Accounts, IReadOnlyList<ResidentUnitReferenceDto> Units, bool CardPaymentEnabled);

public sealed record CreatePaymentNoticeRequest(
    Guid UnitId, Guid FinancialAccountId, long AmountMinorUnits, DateOnly TransferDate, string SenderName, string? Note,
    IReadOnlyList<Guid>? ChargeIds);

public sealed record PaymentNoticeDto(
    Guid Id, Guid UnitId, string BlockName, string UnitNumber, Guid FinancialAccountId, long AmountMinorUnits, DateOnly TransferDate,
    string SenderName, string? Note, bool HasReceipt, PaymentNoticeStatus Status, string? RejectionReason, Guid? PaymentLedgerEntryId,
    string? ReceiptNumber, DateTimeOffset CreatedAtUtc, DateTimeOffset? ReviewedAtUtc);

public sealed record StatementLineDto(
    Guid LineId, int LineIndex, DateOnly TransactionDate, BankLineDirection Direction, long AmountMinorUnits, string Description,
    string? CounterpartyName, string? CounterpartyIban, BankLineMatchStatus MatchStatus, int MatchScore, Guid? SuggestedUnitId,
    string? SuggestedUnitLabel, Guid? MatchedNoticeId, string? SuggestedExpenseCategory, Guid? AppliedLedgerEntryId);

public sealed record StatementImportResultDto(
    Guid ImportId, int NewLines, int SkippedDuplicates, int AutoApplied, IReadOnlyList<StatementLineDto> Lines);

public sealed record StatementLineDecision(Guid LineId, Guid? TargetUnitId, string? ExpenseCategory, bool Ignore, bool SaveAsRule);

public sealed record StatementApplyResultDto(int Payments, int Expenses, int LinkedToNotices, int Ignored, int RulesSaved);
