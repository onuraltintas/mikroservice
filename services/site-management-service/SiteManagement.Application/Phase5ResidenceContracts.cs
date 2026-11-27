using SiteManagement.Domain;

namespace SiteManagement.Application;

public sealed record MeterReadingInput(
    Guid UnitId,
    decimal PreviousIndex,
    decimal CurrentIndex,
    decimal AreaSquareMeters);

public sealed record DistributeMeterBillRequest(
    MeterType MeterType,
    string BillingPeriod,
    long TotalInvoiceMinorUnits,
    decimal FixedSharePercent, // Merkezi ısıtma yönetmeliği: varsayılan %30 sabit + %70 tüketim
    DateOnly DueDate,
    bool CommitToLedger,
    IReadOnlyList<MeterReadingInput> Readings);

public sealed record MeterAllocationItemDto(
    Guid UnitId,
    decimal Consumption,
    long FixedPartMinorUnits,
    long ConsumptionPartMinorUnits,
    long TotalMinorUnits);

public sealed record DistributeMeterBillResult(
    long TotalInvoiceMinorUnits,
    long DistributedTotalMinorUnits,
    IReadOnlyList<MeterAllocationItemDto> Items);

public sealed record CreateVisitorPassRequest(
    Guid UnitId,
    string VisitorName,
    string? VehiclePlate,
    DateTimeOffset ValidFromUtc,
    DateTimeOffset ValidUntilUtc);

public sealed record VisitorPassDto(
    Guid Id,
    Guid UnitId,
    string VisitorName,
    string? VehiclePlate,
    string QrToken,
    DateTimeOffset ValidFromUtc,
    DateTimeOffset ValidUntilUtc,
    VisitorPassStatus Status,
    DateTimeOffset? CheckedInAtUtc);

public sealed record CreateParcelRequest(Guid UnitId, string CarrierName, string? TrackingCode);

public sealed record ParcelDto(
    Guid Id,
    Guid UnitId,
    string CarrierName,
    string? TrackingCode,
    ParcelStatus Status,
    DateTimeOffset ReceivedAtUtc,
    DateTimeOffset? DeliveredAtUtc);

public sealed record CreateFacilityRequest(string Name, int MaxConcurrentCapacity);

public sealed record CreateReservationRequest(
    Guid FacilityId,
    Guid UnitId,
    DateTimeOffset StartsAtUtc,
    DateTimeOffset EndsAtUtc);

public sealed record ReservationDto(
    Guid Id,
    Guid FacilityId,
    Guid UnitId,
    DateTimeOffset StartsAtUtc,
    DateTimeOffset EndsAtUtc,
    bool IsCancelled);

public sealed record CreateMaintenanceScheduleRequest(
    string AssetName,
    string? VendorName,
    int IntervalDays,
    DateOnly NextDueDate);

public sealed record MaintenanceScheduleDto(
    Guid Id,
    string AssetName,
    string? VendorName,
    int IntervalDays,
    DateOnly? LastCompletedDate,
    DateOnly NextDueDate,
    bool IsOverdue);

/// <summary>
/// Türkiye Merkezi Isıtma / Pay Ölçer Yönetmeliği (%30 Sabit + %70 Tüketim) kuruş hassasiyetli dağıtım motoru.
/// </summary>
public static class UtilityMeterEngine
{
    public static DistributeMeterBillResult Calculate(
        long totalInvoiceMinorUnits,
        decimal fixedSharePercent,
        IReadOnlyList<MeterReadingInput> readings)
    {
        if (readings.Count == 0 || totalInvoiceMinorUnits <= 0)
            return new DistributeMeterBillResult(totalInvoiceMinorUnits, 0, []);

        var clampedFixedPct = Math.Clamp(fixedSharePercent, 0m, 100m);
        var fixedPool = (long)Math.Round(totalInvoiceMinorUnits * (clampedFixedPct / 100m), 0, MidpointRounding.AwayFromZero);
        var consumptionPool = totalInvoiceMinorUnits - fixedPool;

        var areas = readings.Select(r => r.AreaSquareMeters > 0 ? r.AreaSquareMeters : 1m).ToArray();
        var totalArea = areas.Sum();

        var consumptions = readings.Select(r => Math.Max(0m, r.CurrentIndex - r.PreviousIndex)).ToArray();
        var totalConsumption = consumptions.Sum();

        var fixedShares = new long[readings.Count];
        var consShares = new long[readings.Count];

        long fixedAlloc = 0;
        long consAlloc = 0;
        for (var i = 0; i < readings.Count; i++)
        {
            fixedShares[i] = (long)Math.Floor(fixedPool * (areas[i] / totalArea));
            fixedAlloc += fixedShares[i];

            consShares[i] = totalConsumption > 0
                ? (long)Math.Floor(consumptionPool * (consumptions[i] / totalConsumption))
                : (long)Math.Floor(consumptionPool * (1m / readings.Count));
            consAlloc += consShares[i];
        }

        // Kuruş farklarını sırayla ekle (1 kuruş bile kaybolmaz)
        for (var i = 0; i < fixedPool - fixedAlloc; i++) fixedShares[i % readings.Count] += 1;
        for (var i = 0; i < consumptionPool - consAlloc; i++) consShares[i % readings.Count] += 1;

        var items = new List<MeterAllocationItemDto>(readings.Count);
        for (var i = 0; i < readings.Count; i++)
        {
            items.Add(new MeterAllocationItemDto(
                readings[i].UnitId, consumptions[i], fixedShares[i], consShares[i], fixedShares[i] + consShares[i]));
        }

        return new DistributeMeterBillResult(totalInvoiceMinorUnits, items.Sum(x => x.TotalMinorUnits), items);
    }
}
