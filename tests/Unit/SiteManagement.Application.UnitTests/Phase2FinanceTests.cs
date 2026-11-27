using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using SiteManagement.Application;
using SiteManagement.Domain;
using SiteManagement.Infrastructure;
using Xunit;

namespace SiteManagement.Application.UnitTests;

public sealed class Phase2FinanceTests
{
    private static SiteManagementDbContext CreateDb()
    {
        var options = new DbContextOptionsBuilder<SiteManagementDbContext>()
            .UseInMemoryDatabase($"sm-fin-{Guid.NewGuid():N}")
            .Options;
        return new SiteManagementDbContext(options);
    }

    [Fact]
    public void EqualDistribution_PreservesExactTotalWithRemainderKurus()
    {
        var units = Enumerable.Range(1, 3).Select(i => new FinanceDistributionEngine.UnitWeightInput(
            Guid.NewGuid(), "A", i.ToString(), 100m, 0.33m, Guid.NewGuid(), $"Malik {i}", null, null)).ToList();

        var result = FinanceDistributionEngine.CalculateDistribution(
            ChargeScope.Operating, AssessmentDistributionMethod.Equal, 10_000, units);

        result.TotalAmountMinorUnits.Should().Be(10_000);
        result.Items.Select(x => x.AmountMinorUnits).Should().BeEquivalentTo([3334L, 3333L, 3333L]);
    }

    [Fact]
    public void CapitalAssessment_AlwaysTargetsOwnerEvenWhenTenantExists()
    {
        var ownerId = Guid.NewGuid();
        var tenantId = Guid.NewGuid();
        var units = new[]
        {
            new FinanceDistributionEngine.UnitWeightInput(Guid.NewGuid(), "A", "1", 100m, 1m, ownerId, "Ev Sahibi", tenantId, "Kiracı")
        };

        var capital = FinanceDistributionEngine.CalculateDistribution(ChargeScope.Capital, AssessmentDistributionMethod.FixedPerUnit, 50_000, units);
        var operating = FinanceDistributionEngine.CalculateDistribution(ChargeScope.Operating, AssessmentDistributionMethod.FixedPerUnit, 50_000, units);

        capital.Items[0].TargetOccupancyId.Should().Be(ownerId);
        capital.Items[0].TargetRole.Should().Be(OccupancyRole.Owner);
        operating.Items[0].TargetOccupancyId.Should().Be(tenantId);
        operating.Items[0].TargetRole.Should().Be(OccupancyRole.Tenant);
    }

    [Fact]
    public void KmkLateFee_CalculatesSimpleInterestWithoutCompounding()
    {
        // 1.000,00 TL (100_000 kuruş), aylık %5, 30 gün gecikme = tam 50,00 TL (5_000 kuruş)
        var fee30 = FinanceDistributionEngine.CalculateSimpleLateFeeMinorUnits(100_000, 5m, 30);
        var fee15 = FinanceDistributionEngine.CalculateSimpleLateFeeMinorUnits(100_000, 5m, 15);

        fee30.Should().Be(5_000);
        fee15.Should().Be(2_500);
    }

