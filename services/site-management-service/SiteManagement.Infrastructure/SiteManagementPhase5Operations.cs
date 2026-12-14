using Microsoft.EntityFrameworkCore;
using SiteManagement.Application;
using SiteManagement.Domain;

namespace SiteManagement.Infrastructure;

public interface ISiteManagementPhase5Operations
{
    Task<DistributeMeterBillResult> DistributeMeterBillAsync(Guid propertyId, DistributeMeterBillRequest req, Guid actorUserId, CancellationToken ct);
    Task<VisitorPassDto> CreateVisitorPassAsync(Guid propertyId, CreateVisitorPassRequest req, Guid actorUserId, CancellationToken ct);
    Task<(bool Succeeded, string Message, VisitorPassDto? Pass)> CheckInVisitorByQrAsync(Guid propertyId, string qrToken, Guid guardUserId, CancellationToken ct);
    Task<ParcelDto> RegisterParcelAsync(Guid propertyId, CreateParcelRequest req, CancellationToken ct);
    Task<ParcelDto?> DeliverParcelAsync(Guid propertyId, Guid parcelId, CancellationToken ct);
    Task<AmenityFacility> CreateFacilityAsync(Guid propertyId, CreateFacilityRequest req, CancellationToken ct);
    Task<(bool Succeeded, string? ConflictReason, ReservationDto? Reservation)> ReserveFacilityAsync(Guid propertyId, CreateReservationRequest req, Guid actorUserId, CancellationToken ct);
    Task<MaintenanceScheduleDto> CreateMaintenanceScheduleAsync(Guid propertyId, CreateMaintenanceScheduleRequest req, CancellationToken ct);
    Task<MaintenanceScheduleDto?> CompleteMaintenanceAsync(Guid propertyId, Guid scheduleId, DateOnly completedDate, Guid actorUserId, CancellationToken ct);
    Task<IReadOnlyList<MaintenanceScheduleDto>> GetMaintenanceSchedulesAsync(Guid propertyId, DateOnly asOfDate, CancellationToken ct);
}

public sealed class SiteManagementPhase5Operations(SiteManagementDbContext db, TimeProvider timeProvider) : ISiteManagementPhase5Operations
{
    public async Task<DistributeMeterBillResult> DistributeMeterBillAsync(
        Guid propertyId, DistributeMeterBillRequest req, Guid actorUserId, CancellationToken ct)
    {
        var calc = UtilityMeterEngine.Calculate(req.TotalInvoiceMinorUnits, req.FixedSharePercent, req.Readings);
        var now = timeProvider.GetUtcNow();
        var today = DateOnly.FromDateTime(now.UtcDateTime);

        var inputMap = req.Readings.ToDictionary(r => r.UnitId);
        foreach (var item in calc.Items)
        {
            var inp = inputMap[item.UnitId];
            db.UtilityMeterReadings.Add(new UtilityMeterReading
            {
                Id = Guid.NewGuid(),
                PropertyId = propertyId,
                UnitId = item.UnitId,
                MeterType = req.MeterType,
                BillingPeriod = req.BillingPeriod.Trim(),
                PreviousIndex = inp.PreviousIndex,
                CurrentIndex = inp.CurrentIndex,
                Consumption = item.Consumption,
                AllocatedAmountMinorUnits = item.TotalMinorUnits,
                RecordedAtUtc = now
            });

            if (req.CommitToLedger)
            {
                db.LedgerEntries.Add(new LedgerEntry
                {
                    Id = Guid.NewGuid(),
                    PropertyId = propertyId,
                    UnitId = item.UnitId,
                    EntryType = LedgerEntryType.AssessmentDebit,
                    ChargeScope = ChargeScope.Operating,
                    AmountMinorUnits = item.TotalMinorUnits,
                    Currency = "TRY",
                    EntryDate = today,
                    DueDate = req.DueDate,
                    Description = $"{req.BillingPeriod} {req.MeterType} Pay Ölçer Payı (Tüketim: {item.Consumption})",
                    CreatedByUserId = actorUserId,
                    CreatedAtUtc = now
                });
            }
        }

        if (req.CommitToLedger)
        {
            db.AuditLogEntries.Add(new AuditLogEntry
            {
                Id = Guid.NewGuid(),
                PropertyId = propertyId,
                ActorUserId = actorUserId,
                Action = $"MeterBillCommitted:{req.MeterType}",
                EntityType = nameof(UtilityMeterReading),
                EntityId = req.BillingPeriod,
                CreatedAtUtc = now
            });
        }

        await db.SaveChangesAsync(ct);
        return calc;
    }

