using Microsoft.EntityFrameworkCore;
using SiteManagement.Application.Charges;
using SiteManagement.Domain;

namespace SiteManagement.Infrastructure.Charges;

/// <summary>
/// 16.12.2026: every unit's balance on one list, settling a unit's advance (credit) and moving a payment between charges.
/// </summary>
public sealed partial class ChargeOperations
{
    public async Task<IReadOnlyList<UnitBalanceRowDto>> GetBalancesAsync(Guid propertyId, CancellationToken ct)
    {
        var today = Today;
        var units = await (from u in db.Units.AsNoTracking()
                           join b in db.Blocks.AsNoTracking() on u.BlockId equals b.Id
                           where u.PropertyId == propertyId && u.IsActive
                           select new { u.Id, BlockName = b.Name, u.UnitNumber }).ToListAsync(ct);
        var residents = (await db.UnitOccupancies.AsNoTracking()
                .Where(o => o.PropertyId == propertyId && o.IsActive)
                .Select(o => new { o.UnitId, o.Role, o.FullName, o.StartDate }).ToListAsync(ct))
            .GroupBy(o => o.UnitId)
            .ToDictionary(g => g.Key, g => g.OrderByDescending(o => o.Role == OccupancyRole.Tenant).ThenByDescending(o => o.StartDate).First().FullName);

        var open = await db.Charges.AsNoTracking()
            .Where(c => c.PropertyId == propertyId && (c.Status == ChargeStatus.Open || c.Status == ChargeStatus.PartiallyPaid))
            .Where(c => db.ChargeBatches.Any(b => b.Id == c.BatchId && b.Status == ChargeBatchStatus.Published))
            .Select(c => new { c.UnitId, Remaining = c.AmountMinorUnits - c.PaidMinorUnits, c.DueDate }).ToListAsync(ct);
        var openByUnit = open.Where(c => c.Remaining > 0).GroupBy(c => c.UnitId).ToDictionary(g => g.Key, g => g.ToList());

        var credit = await CreditByUnitAsync(propertyId, null, ct);

        return units
            .Select(u =>
            {
                var items = openByUnit.GetValueOrDefault(u.Id) ?? [];
                var openSum = items.Sum(i => i.Remaining);
                var cr = credit.GetValueOrDefault(u.Id);
                return new UnitBalanceRowDto(u.Id, u.BlockName, u.UnitNumber, residents.GetValueOrDefault(u.Id), openSum,
                    items.Where(i => i.DueDate < today).Sum(i => i.Remaining), items.Count,
                    items.Count == 0 ? null : items.Min(i => i.DueDate), cr, openSum - cr);
            })
            .OrderBy(r => r.BlockName, StringComparer.Create(System.Globalization.CultureInfo.GetCultureInfo("tr-TR"), true))
            .ThenBy(r => NaturalKey(r.UnitNumber), StringComparer.Ordinal)
            .ToList();
    }

    /// <summary>The unallocated part of every non-reversed payment, summed per unit (a payment never counts below zero).</summary>
    private async Task<Dictionary<Guid, long>> CreditByUnitAsync(Guid propertyId, Guid? unitId, CancellationToken ct)
    {
        var payments = await db.LedgerEntries.AsNoTracking()
            .Where(e => e.PropertyId == propertyId && e.EntryType == LedgerEntryType.PaymentCredit && e.UnitId != null
                && (unitId == null || e.UnitId == unitId)
                && !db.LedgerEntries.Any(r => r.ReversalOfEntryId == e.Id))
            .Select(e => new { e.Id, UnitId = e.UnitId!.Value, e.AmountMinorUnits }).ToListAsync(ct);
        var ids = payments.Select(p => p.Id).ToHashSet();
        var used = (await db.PaymentAllocations.AsNoTracking()
                .Where(a => a.PropertyId == propertyId && !a.IsReleased)
                .GroupBy(a => a.PaymentLedgerEntryId).Select(g => new { g.Key, Sum = g.Sum(a => a.AmountMinorUnits) }).ToListAsync(ct))
            .Where(u => ids.Contains(u.Key)).ToDictionary(u => u.Key, u => u.Sum);
        return payments.GroupBy(p => p.UnitId)
            .ToDictionary(g => g.Key, g => g.Sum(p => Math.Max(0, p.AmountMinorUnits - used.GetValueOrDefault(p.Id))));
    }

