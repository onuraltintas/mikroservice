using SiteManagement.Domain;

namespace SiteManagement.Application.Charges;

/// <summary>Pure finance rules of plan section 2 (no database): debtors, distribution, allocation, late fees.</summary>
public static class ChargeEngine
{
    public sealed record OccupancyInput(Guid Id, OccupancyRole Role, string Name, DateOnly Start, DateOnly? End);

    public sealed record DebtorShare(Guid? OccupancyId, OccupancyRole? Role, string Name, long AmountMinorUnits);

    /// <summary>The occupancies active on <paramref name="day"/>.</summary>
    public static IEnumerable<OccupancyInput> ActiveOn(IEnumerable<OccupancyInput> occupancies, DateOnly day) =>
        occupancies.Where(o => o.Start <= day && (o.End is null || o.End >= day));

    /// <summary>
    /// Plan 2.2 and karar 27.11.2026: who owes <paramref name="amount"/> of a unit for the period starting on
    /// <paramref name="periodStart"/>. Tenant first, owner always, or split by percent (kuruş remainder to the owner).
    /// With <see cref="MidMonthMoveRule.ProratedByDays"/> a tenancy that starts or ends inside the period is split by days.
    /// </summary>
    public static IReadOnlyList<DebtorShare> ResolveDebtors(
        IReadOnlyList<OccupancyInput> occupancies, ChargeAssignment assignment, decimal tenantSharePercent,
        DateOnly periodStart, DateOnly periodEnd, MidMonthMoveRule rule, long amount)
    {
        if (amount <= 0) return [];
        var owner = ActiveOn(occupancies, periodStart).Where(o => o.Role == OccupancyRole.Owner).OrderBy(o => o.Start).FirstOrDefault()
            ?? occupancies.Where(o => o.Role == OccupancyRole.Owner && o.Start <= periodEnd && (o.End is null || o.End >= periodStart))
                .OrderBy(o => o.Start).FirstOrDefault();
        DebtorShare Owner(long value) => new(owner?.Id, owner is null ? null : OccupancyRole.Owner, owner?.Name ?? "Malik tanımsız", value);

        if (assignment == ChargeAssignment.OwnerAlways)
            return [Owner(amount)];

        var tenants = occupancies.Where(o => o.Role == OccupancyRole.Tenant && o.Start <= periodEnd && (o.End is null || o.End >= periodStart)).ToList();

        // Tenant portion of the amount (all of it for TenantFirst).
        var tenantPortion = assignment == ChargeAssignment.Split
            ? (long)Math.Floor(amount * Math.Clamp(tenantSharePercent, 0m, 100m) / 100m)
            : amount;

        var shares = new List<DebtorShare>();
        long assignedToTenants = 0;
        if (rule == MidMonthMoveRule.PeriodStart)
        {
            var tenant = ActiveOn(tenants, periodStart).OrderByDescending(t => t.Start).FirstOrDefault();
            if (tenant is not null && tenantPortion > 0)
            {
                shares.Add(new DebtorShare(tenant.Id, OccupancyRole.Tenant, tenant.Name, tenantPortion));
                assignedToTenants = tenantPortion;
            }
        }
        else
        {
            var days = periodEnd.DayNumber - periodStart.DayNumber + 1;
            // 18.12.2026: a day is paid once; a handover day shared by the leaving and the arriving tenant goes to the one leaving.
            var coveredTo = periodStart.DayNumber - 1;
            foreach (var tenant in tenants.OrderBy(t => t.Start))
            {
                var from = Math.Max(Math.Max(tenant.Start.DayNumber, periodStart.DayNumber), coveredTo + 1);
                var to = Math.Min((tenant.End ?? periodEnd).DayNumber, periodEnd.DayNumber);
                if (to < from) continue;
                coveredTo = to;
                var part = (long)Math.Floor(tenantPortion * (decimal)(to - from + 1) / days);
                if (part <= 0) continue;
                shares.Add(new DebtorShare(tenant.Id, OccupancyRole.Tenant, tenant.Name, part));
                assignedToTenants += part;
            }
        }

        var ownerPart = amount - assignedToTenants;
        if (ownerPart > 0) shares.Add(Owner(ownerPart));
        return shares;
    }

    public sealed record UnitWeight(Guid UnitId, decimal LandShare, decimal SquareMeters, decimal Coefficient);