    public async Task<VisitorPassDto> CreateVisitorPassAsync(
        Guid propertyId, CreateVisitorPassRequest req, Guid actorUserId, CancellationToken ct)
    {
        var pass = new VisitorPass
        {
            Id = Guid.NewGuid(),
            PropertyId = propertyId,
            UnitId = req.UnitId,
            CreatedByUserId = actorUserId,
            VisitorName = req.VisitorName.Trim(),
            VehiclePlate = req.VehiclePlate?.Trim().ToUpperInvariant(),
            QrToken = $"SMQR-{Guid.NewGuid():N}"[..20].ToUpperInvariant(),
            ValidFromUtc = req.ValidFromUtc.ToUniversalTime(),
            ValidUntilUtc = req.ValidUntilUtc.ToUniversalTime(),
            Status = VisitorPassStatus.Active
        };
        db.VisitorPasses.Add(pass);
        await db.SaveChangesAsync(ct);

        return new VisitorPassDto(pass.Id, pass.UnitId, pass.VisitorName, pass.VehiclePlate, pass.QrToken,
            pass.ValidFromUtc, pass.ValidUntilUtc, pass.Status, pass.CheckedInAtUtc);
    }

    public async Task<(bool Succeeded, string Message, VisitorPassDto? Pass)> CheckInVisitorByQrAsync(
        Guid propertyId, string qrToken, Guid guardUserId, CancellationToken ct)
    {
        var token = qrToken.Trim().ToUpperInvariant();
        var pass = await db.VisitorPasses.FirstOrDefaultAsync(x => x.PropertyId == propertyId && x.QrToken == token, ct);
        if (pass is null) return (false, "QR davet kodu bulunamadı.", null);
        if (pass.Status != VisitorPassStatus.Active) return (false, $"QR davet kodu kullanılamaz (Durum: {pass.Status}).", null);

        var now = timeProvider.GetUtcNow();
        if (now < pass.ValidFromUtc || now > pass.ValidUntilUtc)
        {
            pass.Status = VisitorPassStatus.Expired;
            await db.SaveChangesAsync(ct);
            return (false, "QR davet kodunun geçerlilik süresi dolmuş.", null);
        }

        pass.Status = VisitorPassStatus.CheckedIn;
        pass.CheckedInAtUtc = now;

        db.AuditLogEntries.Add(new AuditLogEntry
        {
            Id = Guid.NewGuid(),
            PropertyId = propertyId,
            ActorUserId = guardUserId,
            Action = "VisitorCheckedIn",
            EntityType = nameof(VisitorPass),
            EntityId = pass.Id.ToString(),
            CreatedAtUtc = now
        });

        await db.SaveChangesAsync(ct);
        return (true, "Ziyaretçi girişi onaylandı.", new VisitorPassDto(
            pass.Id, pass.UnitId, pass.VisitorName, pass.VehiclePlate, pass.QrToken,
            pass.ValidFromUtc, pass.ValidUntilUtc, pass.Status, pass.CheckedInAtUtc));
    }

    public async Task<ParcelDto> RegisterParcelAsync(Guid propertyId, CreateParcelRequest req, CancellationToken ct)
    {
        var parcel = new ParcelRecord
        {
            Id = Guid.NewGuid(),
            PropertyId = propertyId,
            UnitId = req.UnitId,
            CarrierName = req.CarrierName.Trim(),
            TrackingCode = req.TrackingCode?.Trim(),
            Status = ParcelStatus.AtReception,
            ReceivedAtUtc = timeProvider.GetUtcNow()
        };
        db.ParcelRecords.Add(parcel);
        await db.SaveChangesAsync(ct);
        return new ParcelDto(parcel.Id, parcel.UnitId, parcel.CarrierName, parcel.TrackingCode, parcel.Status, parcel.ReceivedAtUtc, parcel.DeliveredAtUtc);
    }

    public async Task<ParcelDto?> DeliverParcelAsync(Guid propertyId, Guid parcelId, CancellationToken ct)
    {
        var parcel = await db.ParcelRecords.FirstOrDefaultAsync(x => x.Id == parcelId && x.PropertyId == propertyId, ct);
        if (parcel is null) return null;
        parcel.Status = ParcelStatus.Delivered;
        parcel.DeliveredAtUtc = timeProvider.GetUtcNow();
        await db.SaveChangesAsync(ct);
        return new ParcelDto(parcel.Id, parcel.UnitId, parcel.CarrierName, parcel.TrackingCode, parcel.Status, parcel.ReceivedAtUtc, parcel.DeliveredAtUtc);
    }

    public async Task<AmenityFacility> CreateFacilityAsync(Guid propertyId, CreateFacilityRequest req, CancellationToken ct)
    {
        var facility = new AmenityFacility
        {
            Id = Guid.NewGuid(),
            PropertyId = propertyId,
            Name = req.Name.Trim(),
            MaxConcurrentCapacity = Math.Max(1, req.MaxConcurrentCapacity),
            IsActive = true
        };
        db.AmenityFacilities.Add(facility);
        await db.SaveChangesAsync(ct);
        return facility;
    }

