namespace SiteManagement.Domain;

public enum PropertyType
{
    Apartment = 1,
    Complex = 2,
    Residence = 3,
    BusinessCenter = 4
}

public enum PropertyStatus
{
    Active = 1,
    Suspended = 2,
    Archived = 3
}

public enum UnitType
{
    Residential = 1,
    Commercial = 2,
    Office = 3,
    CommonArea = 4
}

public enum OccupancyRole
{
    Owner = 1,
    Tenant = 2
}

public enum PropertyRole
{
    PropertyManager = 1,
    BoardMember = 2,
    Auditor = 3,
    ResidentOwner = 4,
    ResidentTenant = 5,
    Staff = 6
}

public sealed class Property
{
    public Guid Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public PropertyType PropertyType { get; set; } = PropertyType.Apartment;
    public PropertyStatus Status { get; set; } = PropertyStatus.Active;
    public string? City { get; set; }
    public string? District { get; set; }
    public string? Address { get; set; }
    public string? TaxNumber { get; set; }
    /// <summary>KMK m.20 varsayılan aylık gecikme tazminatı oranı (%5 = 5.00m).</summary>
    public decimal MonthlyLateFeePercent { get; set; } = 5.00m;
    /// <summary>Plan 2.5: the manager decides whether late fees apply at all (default off).</summary>
    public bool LateFeeEnabled { get; set; }
    public int LateFeeGraceDays { get; set; }
    /// <summary>True: once the grace is exceeded the fee runs from the due date; false: from the end of the grace.</summary>
    public bool LateFeeFromDueDate { get; set; } = true;
    public long LateFeeMinimumMinorUnits { get; set; }
    public AllocationOrder AllocationOrder { get; set; } = AllocationOrder.LateFeeFirst;
    public MidMonthMoveRule MidMonthMoveRule { get; set; } = MidMonthMoveRule.PeriodStart;
    public bool OwnerSeesTenantBalance { get; set; } = true;
    public int LastReceiptNumber { get; set; }
    /// <summary>Plan 2.6c: statement lines matched with at least this score are applied without asking (0 = never).</summary>
    public int StatementAutoApplyThreshold { get; set; } = 85;
    /// <summary>Plan section 3: reminder N days before the due date (0 = off).</summary>
    public int ReminderDaysBefore { get; set; } = 3;
    public bool ReminderOnDueDate { get; set; } = true;
    /// <summary>Days after the due date on which an overdue reminder goes out, e.g. "1,7,30".</summary>
    public string OverdueReminderDays { get; set; } = "1,7,30";
    public bool NotifyOwnerOfTenantDebt { get; set; } = true;
    public bool NotifyNewCharges { get; set; } = true;
    /// <summary>SMS (28.11.2026): messages a month the system admin allows this site through the OnAl Netgsm account (0 = no SMS).</summary>
    public int SmsMonthlyLimit { get; set; }
    /// <summary>The manager's SMS switches, one per message kind; all off until the manager turns them on.</summary>
    public bool SmsBeforeDue { get; set; }
    public bool SmsOverdue { get; set; }
    public bool SmsPaymentReceived { get; set; }
    public bool SmsBroadcast { get; set; }
    public int UnitCapacityLimit { get; set; } = 25;
    public string? PlanName { get; set; }
    /// <summary>Plan section 8: whose subscription in the billing service pays for this site (the manager who set it up).</summary>
    public Guid? BillingOwnerUserId { get; set; }
    /// <summary>Free trial after setup; null for a site that never had one.</summary>
    public DateTimeOffset? TrialEndsAtUtc { get; set; }
    /// <summary>A plan the system admin gave by hand (e.g. paid outside the billing service); null when not given.</summary>
    public DateTimeOffset? PlanEndsAtUtc { get; set; }
    /// <summary>Sakinlerin kayıt sonrası bina/siteye katılım talebi göndermesi için kısa kod (ör. PALMIYE-4821).</summary>
    public string JoinCode { get; set; } = string.Empty;
    public DateTimeOffset CreatedAtUtc { get; set; }
    public DateTimeOffset UpdatedAtUtc { get; set; }

    public ICollection<Block> Blocks { get; set; } = [];
    public ICollection<PropertyMembership> Memberships { get; set; } = [];
    public ICollection<FinancialAccount> Accounts { get; set; } = [];
}

public sealed class Block
{
    public Guid Id { get; set; }
    public Guid PropertyId { get; set; }
    public string Name { get; set; } = "Ana Bina";
    public int FloorCount { get; set; } = 1;
    public bool IsDefault { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; }

    public Property? Property { get; set; }
    public ICollection<Unit> Units { get; set; } = [];
}

public sealed class Unit
{
    public Guid Id { get; set; }
    public Guid PropertyId { get; set; }
    public Guid BlockId { get; set; }
    public string UnitNumber { get; set; } = string.Empty;
    public int FloorNumber { get; set; }
    public UnitType UnitType { get; set; } = UnitType.Residential;
    public decimal AreaSquareMeters { get; set; }
    public decimal LandShareRatio { get; set; }
    public bool IsActive { get; set; } = true;
    /// <summary>Plan 2.6b: the code residents write into a bank transfer's description (e.g. "OST-7K3QX2").</summary>
    public string? PaymentReference { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; }

    public Block? Block { get; set; }
    public ICollection<UnitOccupancy> Occupancies { get; set; } = [];
}

public sealed class UnitOccupancy
{
    public Guid Id { get; set; }
    public Guid PropertyId { get; set; }
    public Guid UnitId { get; set; }
    public Guid? IdentityUserId { get; set; }
    public OccupancyRole Role { get; set; }
    public string FullName { get; set; } = string.Empty;
    public string? PhoneNumber { get; set; }
    public string? Email { get; set; }
    public DateOnly StartDate { get; set; }
    public DateOnly? EndDate { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTimeOffset CreatedAtUtc { get; set; }
    /// <summary>14.12.2026: the manager turned SMS and e-mail off for this person (they asked not to get them).</summary>
    public bool NoContact { get; set; }

    public Unit? Unit { get; set; }
}

public sealed class PropertyMembership
{
    public Guid Id { get; set; }
    public Guid PropertyId { get; set; }
    public Guid IdentityUserId { get; set; }
    public PropertyRole Role { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTimeOffset CreatedAtUtc { get; set; }

    public Property? Property { get; set; }
}