    /// <summary>
    /// Distributes a total (or a per-unit amount) over units without losing a kuruş. Units with weight zero get
    /// nothing (e.g. coefficient 0 for the ground floor's lift cost); the remainder goes one kuruş at a time to units
    /// with a positive weight, starting at <paramref name="rotation"/> so the same unit is not always the one to pay it.
    /// </summary>
    public static IReadOnlyDictionary<Guid, long> Distribute(
        DistributionMethod method, long amount, IReadOnlyList<UnitWeight> units, int rotation = 0)
    {
        var result = units.ToDictionary(u => u.UnitId, _ => 0L);
        if (units.Count == 0 || amount <= 0) return result;
        if (method == DistributionMethod.FixedPerUnit)
        {
            foreach (var unit in units) result[unit.UnitId] = unit.Coefficient <= 0 ? 0 : amount;
            return result;
        }

        var weights = units.Select(u => method switch
        {
            DistributionMethod.LandShare => u.LandShare > 0 ? u.LandShare * u.Coefficient : u.Coefficient,
            DistributionMethod.SquareMeters => u.SquareMeters > 0 ? u.SquareMeters * u.Coefficient : u.Coefficient,
            DistributionMethod.Coefficient => u.Coefficient,
            _ => u.Coefficient > 0 ? 1m : 0m
        }).Select(w => w < 0 ? 0 : w).ToArray();

        var total = weights.Sum();
        if (total <= 0) return result;

        long allocated = 0;
        for (var i = 0; i < units.Count; i++)
        {
            var share = (long)Math.Floor(amount * weights[i] / total);
            result[units[i].UnitId] = share;
            allocated += share;
        }

        var positive = Enumerable.Range(0, units.Count).Where(i => weights[i] > 0).ToArray();
        var remainder = amount - allocated;
        for (var k = 0; k < remainder; k++)
        {
            var index = positive[(Math.Abs(rotation) + k) % positive.Length];
            result[units[index].UnitId] += 1;
        }

        return result;
    }

    public sealed record OpenItem(Guid ChargeId, bool IsLateFee, DateOnly DueDate, DateOnly EntryDate, long Remaining);

    /// <summary>Plan 2.4: allocates a payment to open charges; whatever is left becomes the unit's credit.</summary>
    public static (IReadOnlyList<(Guid ChargeId, long Amount)> Allocations, long Leftover) Allocate(
        IReadOnlyList<OpenItem> items, long amount, AllocationOrder order)
    {
        var ordered = order == AllocationOrder.LateFeeFirst
            ? items.OrderByDescending(i => i.IsLateFee).ThenBy(i => i.DueDate).ThenBy(i => i.EntryDate)
            : items.OrderBy(i => i.DueDate).ThenBy(i => i.IsLateFee).ThenBy(i => i.EntryDate);

        var result = new List<(Guid, long)>();
        var left = amount;
        foreach (var item in ordered)
        {
            if (left <= 0) break;
            if (item.Remaining <= 0) continue;
            var take = Math.Min(left, item.Remaining);
            result.Add((item.ChargeId, take));
            left -= take;
        }

        return (result, left);
    }

    public sealed record LateFeePolicy(bool Enabled, decimal MonthlyPercent, int GraceDays, bool FromDueDate);

    /// <summary>
    /// Plan 2.4: KMK m.20 simple late fee, by day: Σ outstanding × monthly rate × days / 30, until
    /// <paramref name="asOf"/> or full payment. Paid in full within the grace days → no fee. No fee on a fee.
    /// </summary>
    public static long AccruedLateFee(long amount, DateOnly dueDate, IReadOnlyList<(DateOnly Date, long Amount)> payments,
        DateOnly asOf, LateFeePolicy policy)
    {
        if (!policy.Enabled || policy.MonthlyPercent <= 0 || amount <= 0 || asOf <= dueDate) return 0;

        var ordered = payments.Where(p => p.Amount > 0).OrderBy(p => p.Date).ToList();
        long running = 0;
        DateOnly? paidInFullOn = null;
        foreach (var payment in ordered)
        {
            running += payment.Amount;
            if (running >= amount) { paidInFullOn = payment.Date; break; }
        }

        var graceEnd = dueDate.AddDays(Math.Max(0, policy.GraceDays));
        if (paidInFullOn is { } full && full <= graceEnd) return 0;
        if (paidInFullOn is null && asOf <= graceEnd) return 0;

        var start = policy.FromDueDate ? dueDate : graceEnd;
        var end = paidInFullOn is { } done && done < asOf ? done : asOf;
        if (end <= start) return 0;

        decimal fee = 0;
        var outstanding = amount - ordered.Where(p => p.Date <= start).Sum(p => p.Amount);
        var cursor = start;
        foreach (var payment in ordered.Where(p => p.Date > start && p.Date <= end))
        {
            fee += Math.Max(0, outstanding) * (payment.Date.DayNumber - cursor.DayNumber);
            outstanding -= payment.Amount;
            cursor = payment.Date;
        }

        fee += Math.Max(0, outstanding) * (end.DayNumber - cursor.DayNumber);
        return (long)Math.Round(fee * policy.MonthlyPercent / 100m / 30m, 0, MidpointRounding.AwayFromZero);
    }

    public static string PeriodOf(DateOnly day) => $"{day.Year:D4}-{day.Month:D2}";

    public static DateOnly PeriodStart(string period) =>
        DateOnly.ParseExact(period + "-01", "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);

    public static DateOnly PeriodEnd(string period) => PeriodStart(period).AddMonths(1).AddDays(-1);

    public static DateOnly DayInMonth(string period, int day)
    {
        var start = PeriodStart(period);
        return start.AddDays(Math.Clamp(day, 1, DateTime.DaysInMonth(start.Year, start.Month)) - 1);
    }
}