    /// <summary>"H-12" sorts after "H-5": digits are padded so the numbers compare as numbers.</summary>
    private static string NaturalKey(string value) =>
        System.Text.RegularExpressions.Regex.Replace(value ?? "", @"\d+", m => m.Value.PadLeft(8, '0'));

    public async Task<IReadOnlyList<UnitPaymentDto>?> GetUnitPaymentsAsync(Guid propertyId, Guid unitId, CancellationToken ct)
    {
        if (!await db.Units.AnyAsync(u => u.Id == unitId && u.PropertyId == propertyId, ct)) return null;
        var entries = await db.LedgerEntries.AsNoTracking()
            .Where(e => e.PropertyId == propertyId && e.UnitId == unitId && e.EntryType == LedgerEntryType.PaymentCredit
                && !db.LedgerEntries.Any(r => r.ReversalOfEntryId == e.Id))
            .OrderByDescending(e => e.EntryDate).ThenByDescending(e => e.CreatedAtUtc)
            .ToListAsync(ct);
        return await ToPaymentDtosAsync(propertyId, entries, ct);
    }

    private async Task<List<UnitPaymentDto>> ToPaymentDtosAsync(Guid propertyId, IReadOnlyList<LedgerEntry> entries, CancellationToken ct)
    {
        var ids = entries.Select(e => e.Id).ToList();
        var allocations = await (from a in db.PaymentAllocations.AsNoTracking()
                                 join c in db.Charges.AsNoTracking() on a.ChargeId equals c.Id
                                 join t in db.ChargeTypes.AsNoTracking() on c.ChargeTypeId equals t.Id
                                 where ids.Contains(a.PaymentLedgerEntryId) && !a.IsReleased
                                 orderby c.DueDate
                                 select new { a.PaymentLedgerEntryId, a.ChargeId, c.Description, c.Period, TypeName = t.Name, a.AmountMinorUnits })
            .ToListAsync(ct);
        var byPayment = allocations.GroupBy(a => a.PaymentLedgerEntryId).ToDictionary(g => g.Key, g => g.ToList());
        return entries.Select(e =>
        {
            var items = byPayment.GetValueOrDefault(e.Id) ?? [];
            // One charge can get two rows from the same payment (e.g. allocated, then topped up): show it once.
            var merged = items.GroupBy(a => a.ChargeId)
                .Select(g => new UnitPaymentAllocationDto(g.Key, g.First().Description, g.First().Period, g.First().TypeName, g.Sum(a => a.AmountMinorUnits)))
                .ToList();
            var allocated = merged.Sum(a => a.AmountMinorUnits);
            return new UnitPaymentDto(e.Id, e.EntryDate, e.AmountMinorUnits, e.ReceiptNumber, e.Description, e.PaymentMethod,
                allocated, e.AmountMinorUnits - allocated, merged);
        }).ToList();
    }

    public async Task<ApplyCreditResultDto> ApplyUnitCreditAsync(Guid propertyId, Guid unitId, Guid actor, CancellationToken ct)
    {
        var before = await CreditOfUnitAsync(propertyId, unitId, ct);
        if (before <= 0) throw new FinanceRuleException("Credit.None", "Bu dairenin avansı yok.");
        await ApplyCreditAsync(propertyId, unitId, actor, ct);
        var after = await CreditOfUnitAsync(propertyId, unitId, ct);
        Audit(propertyId, actor, "CreditApplied", nameof(Unit), unitId.ToString(), new { before, after });
        await db.SaveChangesAsync(ct);
        return new ApplyCreditResultDto(before - after, after);
    }

