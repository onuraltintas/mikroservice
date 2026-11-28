namespace SiteManagement.Domain;

public enum MeterType
{
    Heating = 1,
    HotWater = 2,
    ColdWater = 3,
    Electricity = 4
}

public enum VisitorPassStatus
{
    Active = 1,
    CheckedIn = 2,
    Expired = 3,
    Revoked = 4
}

public enum ParcelStatus
{
    AtReception = 1,
    Delivered = 2
}

public sealed class UtilityMeterReading
{
    public Guid Id { get; set; }
    public Guid PropertyId { get; set; }
    public Guid UnitId { get; set; }
    public MeterType MeterType { get; set; }
    public string BillingPeriod { get; set; } = string.Empty; // "2026-11"
    public decimal PreviousIndex { get; set; }
    public decimal CurrentIndex { get; set; }
    public decimal Consumption { get; set; }
    public long AllocatedAmountMinorUnits { get; set; }
    public DateTimeOffset RecordedAtUtc { get; set; }
}

public sealed class VisitorPass
{
    public Guid Id { get; set; }
    public Guid PropertyId { get; set; }
    public Guid UnitId { get; set; }
    public Guid CreatedByUserId { get; set; }
    public string VisitorName { get; set; } = string.Empty;
    public string? VehiclePlate { get; set; }
    public string QrToken { get; set; } = string.Empty;
    public DateTimeOffset ValidFromUtc { get; set; }
    public DateTimeOffset ValidUntilUtc { get; set; }
    public VisitorPassStatus Status { get; set; } = VisitorPassStatus.Active;
    public DateTimeOffset? CheckedInAtUtc { get; set; }
}

public sealed class ParcelRecord
{
    public Guid Id { get; set; }
    public Guid PropertyId { get; set; }
    public Guid UnitId { get; set; }
    public string CarrierName { get; set; } = string.Empty;
    public string? TrackingCode { get; set; }
    public ParcelStatus Status { get; set; } = ParcelStatus.AtReception;
    public DateTimeOffset ReceivedAtUtc { get; set; }
    public DateTimeOffset? DeliveredAtUtc { get; set; }
}

public sealed class AmenityFacility
{
    public Guid Id { get; set; }
    public Guid PropertyId { get; set; }
    public string Name { get; set; } = string.Empty;
    public int MaxConcurrentCapacity { get; set; } = 1;
    public bool IsActive { get; set; } = true;
}

public sealed class AmenityReservation
{
    public Guid Id { get; set; }
    public Guid PropertyId { get; set; }
    public Guid FacilityId { get; set; }
    public Guid UnitId { get; set; }
    public Guid ReservedByUserId { get; set; }
    public DateTimeOffset StartsAtUtc { get; set; }
    public DateTimeOffset EndsAtUtc { get; set; }
    public bool IsCancelled { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; }
}

public sealed class MaintenanceSchedule
{
    public Guid Id { get; set; }
    public Guid PropertyId { get; set; }
    public string AssetName { get; set; } = string.Empty; // Asansör, Jeneratör, Hidrofor
    public string? VendorName { get; set; }
    public int IntervalDays { get; set; } = 30;
    public DateOnly? LastCompletedDate { get; set; }
    public DateOnly NextDueDate { get; set; }
    public bool IsActive { get; set; } = true;
}