    [Fact]
    public async Task BidirectionalBankStatement_AppliesPaymentsAndExpenses_DeduplicatesAndLearnsRules()
    {
        await using var db = CreateDb();
        var ops = new SiteManagementOperations(db, TimeProvider.System);
        var finance = new SiteManagementFinanceOperations(db, TimeProvider.System);
        var managerId = Guid.NewGuid();

        var setup = await ops.SetupPropertyAsync(new PropertySetupRequest(
            "Güneş Sitesi", PropertyType.Complex, null, null, null, 5m, "Site Bankası", AccountType.Bank, "Garanti", "TR00", 100_000,
            [new SetupBlockInput("A Blok", 1, 2, "A")]), managerId, CancellationToken.None);

        var accountId = (await db.FinancialAccounts.FirstAsync()).Id;
        var unit1Id = setup.Blocks[0].Units[0].Id;

        await ops.TransferOccupancyAsync(setup.PropertyId, unit1Id, new TransferOccupancyRequest(
            OccupancyRole.Tenant, "Zeynep Kaya", null, null, new DateOnly(2026, 1, 1), true), managerId, CancellationToken.None);

        var csv = """
            Tarih;Aciklama;Tutar;KarsiTaraf;IBAN
            26.11.2026;Kasım Aidatı;1.450,00;Zeynep Kaya;TR1100001111
            25.11.2026;BEDAŞ Ortak Alan Elektrik;-8.420,50;BEDAŞ A.Ş.;TR2200002222
            """;

        var imported = await finance.ImportBankStatementAsync(setup.PropertyId,
            new ImportBankStatementRequest(accountId, "kasim.csv", csv), managerId, CancellationToken.None);

        imported.ImportedLineCount.Should().Be(2);
        imported.SkippedDuplicateCount.Should().Be(0);

        var incoming = imported.Lines.Single(l => l.Direction == BankLineDirection.IncomingCredit);
        var outgoing = imported.Lines.Single(l => l.Direction == BankLineDirection.OutgoingDebit);
        incoming.SuggestedUnitId.Should().Be(unit1Id);
        outgoing.SuggestedExpenseCategory.Should().Be("Elektrik");

        var applied = await finance.ApplyBankStatementAsync(setup.PropertyId, imported.ImportId, new ApplyBankStatementRequest([
            new ApplyBankStatementLineSelection(incoming.LineId, unit1Id, null, SaveAsRule: true, Ignore: false),
            new ApplyBankStatementLineSelection(outgoing.LineId, null, "Elektrik", SaveAsRule: true, Ignore: false)
        ]), managerId, CancellationToken.None);

        applied.AppliedPayments.Should().Be(1);
        applied.AppliedExpenses.Should().Be(1);
        applied.SavedRules.Should().Be(2);

        // Aynı ekstre tekrar yüklenirse mükerrer koruma devreye girmeli
        var reimport = await finance.ImportBankStatementAsync(setup.PropertyId,
            new ImportBankStatementRequest(accountId, "kasim-tekrar.csv", csv), managerId, CancellationToken.None);
        reimport.ImportedLineCount.Should().Be(0);
        reimport.SkippedDuplicateCount.Should().Be(2);
    }

    [Fact]
    public async Task ReversalAndUndocumentedExpense_MaintainImmutableAuditTrail()
    {
        await using var db = CreateDb();
        var ops = new SiteManagementOperations(db, TimeProvider.System);
        var finance = new SiteManagementFinanceOperations(db, TimeProvider.System);
        var managerId = Guid.NewGuid();

        var setup = await ops.SetupPropertyAsync(new PropertySetupRequest(
            "Yıldız Apt", PropertyType.Apartment, null, null, null, 5m, "Kasa", AccountType.Cash, null, null, 0,
            [new SetupBlockInput("Ana Bina", 1, 1, null)]), managerId, CancellationToken.None);

        var accountId = (await db.FinancialAccounts.FirstAsync()).Id;
        var unitId = setup.Blocks[0].Units[0].Id;

        var payId = await finance.RecordManualPaymentAsync(setup.PropertyId, new RecordManualPaymentRequest(
            unitId, accountId, PaymentMethod.ManualCash, 150_000, new DateOnly(2026, 11, 10), "Yanlış tutar"), managerId, CancellationToken.None);

        var reversalId = await finance.ReverseLedgerEntryAsync(setup.PropertyId, payId, "Hatalı giriş", managerId, CancellationToken.None);
        reversalId.Should().NotBeNull();

        var expense = await finance.RecordExpenseAsync(setup.PropertyId, new RecordExpenseRequest(
            accountId, "Temizlik", "Kova ve paspas", null, 35_000, new DateOnly(2026, 11, 12), HasDocument: false, "Fiş kayboldu"), managerId, CancellationToken.None);
        expense.HasDocument.Should().BeFalse();

        var attached = await finance.AttachExpenseDocumentFlagAsync(setup.PropertyId, expense.Id, managerId, CancellationToken.None);
        attached.Should().BeTrue();

        var docExpenses = await finance.GetExpensesAsync(setup.PropertyId, hasDocument: true, null, null, null, CancellationToken.None);
        docExpenses.Should().ContainSingle(x => x.Id == expense.Id);
    }
}