    /// <summary>
    /// Refund of an advance, step 1: a published "Avans iadesi" charge of the DIGER type that only this unit's credit pays.
    /// The money leaving the bank is recorded as an expense by the caller.
    /// </summary>
    public async Task<Guid> CreateCreditRefundChargeAsync(Guid propertyId, Guid unitId, long amount, DateOnly date, string? description,
        Guid actor, CancellationToken ct)
    {
        if (amount <= 0) throw new FinanceRuleException("Credit.Amount", "İade tutarı sıfırdan büyük olmalıdır.");
        var credit = await CreditOfUnitAsync(propertyId, unitId, ct);
        if (credit <= 0) throw new FinanceRuleException("Credit.None", "Bu dairenin avansı yok.");
        if (amount > credit)
            throw new FinanceRuleException("Credit.TooMuch", $"İade tutarı avanstan ({credit / 100m:N2} ₺) fazla olamaz.");
        await EnsurePeriodOpenAsync(propertyId, date, ct);
        // The "Diğer" type came with the old-program import; a site without it gets one here.
        var type = await db.ChargeTypes.AsNoTracking().FirstOrDefaultAsync(t => t.PropertyId == propertyId && t.Code == "DIGER", ct);
        if (type is null)
        {
            await EnsureDefaultTypesAsync(propertyId, ct);
            type = new ChargeType
            {
                Id = Guid.NewGuid(), PropertyId = propertyId, Code = "DIGER", Name = "Diğer", Color = "#64748B", Assignment = ChargeAssignment.TenantFirst,
                LateFeeApplies = false, CardPayable = true, SortOrder = 90, CreatedAtUtc = Now
            };
            db.ChargeTypes.Add(type);
            await db.SaveChangesAsync(ct);
        }

        var text = "Avans iadesi" + (string.IsNullOrWhiteSpace(description) ? "" : " · " + description.Trim());
        var batch = await CreateAsync(propertyId, new ChargeRequest(type.Id, DistributionMethod.FixedPerUnit, amount, ChargeEngine.PeriodOf(date), date,
            Trim320(text), new ChargeScopeInput(UnitIds: [unitId]), [new UnitAmountInput(unitId, amount)], Publish: false),
            ChargeBatchKind.Single, actor, ct);
        await PublishAsync(propertyId, batch.Id, actor, ct, applyCredit: false);

        var charge = await db.Charges.FirstAsync(c => c.BatchId == batch.Id && c.UnitId == unitId, ct);
        var left = amount;
        foreach (var (paymentId, available, paidOn) in (await UnitPaymentsAsync(propertyId, unitId, ct)).Where(p => p.Left > 0).OrderBy(p => p.Date))
        {
            if (left <= 0) break;
            var take = Math.Min(left, available);
            await AllocateAsync(propertyId, unitId, paymentId, take, Today > paidOn ? Today : paidOn, [charge.Id], null, ct);
            left -= take;
        }
        Audit(propertyId, actor, "CreditRefunded", nameof(Unit), unitId.ToString(), new { amount, chargeId = charge.Id });
        await db.SaveChangesAsync(ct);
        return charge.Id;
    }

