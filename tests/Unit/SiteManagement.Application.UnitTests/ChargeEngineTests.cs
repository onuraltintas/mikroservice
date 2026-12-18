using SiteManagement.Application.Charges;
using SiteManagement.Domain;
using Xunit;

namespace SiteManagement.Application.UnitTests;

/// <summary>The worked examples of plan section 2.4 and karar 27.11.2026, one by one.</summary>
public sealed class ChargeEngineTests
{
    private static readonly ChargeEngine.LateFeePolicy FivePercent = new(true, 5m, 0, true);

    [Fact]
    public void Coefficients_0_1_1_15_split_10000_TL_exactly_as_in_the_plan()
    {
        var units = new[] { 0m, 1m, 1m, 1.5m }.Select(c => new ChargeEngine.UnitWeight(Guid.NewGuid(), 0, 0, c)).ToList();
        var result = ChargeEngine.Distribute(DistributionMethod.Coefficient, 10_000_00, units);
        Assert.Equal([0, 2_857_15, 2_857_14, 4_285_71], units.Select(u => result[u.UnitId]));
    }

    [Fact]
    public void Equal_split_never_loses_a_kurus_and_the_remainder_rotates()
    {
        var units = Enumerable.Range(0, 3).Select(_ => new ChargeEngine.UnitWeight(Guid.NewGuid(), 0, 0, 1)).ToList();
        var first = ChargeEngine.Distribute(DistributionMethod.Equal, 10_000_00, units, rotation: 0);
        var second = ChargeEngine.Distribute(DistributionMethod.Equal, 10_000_00, units, rotation: 1);
        Assert.Equal(10_000_00, first.Values.Sum());
        Assert.Equal(3_333_34, first[units[0].UnitId]);
        Assert.Equal(3_333_34, second[units[1].UnitId]);
    }

    [Fact]
    public void Land_share_40_35_25_gives_12000_10500_7500()
    {
        var units = new[] { 40m, 35m, 25m }.Select(s => new ChargeEngine.UnitWeight(Guid.NewGuid(), s, 0, 1)).ToList();
        var result = ChargeEngine.Distribute(DistributionMethod.LandShare, 30_000_00, units);
        Assert.Equal([12_000_00, 10_500_00, 7_500_00], units.Select(u => result[u.UnitId]));
    }

    private static readonly ChargeEngine.OccupancyInput Owner = new(Guid.NewGuid(), OccupancyRole.Owner, "Malik", new(2020, 1, 1), null);

    [Fact]
    public void Split_70_30_and_without_a_tenant_everything_to_the_owner()
    {
        var tenant = new ChargeEngine.OccupancyInput(Guid.NewGuid(), OccupancyRole.Tenant, "Kiracı", new(2026, 1, 1), null);
        var shares = ChargeEngine.ResolveDebtors([Owner, tenant], ChargeAssignment.Split, 70m, new(2026, 11, 1), new(2026, 11, 30), MidMonthMoveRule.PeriodStart, 1_500_00);
        Assert.Equal(1_050_00, shares.Single(s => s.Role == OccupancyRole.Tenant).AmountMinorUnits);
        Assert.Equal(450_00, shares.Single(s => s.Role == OccupancyRole.Owner).AmountMinorUnits);

        var alone = ChargeEngine.ResolveDebtors([Owner], ChargeAssignment.Split, 70m, new(2026, 11, 1), new(2026, 11, 30), MidMonthMoveRule.PeriodStart, 1_500_00);
        Assert.Equal(1_500_00, Assert.Single(alone).AmountMinorUnits);
    }

    [Fact]
    public void A_tenant_moving_in_on_the_16th_pays_half_with_day_proration_and_nothing_with_period_start()
    {
        var tenant = new ChargeEngine.OccupancyInput(Guid.NewGuid(), OccupancyRole.Tenant, "Kiracı", new(2026, 11, 16), null);
        var prorated = ChargeEngine.ResolveDebtors([Owner, tenant], ChargeAssignment.TenantFirst, 0, new(2026, 11, 1), new(2026, 11, 30), MidMonthMoveRule.ProratedByDays, 1_500_00);
        Assert.Equal(750_00, prorated.Single(s => s.Role == OccupancyRole.Tenant).AmountMinorUnits);
        Assert.Equal(750_00, prorated.Single(s => s.Role == OccupancyRole.Owner).AmountMinorUnits);

        var periodStart = ChargeEngine.ResolveDebtors([Owner, tenant], ChargeAssignment.TenantFirst, 0, new(2026, 11, 1), new(2026, 11, 30), MidMonthMoveRule.PeriodStart, 1_500_00);
        Assert.Equal(OccupancyRole.Owner, Assert.Single(periodStart).Role);
    }

