using System.Text;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using SiteManagement.Application;
using SiteManagement.Domain;
using SiteManagement.Infrastructure;
using Xunit;

namespace SiteManagement.Application.UnitTests;

public sealed class Phase3Tests
{
    private static SiteManagementDbContext CreateDb()
    {
        var options = new DbContextOptionsBuilder<SiteManagementDbContext>()
            .UseInMemoryDatabase($"sm-p3-{Guid.NewGuid():N}")
            .Options;
        return new SiteManagementDbContext(options);
    }

    [Fact]
    public async Task ResidentSummary_EnforcesKvkkIsolation_NeverExposesNeighborDebts()
    {
        await using var db = CreateDb();
        var ops = new SiteManagementOperations(db, TimeProvider.System);
        var finance = new SiteManagementFinanceOperations(db, TimeProvider.System);
        var p3 = new SiteManagementPhase3Operations(db, TimeProvider.System);

        var managerId = Guid.NewGuid();
        var residentA = Guid.NewGuid();
        var residentB = Guid.NewGuid();

        var setup = await ops.SetupPropertyAsync(new PropertySetupRequest(
            "Huzur Apt", PropertyType.Apartment, null, null, null, 5m, "Kasa", AccountType.Cash, null, null, 0,
            [new SetupBlockInput("Ana Bina", 1, 2, null)]), managerId, CancellationToken.None);

        var unitA = setup.Blocks[0].Units[0].Id;
        var unitB = setup.Blocks[0].Units[1].Id;
        var occA = Guid.NewGuid();
        var occB = Guid.NewGuid();

        db.UnitOccupancies.AddRange(
            new UnitOccupancy { Id = occA, PropertyId = setup.PropertyId, UnitId = unitA, IdentityUserId = residentA, Role = OccupancyRole.Tenant, FullName = "Sakin A", StartDate = new DateOnly(2026, 1, 1), IsActive = true, CreatedAtUtc = DateTimeOffset.UtcNow },
            new UnitOccupancy { Id = occB, PropertyId = setup.PropertyId, UnitId = unitB, IdentityUserId = residentB, Role = OccupancyRole.Owner, FullName = "Komşu B", StartDate = new DateOnly(2026, 1, 1), IsActive = true, CreatedAtUtc = DateTimeOffset.UtcNow }
        );
        await db.SaveChangesAsync();

        foreach (var (unit, occ) in new[] { (unitA, occA), (unitB, occB) })
            db.LedgerEntries.Add(new LedgerEntry
            {
                Id = Guid.NewGuid(), PropertyId = setup.PropertyId, UnitId = unit, UnitOccupancyId = occ, EntryType = LedgerEntryType.AssessmentDebit, AmountMinorUnits = 100_000,
                EntryDate = new DateOnly(2026, 11, 1), DueDate = new DateOnly(2026, 11, 15), Description = "Kasım Aidatı", CreatedByUserId = managerId,
                CreatedAtUtc = DateTimeOffset.UtcNow
            });
        await db.SaveChangesAsync();

        // Sadece Komşu B'ye ekstra özel borç yazalım
        db.LedgerEntries.Add(new LedgerEntry
        {
            Id = Guid.NewGuid(), PropertyId = setup.PropertyId, UnitId = unitB,
            EntryType = LedgerEntryType.AssessmentDebit, AmountMinorUnits = 500_000,
            EntryDate = new DateOnly(2026, 11, 5), Description = "Komşu B Özel Borç", CreatedByUserId = managerId, CreatedAtUtc = DateTimeOffset.UtcNow
        });
        await db.SaveChangesAsync();

        var summaryA = await p3.GetResidentSummaryAsync(setup.PropertyId, residentA, CancellationToken.None);
        summaryA.Should().NotBeNull();
        summaryA!.PersonalBalanceMinorUnits.Should().Be(100_000);
        summaryA.PersonalEntries.Should().OnlyContain(e => !e.Description.Contains("Komşu B"));
    }

