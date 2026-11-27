using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using SiteManagement.Application;
using SiteManagement.Domain;
using SiteManagement.Infrastructure;
using Xunit;

namespace SiteManagement.Application.UnitTests;

public sealed class Phase5ResidenceTests
{
    private static SiteManagementDbContext CreateDb()
    {
        var options = new DbContextOptionsBuilder<SiteManagementDbContext>()
            .UseInMemoryDatabase($"sm-p5-{Guid.NewGuid():N}")
            .Options;
        return new SiteManagementDbContext(options);
    }

    [Fact]
    public void UtilityMeterEngine_30Fixed70Consumption_PreservesExactInvoiceTotal()
    {
        var u1 = Guid.NewGuid();
        var u2 = Guid.NewGuid();
        var u3 = Guid.NewGuid();

        var result = UtilityMeterEngine.Calculate(
            totalInvoiceMinorUnits: 100_000, // 1.000,00 TL
            fixedSharePercent: 30m,
            readings: [
                new MeterReadingInput(u1, 100m, 150m, 100m), // tüketim 50
                new MeterReadingInput(u2, 200m, 225m, 100m), // tüketim 25
                new MeterReadingInput(u3, 300m, 325m, 100m)  // tüketim 25
            ]);

        result.DistributedTotalMinorUnits.Should().Be(100_000);
        // u1 tüketimin %50'sini yaptı: 10.000 (sabit 1/3) + 35.000 (tüketim 1/2) = 45.000 kuruş (yuvarlama +/-1)
        result.Items[0].TotalMinorUnits.Should().BeInRange(45_000, 45_001);
    }

    [Fact]
    public async Task VisitorQrPass_ChecksInOnceAndRejectsReuse()
    {
        await using var db = CreateDb();
        var ops = new SiteManagementPhase5Operations(db, TimeProvider.System);
        var propId = Guid.NewGuid();
        var unitId = Guid.NewGuid();
        var now = DateTimeOffset.UtcNow;

        var pass = await ops.CreateVisitorPassAsync(propId, new CreateVisitorPassRequest(
            unitId, "Emre Karahan", "34 ABC 123", now.AddHours(-1), now.AddHours(4)), Guid.NewGuid(), CancellationToken.None);

        var first = await ops.CheckInVisitorByQrAsync(propId, pass.QrToken, Guid.NewGuid(), CancellationToken.None);
        var second = await ops.CheckInVisitorByQrAsync(propId, pass.QrToken, Guid.NewGuid(), CancellationToken.None);

        first.Succeeded.Should().BeTrue();
        first.Pass!.Status.Should().Be(VisitorPassStatus.CheckedIn);
        second.Succeeded.Should().BeFalse();
    }

    [Fact]
    public async Task FacilityReservation_PreventsOverlappingWhenCapacityFull()
    {
        await using var db = CreateDb();
        var ops = new SiteManagementPhase5Operations(db, TimeProvider.System);
        var propId = Guid.NewGuid();

        var court = await ops.CreateFacilityAsync(propId, new CreateFacilityRequest("Tenis Kortu", MaxConcurrentCapacity: 1), CancellationToken.None);
        var start = new DateTimeOffset(2026, 11, 28, 18, 0, 0, TimeSpan.Zero);
        var end = start.AddHours(1);

        var r1 = await ops.ReserveFacilityAsync(propId, new CreateReservationRequest(court.Id, Guid.NewGuid(), start, end), Guid.NewGuid(), CancellationToken.None);
        var r2 = await ops.ReserveFacilityAsync(propId, new CreateReservationRequest(court.Id, Guid.NewGuid(), start.AddMinutes(30), end.AddMinutes(30)), Guid.NewGuid(), CancellationToken.None);

        r1.Succeeded.Should().BeTrue();
        r2.Succeeded.Should().BeFalse();
        r2.ConflictReason.Should().Contain("kapasite dolu");
    }

    [Fact]
    public async Task PeriodicMaintenance_AdvancesNextDueDateAndWritesAuditLog()
    {
        await using var db = CreateDb();
        var ops = new SiteManagementPhase5Operations(db, TimeProvider.System);
        var propId = Guid.NewGuid();

        var sched = await ops.CreateMaintenanceScheduleAsync(propId, new CreateMaintenanceScheduleRequest(
            "Asansör", "Otis", IntervalDays: 30, NextDueDate: new DateOnly(2026, 11, 27)), CancellationToken.None);

        var completed = await ops.CompleteMaintenanceAsync(propId, sched.Id, new DateOnly(2026, 11, 27), Guid.NewGuid(), CancellationToken.None);

        completed.Should().NotBeNull();
        completed!.LastCompletedDate.Should().Be(new DateOnly(2026, 11, 27));
        completed.NextDueDate.Should().Be(new DateOnly(2026, 12, 27));
        (await db.AuditLogEntries.CountAsync(x => x.Action == "PeriodicMaintenanceCompleted")).Should().Be(1);
    }
}
