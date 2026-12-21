using SiteManagement.Domain;

namespace SiteManagement.Application.Charges;

public sealed record FinanceSettingsDto(
    bool LateFeeEnabled,
    decimal MonthlyLateFeePercent,
    int LateFeeGraceDays,
    bool LateFeeFromDueDate,
    long LateFeeMinimumMinorUnits,
    AllocationOrder AllocationOrder,
    MidMonthMoveRule MidMonthMoveRule,
    bool OwnerSeesTenantBalance,
    int StatementAutoApplyThreshold = 85);

public sealed record ChargeTypeDto(
    Guid Id, string Code, string Name, string Color, ChargeAssignment Assignment, decimal TenantSharePercent,
    bool LateFeeApplies, bool CardPayable, bool IsSystem, bool IsActive, int SortOrder);

public sealed record UpsertChargeTypeRequest(
    string Name, string? Color, ChargeAssignment Assignment, decimal TenantSharePercent,
    bool LateFeeApplies, bool CardPayable, bool IsActive, int SortOrder);

public sealed record UnitCoefficientInput(Guid UnitId, decimal Coefficient);

public sealed record SetCoefficientsRequest(Guid? ChargeTypeId, IReadOnlyList<UnitCoefficientInput> Units);

public sealed record UnitCoefficientDto(Guid UnitId, Guid? ChargeTypeId, decimal Coefficient);

public sealed record ChargeScopeInput(
    IReadOnlyList<Guid>? BlockIds = null,
    IReadOnlyList<Guid>? UnitIds = null,
    IReadOnlyList<UnitType>? UnitTypes = null,
    bool IncludeVacant = true,
    IReadOnlyList<Guid>? ExcludedUnitIds = null);

/// <summary>14.12.2026: <paramref name="Note"/> (from an amount list, say) is added to that unit's charge description.</summary>
public sealed record UnitAmountInput(Guid UnitId, long AmountMinorUnits, string? Note = null);

public sealed record ChargeRequest(
    Guid ChargeTypeId,
    DistributionMethod Method,
    long AmountMinorUnits,
    string Period,
    DateOnly DueDate,
    string Description,
    ChargeScopeInput? Scope,
    IReadOnlyList<UnitAmountInput>? CustomAmounts,
    bool Publish);

public sealed record ChargePreviewLine(
    Guid UnitId, string BlockName, string UnitNumber, Guid? OccupancyId, OccupancyRole? DebtorRole, string DebtorName, long AmountMinorUnits,
    string? Note = null);

public sealed record ChargePreviewResult(long TotalMinorUnits, IReadOnlyList<ChargePreviewLine> Lines, IReadOnlyList<string> Warnings);

public sealed record ChargeBatchDto(
    Guid Id, ChargeBatchKind Kind, ChargeBatchStatus Status, Guid ChargeTypeId, string Period, string Description,
    long TotalMinorUnits, int LineCount, DateOnly DueDate, DateTimeOffset CreatedAtUtc, DateTimeOffset? PublishedAtUtc,
    long CreditAppliedMinorUnits = 0, int CreditAppliedUnitCount = 0);

/// <summary>One page of debts with the count and the unpaid total of every matching debt (18.12.2026).</summary>
public sealed record ChargePageDto(IReadOnlyList<ChargeDto> Items, int TotalCount, long RemainingMinorUnits);

public sealed record ChargeDto(
    Guid Id, Guid BatchId, Guid UnitId, string BlockName, string UnitNumber, Guid? OccupancyId, OccupancyRole? DebtorRole,
    string DebtorName, Guid ChargeTypeId, string ChargeTypeName, string ChargeTypeColor, string Period, string Description,
    long AmountMinorUnits, long PaidMinorUnits, long RemainingMinorUnits, DateOnly DueDate, ChargeStatus Status, bool IsLateFee);

public sealed record UpsertRecurringPlanRequest(
    Guid ChargeTypeId,
    string Name,
    DistributionMethod Method,
    long AmountMinorUnits,
    int FrequencyMonths,
    int CreateDayOfMonth,
    int DueDayOfMonth,
    string StartPeriod,
    string? EndPeriod,
    bool IncludeVacantUnits,
    IReadOnlyList<Guid>? ExcludedUnitIds,
    bool AutoPublish,
    bool IsActive);

public sealed record RecurringPlanDto(
    Guid Id, Guid ChargeTypeId, string Name, DistributionMethod Method, long AmountMinorUnits, int FrequencyMonths,
    int CreateDayOfMonth, int DueDayOfMonth, string StartPeriod, string? EndPeriod, bool IncludeVacantUnits,
    IReadOnlyList<Guid> ExcludedUnitIds, bool AutoPublish, bool IsActive, string? LastGeneratedPeriod, IReadOnlyList<string> NextPeriods);

public sealed record RecurringRunResult(int PlansChecked, int BatchesCreated, int ChargesCreated);

public sealed record RecordPaymentRequest(
    Guid UnitId,
    Guid FinancialAccountId,
    PaymentMethod PaymentMethod,
    long AmountMinorUnits,
    DateOnly PaymentDate,
    string? Description,
    IReadOnlyList<Guid>? ChargeIds = null);