    public async Task<(bool Succeeded, string? ConflictReason, ReservationDto? Reservation)> ReserveFacilityAsync(
        Guid propertyId, CreateReservationRequest req, Guid actorUserId, CancellationToken ct)
    {
        // 15.12.2026: a time sent with a local offset (+03:00) is stored as UTC (PostgreSQL takes only UTC here).
        req = req with { StartsAtUtc = req.StartsAtUtc.ToUniversalTime(), EndsAtUtc = req.EndsAtUtc.ToUniversalTime() };
        if (req.EndsAtUtc <= req.StartsAtUtc)
            return (false, "Bitiş saati başlangıç saatinden sonra olmalıdır.", null);

        var facility = await db.AmenityFacilities.FirstOrDefaultAsync(x => x.Id == req.FacilityId && x.PropertyId == propertyId && x.IsActive, ct);
        if (facility is null) return (false, "Tesis bulunamadı.", null);

        var overlappingCount = await db.AmenityReservations.CountAsync(x =>
            x.FacilityId == facility.Id
            && !x.IsCancelled
            && x.StartsAtUtc < req.EndsAtUtc
            && x.EndsAtUtc > req.StartsAtUtc, ct);

        if (overlappingCount >= facility.MaxConcurrentCapacity)
            return (false, $"{facility.Name} için seçilen saat diliminde kapasite dolu.", null);

        var reservation = new AmenityReservation
        {
            Id = Guid.NewGuid(),
            PropertyId = propertyId,
            FacilityId = facility.Id,
            UnitId = req.UnitId,
            ReservedByUserId = actorUserId,
            StartsAtUtc = req.StartsAtUtc,
            EndsAtUtc = req.EndsAtUtc,
            IsCancelled = false,
            CreatedAtUtc = timeProvider.GetUtcNow()
        };
        db.AmenityReservations.Add(reservation);
        await db.SaveChangesAsync(ct);

        return (true, null, new ReservationDto(reservation.Id, reservation.FacilityId, reservation.UnitId, reservation.StartsAtUtc, reservation.EndsAtUtc, reservation.IsCancelled));
    }

    public async Task<MaintenanceScheduleDto> CreateMaintenanceScheduleAsync(
        Guid propertyId, CreateMaintenanceScheduleRequest req, CancellationToken ct)
    {
        var schedule = new MaintenanceSchedule
        {
            Id = Guid.NewGuid(),
            PropertyId = propertyId,
            AssetName = req.AssetName.Trim(),
            VendorName = req.VendorName?.Trim(),
            IntervalDays = Math.Max(1, req.IntervalDays),
            NextDueDate = req.NextDueDate,
            IsActive = true
        };
        db.MaintenanceSchedules.Add(schedule);
        await db.SaveChangesAsync(ct);

        var today = DateOnly.FromDateTime(timeProvider.GetUtcNow().UtcDateTime);
        return new MaintenanceScheduleDto(schedule.Id, schedule.AssetName, schedule.VendorName, schedule.IntervalDays, schedule.LastCompletedDate, schedule.NextDueDate, schedule.NextDueDate < today);
    }

    public async Task<MaintenanceScheduleDto?> CompleteMaintenanceAsync(
        Guid propertyId, Guid scheduleId, DateOnly completedDate, Guid actorUserId, CancellationToken ct)
    {
        var schedule = await db.MaintenanceSchedules.FirstOrDefaultAsync(x => x.Id == scheduleId && x.PropertyId == propertyId, ct);
        if (schedule is null) return null;

        schedule.LastCompletedDate = completedDate;
        schedule.NextDueDate = completedDate.AddDays(schedule.IntervalDays);

        db.AuditLogEntries.Add(new AuditLogEntry
        {
            Id = Guid.NewGuid(),
            PropertyId = propertyId,
            ActorUserId = actorUserId,
            Action = "PeriodicMaintenanceCompleted",
            EntityType = nameof(MaintenanceSchedule),
            EntityId = schedule.Id.ToString(),
            CreatedAtUtc = timeProvider.GetUtcNow()
        });

        await db.SaveChangesAsync(ct);
        var today = DateOnly.FromDateTime(timeProvider.GetUtcNow().UtcDateTime);
        return new MaintenanceScheduleDto(schedule.Id, schedule.AssetName, schedule.VendorName, schedule.IntervalDays, schedule.LastCompletedDate, schedule.NextDueDate, schedule.NextDueDate < today);
    }

    public async Task<IReadOnlyList<MaintenanceScheduleDto>> GetMaintenanceSchedulesAsync(Guid propertyId, DateOnly asOfDate, CancellationToken ct)
    {
        return await db.MaintenanceSchedules.AsNoTracking()
            .Where(x => x.PropertyId == propertyId && x.IsActive)
            .OrderBy(x => x.NextDueDate)
            .Select(x => new MaintenanceScheduleDto(
                x.Id, x.AssetName, x.VendorName, x.IntervalDays, x.LastCompletedDate, x.NextDueDate, x.NextDueDate < asOfDate))
            .ToListAsync(ct);
    }
}