    [Fact]
    public async Task UnitBalancesAgingAndCsvExport_ComputeBucketsAndUtf8BomCsv()
    {
        await using var db = CreateDb();
        var ops = new SiteManagementOperations(db, TimeProvider.System);
        var finance = new SiteManagementFinanceOperations(db, TimeProvider.System);
        var p3 = new SiteManagementPhase3Operations(db, TimeProvider.System);
        var managerId = Guid.NewGuid();

        var setup = await ops.SetupPropertyAsync(new PropertySetupRequest(
            "Vadi Sitesi", PropertyType.Complex, null, null, null, 5m, "Banka", AccountType.Bank, null, null, 0,
            [new SetupBlockInput("A Blok", 1, 1, "A")]), managerId, CancellationToken.None);

        var charges = new SiteManagement.Infrastructure.Charges.ChargeOperations(db, TimeProvider.System);
        var aidat = (await charges.GetChargeTypesAsync(setup.PropertyId, CancellationToken.None)).First(t => t.Code == "AIDAT").Id;
        await charges.CreateAsync(setup.PropertyId, new SiteManagement.Application.Charges.ChargeRequest(
            aidat, DistributionMethod.FixedPerUnit, 150_000, "2026-09", new DateOnly(2026, 9, 15), "Eylül Aidatı", null, null, Publish: true),
            ChargeBatchKind.Bulk, managerId, CancellationToken.None);

        var aging = await p3.GetUnitBalancesWithAgingAsync(setup.PropertyId, new DateOnly(2026, 11, 27), CancellationToken.None);
        aging.Should().HaveCount(1);
        aging[0].BalanceMinorUnits.Should().Be(150_000);
        aging[0].AgingBucket.Should().Be("61–90 Gün");

        // 07.12.2026: the export is Excel (was CSV); the movement and its Turkish type are in the sheet.
        var xlsx = await p3.ExportLedgerXlsxAsync(setup.PropertyId,
            new LedgerFilterQuery(null, null, null, null, null, null, null, null, "Eylül"), CancellationToken.None);
        var rows = SiteManagement.Infrastructure.Imports.UnitImportFile.ReadXlsx(xlsx);
        rows.Should().Contain(r => r.Contains("Eylül Aidatı") && r.Contains("Borç") && r.Contains("1500"));
    }

    [Fact]
    public async Task AnnouncementsAndTickets_TrackLifecycleAndAuditLog()
    {
        await using var db = CreateDb();
        var ops = new SiteManagementOperations(db, TimeProvider.System);
        var p3 = new SiteManagementPhase3Operations(db, TimeProvider.System);
        var managerId = Guid.NewGuid();
        var residentId = Guid.NewGuid();

        var setup = await ops.SetupPropertyAsync(new PropertySetupRequest(
            "Deniz Apt", PropertyType.Apartment, null, null, null, 5m, "Kasa", AccountType.Cash, null, null, 0,
            [new SetupBlockInput("Ana Bina", 1, 1, null)]), managerId, CancellationToken.None);

        await p3.CreateAnnouncementAsync(setup.PropertyId, new CreateAnnouncementRequest("Bakım", "Asansör bakımı", true), managerId, CancellationToken.None);
        var ticket = await p3.CreateTicketAsync(setup.PropertyId, new CreateTicketRequest(null, "Elektrik", "Lamba bozuk", "2. kat", true), residentId, CancellationToken.None);
        var resolved = await p3.UpdateTicketStatusAsync(setup.PropertyId, ticket.Id, new UpdateTicketStatusRequest(TicketStatus.Resolved, "Değiştirildi"), managerId, CancellationToken.None);

        resolved!.Status.Should().Be(TicketStatus.Resolved);
        (await p3.GetAnnouncementsAsync(setup.PropertyId, CancellationToken.None)).Should().HaveCount(1);
        (await p3.GetAuditLogsAsync(setup.PropertyId, 50, CancellationToken.None)).Should().Contain(a => a.Action == "TicketStatusChanged:Resolved");
    }
}
