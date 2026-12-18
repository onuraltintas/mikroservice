using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using SiteManagement.Application;
using SiteManagement.Domain;
using SiteManagement.Infrastructure;
using Xunit;

namespace SiteManagement.Application.UnitTests;

public sealed class Phase1Tests
{
    private static SiteManagementDbContext CreateDb()
    {
        var options = new DbContextOptionsBuilder<SiteManagementDbContext>()
            .UseInMemoryDatabase($"sm-test-{Guid.NewGuid():N}")
            .Options;
        return new SiteManagementDbContext(options);
    }

    [Fact]
    public void UnitCsvImportParser_ParsesTurkishSemicolonCsvWithOwnerAndTenant()
    {
        var csv = """
            Blok;DaireNo;Kat;m2;ArsaPayi;Malik;MalikTel;Kiraci;KiraciTel
            A Blok;1;1;115,5;0.04;Ahmet Yılmaz;05321112233;Zeynep Kaya;05334445566
            B Blok;2;2;90;0.03;Murat Özkan;05329998877;;
            """;

        var (rows, errors) = UnitCsvImportParser.Parse(csv);

        errors.Should().BeEmpty();
        rows.Should().HaveCount(2);
        rows[0].BlockName.Should().Be("A Blok");
        rows[0].AreaSquareMeters.Should().Be(115.5m);
        rows[0].OwnerFullName.Should().Be("Ahmet Yılmaz");
        rows[0].TenantFullName.Should().Be("Zeynep Kaya");
        rows[1].TenantFullName.Should().BeNull();
    }

    [Fact]
    public async Task SetupProperty_SingleApartment_CreatesDefaultBlockUnitsAccountAndAuditLog()
    {
        await using var db = CreateDb();
        var ops = new SiteManagementOperations(db, TimeProvider.System);
        var managerId = Guid.NewGuid();

        var result = await ops.SetupPropertyAsync(new PropertySetupRequest(
            Name: "Çınar Apartmanı",
            PropertyType: PropertyType.Apartment,
            City: "İstanbul",
            District: "Kadıköy",
            Address: null,
            MonthlyLateFeePercent: 5m,
            OpeningAccountName: "Apartman Kasası",
            OpeningAccountType: AccountType.Cash,
            BankName: null,
            Iban: null,
            OpeningBalanceMinorUnits: 1250000,
            Blocks: [new SetupBlockInput("Ana Bina", 4, 2, null)]),
            managerId,
            CancellationToken.None);

        result.Blocks.Should().HaveCount(1);
        result.Blocks[0].IsDefault.Should().BeTrue();
        result.Blocks[0].Units.Should().HaveCount(8);
        (await db.FinancialAccounts.CountAsync()).Should().Be(1);
        (await db.AuditLogEntries.CountAsync(x => x.Action == "PropertySetupCompleted")).Should().Be(1);
    }

    [Fact]
    public async Task TransferOccupancy_ClosesPreviousTenantAndPreservesHistory()
    {
        await using var db = CreateDb();
        var ops = new SiteManagementOperations(db, TimeProvider.System);
        var managerId = Guid.NewGuid();

        var setup = await ops.SetupPropertyAsync(new PropertySetupRequest(
            "Park Site", PropertyType.Complex, null, null, null, 5m, "Banka", AccountType.Bank, null, null, 0,
            [new SetupBlockInput("A Blok", 1, 1, "A")]), managerId, CancellationToken.None);

        var unitId = setup.Blocks[0].Units[0].Id;

        await ops.TransferOccupancyAsync(setup.PropertyId, unitId, new TransferOccupancyRequest(
            OccupancyRole.Tenant, "Eski Kiracı", null, null, new DateOnly(2025, 1, 1), true), managerId, CancellationToken.None);

        await ops.TransferOccupancyAsync(setup.PropertyId, unitId, new TransferOccupancyRequest(
            OccupancyRole.Tenant, "Yeni Kiracı", null, null, new DateOnly(2026, 11, 1), true), managerId, CancellationToken.None);

        var all = await db.UnitOccupancies.Where(x => x.UnitId == unitId).ToListAsync();
        all.Should().HaveCount(2);
        all.Single(x => x.FullName == "Eski Kiracı").IsActive.Should().BeFalse();
        all.Single(x => x.FullName == "Eski Kiracı").EndDate.Should().Be(new DateOnly(2026, 10, 31));
        all.Single(x => x.FullName == "Yeni Kiracı").IsActive.Should().BeTrue();
    }

    [Fact]
    public async Task CmsUpsert_OnlyReturnsPublishedSectionsOnPublicStore()
    {
        await using var db = CreateDb();
        var ops = new SiteManagementOperations(db, TimeProvider.System);
        var store = new SiteManagementStore(db);
        var adminId = Guid.NewGuid();

        await ops.UpsertCmsSectionAsync(new UpsertCmsSectionRequest("hero", "Yayındaki Başlık", "Alt", "{}", true, 1), adminId, CancellationToken.None);
        await ops.UpsertCmsSectionAsync(new UpsertCmsSectionRequest("draft-promo", "Taslak", null, "{}", false, 2), adminId, CancellationToken.None);

        var published = await store.GetPublishedCmsSectionsAsync(CancellationToken.None);
        published.Should().HaveCount(1);
        published[0].SectionKey.Should().Be("hero");
    }
}
