namespace SiteManagement.Domain;

/// <summary>Plan 2.1 / karar 27.11.2026: who a charge type is written to.</summary>
public enum ChargeAssignment
{
    /// <summary>The active tenant if there is one, otherwise the owner (aidat default).</summary>
    TenantFirst = 1,
    /// <summary>Always the owner (demirbaş default).</summary>
    OwnerAlways = 2,
    /// <summary>Split by percentage between tenant and owner; without a tenant 100% owner.</summary>
    Split = 3
}

public enum DistributionMethod
{
    FixedPerUnit = 1,
    Equal = 2,
    LandShare = 3,
    SquareMeters = 4,
    Coefficient = 5
}

public enum ChargeStatus
{
    Open = 1,
    PartiallyPaid = 2,
    Paid = 3,
    Cancelled = 4
}

public enum ChargeBatchKind
{
    Single = 1,
    Bulk = 2,
    Recurring = 3,
    LateFee = 4
}

public enum ChargeBatchStatus
{
    Draft = 1,
    Published = 2,
    Cancelled = 3
}

public enum AllocationOrder
{
    /// <summary>TBK m.100: late fees first, then the oldest principal.</summary>
    LateFeeFirst = 1,
    PrincipalFirst = 2
}

public enum MidMonthMoveRule
{
    /// <summary>The period belongs to whoever occupies the unit on its first day.</summary>
    PeriodStart = 1,
    /// <summary>Split by days between the leaving and the arriving occupant.</summary>
    ProratedByDays = 2
}

public sealed class ChargeType
{
    public Guid Id { get; set; }
    public Guid PropertyId { get; set; }
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string Color { get; set; } = "#0F766E";
    public ChargeAssignment Assignment { get; set; } = ChargeAssignment.TenantFirst;
    /// <summary>Tenant share for <see cref="ChargeAssignment.Split"/> (0–100).</summary>
    public decimal TenantSharePercent { get; set; }
    public bool LateFeeApplies { get; set; } = true;
    public bool CardPayable { get; set; } = true;
    public bool IsSystem { get; set; }
    public bool IsActive { get; set; } = true;
    public int SortOrder { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; }
}

/// <summary>Karar 27.11.2026: a unit's own distribution coefficient, in general or for one charge type.</summary>
public sealed class UnitChargeCoefficient
{
    public Guid Id { get; set; }
    public Guid PropertyId { get; set; }
    public Guid UnitId { get; set; }
    public Guid? ChargeTypeId { get; set; }
    public decimal Coefficient { get; set; } = 1m;
}

public sealed class ChargeBatch
{
    public Guid Id { get; set; }
    public Guid PropertyId { get; set; }
    public ChargeBatchKind Kind { get; set; }
    public ChargeBatchStatus Status { get; set; } = ChargeBatchStatus.Draft;
    public Guid ChargeTypeId { get; set; }
    public Guid? RecurringPlanId { get; set; }
    public string Period { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public DistributionMethod Method { get; set; }
    public long TotalMinorUnits { get; set; }
    public int LineCount { get; set; }
    public DateOnly EntryDate { get; set; }
    public DateOnly DueDate { get; set; }
    public Guid CreatedByUserId { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; }
    public DateTimeOffset? PublishedAtUtc { get; set; }
    public DateTimeOffset? CancelledAtUtc { get; set; }
    public string? CancelReason { get; set; }
}

/// <summary>A receivable: what one debtor owes for one unit, type and period.</summary>
public sealed class Charge
{
    public Guid Id { get; set; }
    public Guid PropertyId { get; set; }
    public Guid BatchId { get; set; }
    public Guid UnitId { get; set; }
    public Guid? UnitOccupancyId { get; set; }
    public OccupancyRole? DebtorRole { get; set; }
    public string DebtorName { get; set; } = string.Empty;
    public Guid ChargeTypeId { get; set; }
    public string Period { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public long AmountMinorUnits { get; set; }
    public long PaidMinorUnits { get; set; }
    public DateOnly EntryDate { get; set; }
    public DateOnly DueDate { get; set; }
    public ChargeStatus Status { get; set; } = ChargeStatus.Open;
    public bool IsLateFee { get; set; }
    public Guid? LateFeeSourceChargeId { get; set; }
    public Guid? LedgerEntryId { get; set; }
    public Guid CreatedByUserId { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; }
    public DateTimeOffset? CancelledAtUtc { get; set; }
    public uint Version { get; set; }

    public long RemainingMinorUnits => Status == ChargeStatus.Cancelled ? 0 : AmountMinorUnits - PaidMinorUnits;
}

/// <summary>Which payment closed which charge, and how much.</summary>
public sealed class PaymentAllocation
{
    public Guid Id { get; set; }
    public Guid PropertyId { get; set; }
    public Guid PaymentLedgerEntryId { get; set; }
    public Guid ChargeId { get; set; }
    public long AmountMinorUnits { get; set; }
    public DateOnly AllocatedOn { get; set; }
    public bool IsReleased { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; }
}

public sealed class RecurringChargePlan
{
    public Guid Id { get; set; }
    public Guid PropertyId { get; set; }
    public Guid ChargeTypeId { get; set; }
    public string Name { get; set; } = string.Empty;
    public DistributionMethod Method { get; set; } = DistributionMethod.FixedPerUnit;
    public long AmountMinorUnits { get; set; }
    /// <summary>Months between charges: 1, 3, 6 or 12.</summary>
    public int FrequencyMonths { get; set; } = 1;
    public int CreateDayOfMonth { get; set; } = 1;
    public int DueDayOfMonth { get; set; } = 10;
    public DateOnly StartPeriod { get; set; }
    public DateOnly? EndPeriod { get; set; }
    public bool IncludeVacantUnits { get; set; } = true;
    public string ExcludedUnitIdsJson { get; set; } = "[]";
    public bool AutoPublish { get; set; }
    public bool IsActive { get; set; } = true;
    public string? LastGeneratedPeriod { get; set; }
    public Guid CreatedByUserId { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; }
    public DateTimeOffset UpdatedAtUtc { get; set; }
}

public sealed class PeriodLock
{
    public Guid Id { get; set; }
    public Guid PropertyId { get; set; }
    /// <summary>"2026-11".</summary>
    public string Period { get; set; } = string.Empty;
    public Guid LockedByUserId { get; set; }
    public DateTimeOffset LockedAtUtc { get; set; }
}

/// <summary>14.12.2026: why a unit pays none of some charge types (the manager's or the caretaker's flat, say).</summary>
public enum ExemptionReason
{
    Manager = 1,
    Caretaker = 2,
    Other = 3
}

/// <summary>
/// 14.12.2026: a unit that pays none of the listed charge types from <see cref="StartDate"/> until <see cref="EndDate"/>.
/// A charge run leaves it out (its share goes to the other units); charges already written are not changed.
/// </summary>
public sealed class UnitExemption
{
    public Guid Id { get; set; }
    public Guid PropertyId { get; set; }
    public Guid UnitId { get; set; }
    public ExemptionReason Reason { get; set; } = ExemptionReason.Other;
    public string? Note { get; set; }
    /// <summary>JSON array of charge type ids.</summary>
    public string ChargeTypeIdsJson { get; set; } = "[]";
    public DateOnly StartDate { get; set; }
    public DateOnly? EndDate { get; set; }
    public Guid CreatedByUserId { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; }
    public DateTimeOffset UpdatedAtUtc { get; set; }
}