    /// <summary>Moves one payment to the charges the manager picked; what is left becomes the unit's credit.</summary>
    public async Task<UnitPaymentDto> ReallocatePaymentAsync(Guid propertyId, Guid entryId, ReallocatePaymentRequest req, Guid actor, CancellationToken ct)
    {
        var entry = await db.LedgerEntries.AsNoTracking().FirstOrDefaultAsync(e => e.Id == entryId && e.PropertyId == propertyId
            && e.EntryType == LedgerEntryType.PaymentCredit, ct) ?? throw new FinanceRuleException("Payment.NotFound", "Tahsilat bulunamadı.");
        if (await db.LedgerEntries.AnyAsync(e => e.ReversalOfEntryId == entryId, ct))
            throw new FinanceRuleException("Payment.Reversed", "Ters kaydedilmiş tahsilat dağıtılamaz.");
        var wanted = req.Allocations ?? [];
        if (wanted.Any(a => a.AmountMinorUnits <= 0))
            throw new FinanceRuleException("Payment.Amount", "Dağıtılan tutarlar sıfırdan büyük olmalıdır.");
        if (wanted.Select(a => a.ChargeId).Distinct().Count() != wanted.Count)
            throw new FinanceRuleException("Payment.Duplicate", "Bir borç listede bir kez yer almalıdır.");
        if (wanted.Sum(a => a.AmountMinorUnits) > entry.AmountMinorUnits)
            throw new FinanceRuleException("Payment.TooMuch", $"Dağıtılan toplam tahsilat tutarını ({entry.AmountMinorUnits / 100m:N2} ₺) aşamaz.");

        var current = await db.PaymentAllocations.Where(a => a.PaymentLedgerEntryId == entryId && !a.IsReleased).ToListAsync(ct);
        var chargeIds = wanted.Select(a => a.ChargeId).Concat(current.Select(a => a.ChargeId)).Distinct().ToList();
        var charges = await db.Charges.Where(c => chargeIds.Contains(c.Id) && c.PropertyId == propertyId).ToListAsync(ct);
        var published = await db.ChargeBatches.AsNoTracking().Where(b => charges.Select(c => c.BatchId).Contains(b.Id) && b.Status == ChargeBatchStatus.Published)
            .Select(b => b.Id).ToListAsync(ct);
        foreach (var w in wanted)
        {
            var charge = charges.FirstOrDefault(c => c.Id == w.ChargeId);
            if (charge is null || charge.UnitId != entry.UnitId || charge.Status == ChargeStatus.Cancelled || !published.Contains(charge.BatchId))
                throw new FinanceRuleException("Payment.InvalidCharge", "Seçilen borç bu daireye ait değil ya da iptal edilmiş.");
            var mine = current.Where(a => a.ChargeId == charge.Id).Sum(a => a.AmountMinorUnits);
            if (w.AmountMinorUnits > charge.AmountMinorUnits - charge.PaidMinorUnits + mine)
                throw new FinanceRuleException("Payment.ChargeOverpaid", $"\"{charge.Description}\" borcuna kalanından fazla dağıtılamaz.");
        }
        foreach (var period in charges.Where(c => current.Any(a => a.ChargeId == c.Id) || wanted.Any(w => w.ChargeId == c.Id)).Select(c => c.Period).Distinct())
            if (await db.PeriodLocks.AnyAsync(l => l.PropertyId == propertyId && l.Period == period, ct))
                throw new FinanceRuleException("Period.Locked", $"{period} dönemi kapatılmış; bu döneme ait borcun ödemesi değiştirilemez.");

        var before = current.GroupBy(a => a.ChargeId).Select(g => new { chargeId = g.Key, amount = g.Sum(a => a.AmountMinorUnits) }).ToList();
        foreach (var allocation in current)
        {
            allocation.IsReleased = true;
            var charge = charges.First(c => c.Id == allocation.ChargeId);
            if (charge.Status == ChargeStatus.Cancelled) continue;
            charge.PaidMinorUnits -= allocation.AmountMinorUnits;
            charge.Status = Status(charge);
        }
        foreach (var w in wanted)
        {
            var charge = charges.First(c => c.Id == w.ChargeId);
            charge.PaidMinorUnits += w.AmountMinorUnits;
            charge.Status = Status(charge);
            db.PaymentAllocations.Add(new PaymentAllocation
            {
                Id = Guid.NewGuid(), PropertyId = propertyId, PaymentLedgerEntryId = entryId, ChargeId = w.ChargeId,
                AmountMinorUnits = w.AmountMinorUnits, AllocatedOn = Today, CreatedAtUtc = Now
            });
        }
        Audit(propertyId, actor, "PaymentReallocated", nameof(LedgerEntry), entryId.ToString(),
            new { before, after = wanted.Select(w => new { chargeId = w.ChargeId, amount = w.AmountMinorUnits }) });
        await db.SaveChangesAsync(ct);
        return (await ToPaymentDtosAsync(propertyId, [entry], ct))[0];

        static ChargeStatus Status(Charge c) =>
            c.PaidMinorUnits <= 0 ? ChargeStatus.Open : c.PaidMinorUnits >= c.AmountMinorUnits ? ChargeStatus.Paid : ChargeStatus.PartiallyPaid;
    }
}