public sealed record AllocationDto(Guid ChargeId, long AmountMinorUnits);

public sealed record PaymentResultDto(Guid LedgerEntryId, string ReceiptNumber, IReadOnlyList<AllocationDto> Allocations, long CreditMinorUnits);

public sealed record UnitAccountDto(
    Guid UnitId, IReadOnlyList<ChargeDto> Charges, long OpenMinorUnits, long OverdueMinorUnits, long CreditMinorUnits);

public sealed record UnitBalanceRowDto(
    Guid UnitId,
    string BlockName,
    string UnitNumber,
    string? ResidentName,
    long OpenMinorUnits,
    long OverdueMinorUnits,
    int OpenChargeCount,
    DateOnly? OldestDueDate,
    long CreditMinorUnits,
    long NetMinorUnits);

public sealed record UnitPaymentAllocationDto(
    Guid ChargeId,
    string ChargeDescription,
    string Period,
    string ChargeTypeName,
    long AmountMinorUnits);

public sealed record UnitPaymentDto(
    Guid EntryId,
    DateOnly Date,
    long AmountMinorUnits,
    string? ReceiptNumber,
    string Description,
    PaymentMethod? Method,
    long AllocatedMinorUnits,
    long LeftMinorUnits,
    IReadOnlyList<UnitPaymentAllocationDto> Allocations);

public sealed record ApplyCreditResultDto(long AppliedMinorUnits, long CreditMinorUnits);

public sealed record RefundCreditRequest(
    Guid FinancialAccountId,
    long AmountMinorUnits,
    DateOnly Date,
    string? Description);

public sealed record RefundCreditResultDto(Guid ChargeId, Guid ExpenseId);

public sealed record ChargeAmountInput(Guid ChargeId, long AmountMinorUnits);

public sealed record ReallocatePaymentRequest(IReadOnlyList<ChargeAmountInput> Allocations);

/// <summary>14.12.2026: everyone who has lived in or owned a unit, past and present, with what each was charged and still owes.</summary>
public sealed record ResidentDto(
    Guid Id, OccupancyRole Role, string FullName, string? PhoneNumber, string? Email, DateOnly StartDate, DateOnly? EndDate, bool IsActive,
    bool HasAccount, long ChargedMinorUnits, long PaidMinorUnits, long OpenMinorUnits, long OverdueMinorUnits, bool NoContact = false);

/// <summary>14.12.2026: a message the site sent to someone of a unit; the address is masked.</summary>
public sealed record UnitMessageDto(DateTimeOffset SentAtUtc, string Channel, string Recipient, string Category, string Title, string? PersonName);

public sealed record LateFeeRunResult(int ChargesCreated, long TotalMinorUnits);

public sealed record PeriodLockDto(string Period, DateTimeOffset LockedAtUtc);

/// <summary>A finance rule was broken; <see cref="Code"/> is stable for clients.</summary>
public sealed class FinanceRuleException(string code, string message) : Exception(message)
{
    public string Code { get; } = code;
}

/// <summary>14.12.2026: exemptions (Site ayarları → Muafiyetler).</summary>
public sealed record ExemptionDto(Guid Id, Guid UnitId, string BlockName, string UnitNumber, ExemptionReason Reason, string? Note,
    IReadOnlyList<Guid> ChargeTypeIds, DateOnly StartDate, DateOnly? EndDate, bool IsActive);

public sealed record UpsertExemptionRequest(Guid UnitId, ExemptionReason Reason, string? Note, IReadOnlyList<Guid> ChargeTypeIds, DateOnly StartDate);

public sealed record EndExemptionRequest(DateOnly EndDate);

/// <summary>The exemption moves to another unit on <see cref="Date"/>: the old one ends the day before, the same kinds start there.</summary>
public sealed record MoveExemptionRequest(Guid UnitId, DateOnly Date);

/// <summary>One open charge in a person's debt file.</summary>
public sealed record DebtorLine(Guid UnitId, string Unit, string ChargeType, string Description, DateOnly EntryDate, DateOnly DueDate,
    long AmountMinorUnits, long PaidMinorUnits)
{
    public long RemainingMinorUnits => AmountMinorUnits - PaidMinorUnits;
}

/// <summary>A person with open charges. <see cref="Keys"/> are the occupancies (or the flat, when no person is on the charge).</summary>
public sealed record DebtorStatement(Guid Key, IReadOnlyList<Guid> Keys, string Name, IReadOnlyList<string> Units, IReadOnlyList<Guid> UnitIds,
    IReadOnlyList<DebtorLine> Lines, long CreditMinorUnits, string FileName)
{
    public long OpenMinorUnits => Lines.Sum(l => l.RemainingMinorUnits);
}

/// <summary>A row of the debt file list.</summary>
public sealed record DebtorDto(Guid Key, string Name, IReadOnlyList<string> Units, IReadOnlyList<Guid> UnitIds, int ChargeCount,
    long OpenMinorUnits, long CreditMinorUnits, string FileName);