    [Fact]
    public void A_handover_day_shared_by_two_tenants_is_paid_once()
    {
        // Old records ended on the arrival day; the shared 15th must not make the unit pay 31 days of a 30-day month.
        var leaving = new ChargeEngine.OccupancyInput(Guid.NewGuid(), OccupancyRole.Tenant, "Giden", new(2025, 1, 1), new(2026, 11, 15));
        var arriving = new ChargeEngine.OccupancyInput(Guid.NewGuid(), OccupancyRole.Tenant, "Gelen", new(2026, 11, 15), null);
        var shares = ChargeEngine.ResolveDebtors([Owner, leaving, arriving], ChargeAssignment.TenantFirst, 0, new(2026, 11, 1), new(2026, 11, 30),
            MidMonthMoveRule.ProratedByDays, 3_000_00);
        Assert.Equal(3_000_00, shares.Sum(s => s.AmountMinorUnits));
        Assert.Equal(1_500_00, shares.Single(s => s.Name == "Giden").AmountMinorUnits);
        Assert.Equal(1_500_00, shares.Single(s => s.Name == "Gelen").AmountMinorUnits);
        Assert.DoesNotContain(shares, s => s.Role == OccupancyRole.Owner);
    }

    [Fact]
    public void Late_fee_examples_of_the_plan()
    {
        Assert.Equal(50_00, ChargeEngine.AccruedLateFee(1_500_00, new(2026, 11, 10), [], new(2026, 11, 30), FivePercent));
        Assert.Equal(30_00, ChargeEngine.AccruedLateFee(1_500_00, new(2026, 11, 10),
            [(new DateOnly(2026, 11, 18), 1_000_00), (new DateOnly(2026, 11, 30), 500_00)], new(2026, 11, 30), FivePercent));
        // Paid within the grace days: no fee; grace exceeded: from the due date.
        var grace = FivePercent with { GraceDays = 7 };
        Assert.Equal(0, ChargeEngine.AccruedLateFee(1_500_00, new(2026, 11, 10), [(new DateOnly(2026, 11, 16), 1_500_00)], new(2026, 11, 30), grace));
        Assert.Equal(50_00, ChargeEngine.AccruedLateFee(1_500_00, new(2026, 11, 10), [], new(2026, 11, 30), grace));
        Assert.Equal(0, ChargeEngine.AccruedLateFee(1_500_00, new(2026, 11, 10), [], new(2026, 11, 30), FivePercent with { Enabled = false }));
    }

    [Fact]
    public void Allocation_pays_the_fee_then_the_oldest_charge_and_keeps_the_rest_as_credit()
    {
        Guid sep = Guid.NewGuid(), oct = Guid.NewGuid(), fee = Guid.NewGuid();
        var items = new[]
        {
            new ChargeEngine.OpenItem(oct, false, new(2026, 10, 10), new(2026, 10, 1), 1_500_00),
            new ChargeEngine.OpenItem(sep, false, new(2026, 9, 10), new(2026, 9, 1), 1_500_00),
            new ChargeEngine.OpenItem(fee, true, new(2026, 10, 31), new(2026, 10, 31), 75_00)
        };
        var (allocations, left) = ChargeEngine.Allocate(items, 2_000_00, AllocationOrder.LateFeeFirst);
        Assert.Equal([(fee, 75_00), (sep, 1_500_00), (oct, 425_00)], allocations);
        Assert.Equal(0, left);

        var (_, credit) = ChargeEngine.Allocate(items, 4_000_00, AllocationOrder.PrincipalFirst);
        Assert.Equal(925_00, credit);
    }
}

public sealed class CardPricingTests
{
    [Fact]
    public void Commission_passed_to_the_resident_follows_the_plan_example()
    {
        Assert.Equal((38_31, 1_538_31), SiteManagement.Infrastructure.Payments.CardPaymentOperations.Price(1_500_00, 2.49m, true));
        Assert.Equal((37_35, 1_500_00), SiteManagement.Infrastructure.Payments.CardPaymentOperations.Price(1_500_00, 2.49m, false));
    }
}
