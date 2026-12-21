using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SiteManagement.Application;
using SiteManagement.Application.Charges;
using SiteManagement.Domain;

namespace SiteManagement.Infrastructure.Charges;

/// <summary>Plan section 2 (finance core): charge types, debtors, bulk/recurring charges, payments, late fees, periods.</summary>
public sealed partial class ChargeOperations(SiteManagementDbContext db, TimeProvider timeProvider)
{
    public const string LateFeeCode = "GECIKME";

    private DateTimeOffset Now => timeProvider.GetUtcNow();
    private DateOnly Today => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(Now, Istanbul).DateTime);
    private static readonly TimeZoneInfo Istanbul = TimeZoneInfo.FindSystemTimeZoneById("Europe/Istanbul");

    // ---------------- Settings ----------------

    public async Task<FinanceSettingsDto?> GetSettingsAsync(Guid propertyId, CancellationToken ct)
    {
        var p = await db.Properties.AsNoTracking().FirstOrDefaultAsync(x => x.Id == propertyId, ct);
        return p is null ? null : ToSettings(p);
    }

    public async Task<FinanceSettingsDto> UpdateSettingsAsync(Guid propertyId, FinanceSettingsDto req, Guid actor, CancellationToken ct)
    {
        if (req.MonthlyLateFeePercent < 0 || req.MonthlyLateFeePercent > 10)
            throw new FinanceRuleException("Finance.LateFeeRate", "Aylık gecikme oranı %0 ile %10 arasında olmalıdır.");
        if (req.LateFeeGraceDays is < 0 or > 30)
            throw new FinanceRuleException("Finance.GraceDays", "Tolerans günü 0 ile 30 arasında olmalıdır.");
        if (req.LateFeeMinimumMinorUnits < 0)
            throw new FinanceRuleException("Finance.LateFeeMinimum", "En düşük tazminat tutarı negatif olamaz.");

        var p = await db.Properties.FirstAsync(x => x.Id == propertyId, ct);
        var before = ToSettings(p);
        p.LateFeeEnabled = req.LateFeeEnabled;
        p.MonthlyLateFeePercent = req.MonthlyLateFeePercent;
        p.LateFeeGraceDays = req.LateFeeGraceDays;
        p.LateFeeFromDueDate = req.LateFeeFromDueDate;
        p.LateFeeMinimumMinorUnits = req.LateFeeMinimumMinorUnits;
        p.AllocationOrder = req.AllocationOrder;
        p.MidMonthMoveRule = req.MidMonthMoveRule;
        p.OwnerSeesTenantBalance = req.OwnerSeesTenantBalance;
        p.StatementAutoApplyThreshold = Math.Clamp(req.StatementAutoApplyThreshold, 0, 100);
        p.UpdatedAtUtc = Now;
        Audit(propertyId, actor, "FinanceSettingsUpdated", nameof(Property), propertyId.ToString(), new { before, after = req });
        await db.SaveChangesAsync(ct);
        return ToSettings(p);
    }

    private static FinanceSettingsDto ToSettings(Property p) => new(p.LateFeeEnabled, p.MonthlyLateFeePercent, p.LateFeeGraceDays,
        p.LateFeeFromDueDate, p.LateFeeMinimumMinorUnits, p.AllocationOrder, p.MidMonthMoveRule, p.OwnerSeesTenantBalance,
        p.StatementAutoApplyThreshold);

    // ---------------- Charge types ----------------

    public async Task<IReadOnlyList<ChargeTypeDto>> GetChargeTypesAsync(Guid propertyId, CancellationToken ct)
    {
        await EnsureDefaultTypesAsync(propertyId, ct);
        return await db.ChargeTypes.AsNoTracking().Where(t => t.PropertyId == propertyId)
            .OrderBy(t => t.SortOrder).ThenBy(t => t.Name)
            .Select(t => new ChargeTypeDto(t.Id, t.Code, t.Name, t.Color, t.Assignment, t.TenantSharePercent, t.LateFeeApplies,
                t.CardPayable, t.IsSystem, t.IsActive, t.SortOrder))
            .ToListAsync(ct);
    }

    public async Task<ChargeTypeDto> UpsertChargeTypeAsync(Guid propertyId, Guid? id, UpsertChargeTypeRequest req, Guid actor, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(req.Name))
            throw new FinanceRuleException("ChargeType.Name", "Borç türü adı zorunludur.");
        if (req.Assignment == ChargeAssignment.Split && req.TenantSharePercent is <= 0 or >= 100)
            throw new FinanceRuleException("ChargeType.Split", "Kiracı payı %1 ile %99 arasında olmalıdır.");

        await EnsureDefaultTypesAsync(propertyId, ct);
        ChargeType type;
        if (id is null)
        {
            type = new ChargeType { Id = Guid.NewGuid(), PropertyId = propertyId, Code = $"T{Guid.NewGuid():N}"[..8].ToUpperInvariant(), CreatedAtUtc = Now };
            db.ChargeTypes.Add(type);
        }
        else
        {
            type = await db.ChargeTypes.FirstOrDefaultAsync(t => t.Id == id && t.PropertyId == propertyId, ct)
                ?? throw new FinanceRuleException("ChargeType.NotFound", "Borç türü bulunamadı.");
        }

        type.Name = req.Name.Trim();
        type.Color = string.IsNullOrWhiteSpace(req.Color) ? type.Color : req.Color.Trim();
        if (!type.IsSystem)
        {
            type.Assignment = req.Assignment;
            type.TenantSharePercent = req.Assignment == ChargeAssignment.Split ? req.TenantSharePercent : 0;
        }
        type.LateFeeApplies = !type.IsSystem && req.LateFeeApplies;
        type.CardPayable = req.CardPayable;
        type.IsActive = req.IsActive;
        type.SortOrder = req.SortOrder;
        Audit(propertyId, actor, id is null ? "ChargeTypeCreated" : "ChargeTypeUpdated", nameof(ChargeType), type.Id.ToString(), req);
        await db.SaveChangesAsync(ct);
        return new ChargeTypeDto(type.Id, type.Code, type.Name, type.Color, type.Assignment, type.TenantSharePercent,
            type.LateFeeApplies, type.CardPayable, type.IsSystem, type.IsActive, type.SortOrder);
    }

    /// <summary>
    /// 16.12.2026: a charge type nothing was ever charged with (no charge, batch, plan, coefficient or exemption) can be deleted;
    /// one in use is closed instead, so old charges and receipts keep their type. Aidat, Isınma and the late fee stay.
    /// </summary>
    public async Task<bool> DeleteChargeTypeAsync(Guid propertyId, Guid id, Guid actor, CancellationToken ct)
    {
        var type = await db.ChargeTypes.FirstOrDefaultAsync(t => t.Id == id && t.PropertyId == propertyId, ct);
        if (type is null) return false;
        if (type.IsSystem || type.Code is "AIDAT" or "ISINMA" or LateFeeCode)
            throw new FinanceRuleException("ChargeType.Protected", $"\"{type.Name}\" silinemez; isterseniz kapatabilirsiniz.");
        var key = id.ToString();
        var used = await db.Charges.AnyAsync(c => c.PropertyId == propertyId && c.ChargeTypeId == id, ct)
            || await db.ChargeBatches.AnyAsync(b => b.PropertyId == propertyId && b.ChargeTypeId == id, ct)
            || await db.RecurringChargePlans.AnyAsync(p => p.PropertyId == propertyId && p.ChargeTypeId == id, ct)
            || await db.UnitChargeCoefficients.AnyAsync(c => c.PropertyId == propertyId && c.ChargeTypeId == id, ct)
            || await db.UnitExemptions.AnyAsync(e => e.PropertyId == propertyId && e.ChargeTypeIdsJson.Contains(key), ct);
        if (used)
            throw new FinanceRuleException("ChargeType.InUse", $"\"{type.Name}\" ile borçlandırma ya da plan yapılmış; silinemez. Yeni borçlandırmalarda görünmemesi için kapatın.");
        db.ChargeTypes.Remove(type);
        Audit(propertyId, actor, "ChargeTypeDeleted", nameof(ChargeType), type.Id.ToString(), new { type.Name, type.Code });
        await db.SaveChangesAsync(ct);
        return true;
    }

    internal async Task EnsureDefaultTypesAsync(Guid propertyId, CancellationToken ct)
    {
        if (await db.ChargeTypes.AnyAsync(t => t.PropertyId == propertyId, ct)) return;
        var now = Now;
        ChargeType T(string code, string name, string color, ChargeAssignment a, bool lateFee, int order, bool system = false) => new()
        {
            Id = Guid.NewGuid(), PropertyId = propertyId, Code = code, Name = name, Color = color, Assignment = a,
            LateFeeApplies = lateFee, CardPayable = true, IsSystem = system, SortOrder = order, CreatedAtUtc = now
        };
        db.ChargeTypes.AddRange(
            T("AIDAT", "Aidat", "#0F766E", ChargeAssignment.TenantFirst, true, 1),
            T("ISINMA", "Isınma / Yakıt", "#D97706", ChargeAssignment.TenantFirst, true, 2),
            T("SU", "Su", "#0284C7", ChargeAssignment.TenantFirst, true, 3),
            T("DEMIRBAS", "Demirbaş", "#7C3AED", ChargeAssignment.OwnerAlways, true, 4),
            T("EKTOPLAMA", "Ek toplama", "#DB2777", ChargeAssignment.OwnerAlways, true, 5),
            T(LateFeeCode, "Gecikme tazminatı", "#DC2626", ChargeAssignment.TenantFirst, false, 99, system: true));
        await db.SaveChangesAsync(ct);
    }

    // ---------------- Coefficients ----------------

    public async Task<IReadOnlyList<UnitCoefficientDto>> GetCoefficientsAsync(Guid propertyId, CancellationToken ct) =>
        await db.UnitChargeCoefficients.AsNoTracking().Where(c => c.PropertyId == propertyId)
            .Select(c => new UnitCoefficientDto(c.UnitId, c.ChargeTypeId, c.Coefficient)).ToListAsync(ct);

    public async Task SetCoefficientsAsync(Guid propertyId, SetCoefficientsRequest req, Guid actor, CancellationToken ct)
    {
        if (req.Units.Any(u => u.Coefficient < 0 || u.Coefficient > 100))
            throw new FinanceRuleException("Coefficient.Range", "Katsayı 0 ile 100 arasında olmalıdır.");
        var unitIds = req.Units.Select(u => u.UnitId).Distinct().ToList();
        if (await db.Units.CountAsync(u => unitIds.Contains(u.Id) && u.PropertyId == propertyId, ct) != unitIds.Count)
            throw new FinanceRuleException("Coefficient.Unit", "Daire bu siteye ait değil.");
        if (req.ChargeTypeId is { } typeId && !await db.ChargeTypes.AnyAsync(t => t.Id == typeId && t.PropertyId == propertyId, ct))
            throw new FinanceRuleException("ChargeType.NotFound", "Borç türü bulunamadı.");

        var existing = await db.UnitChargeCoefficients
            .Where(c => c.PropertyId == propertyId && c.ChargeTypeId == req.ChargeTypeId && unitIds.Contains(c.UnitId)).ToListAsync(ct);
        foreach (var input in req.Units)
        {
            var row = existing.FirstOrDefault(c => c.UnitId == input.UnitId);
            if (row is null)
                db.UnitChargeCoefficients.Add(new UnitChargeCoefficient
                {
                    Id = Guid.NewGuid(), PropertyId = propertyId, UnitId = input.UnitId, ChargeTypeId = req.ChargeTypeId, Coefficient = input.Coefficient
                });
            else row.Coefficient = input.Coefficient;
        }
        Audit(propertyId, actor, "UnitCoefficientsSet", nameof(UnitChargeCoefficient), req.ChargeTypeId?.ToString(), req);
        await db.SaveChangesAsync(ct);
    }

    // ---------------- Charges (single / bulk) ----------------

    public async Task<ChargePreviewResult> PreviewAsync(Guid propertyId, ChargeRequest req, CancellationToken ct)
    {
        var (_, lines, warnings) = await BuildLinesAsync(propertyId, req.ChargeTypeId, req.Method, req.AmountMinorUnits,
            req.Period, req.Scope ?? new ChargeScopeInput(), req.CustomAmounts, ct);
        return new ChargePreviewResult(lines.Sum(l => l.AmountMinorUnits), lines, warnings);
    }

    public async Task<ChargeBatchDto> CreateAsync(Guid propertyId, ChargeRequest req, ChargeBatchKind kind, Guid actor, CancellationToken ct,
        Guid? recurringPlanId = null)
    {
        if (string.IsNullOrWhiteSpace(req.Description))
            throw new FinanceRuleException("Charge.Description", "Açıklama zorunludur.");
        if (req.CustomAmounts is not { Count: > 0 } && req.AmountMinorUnits <= 0)
            throw new FinanceRuleException("Charge.Amount", "Tutar sıfırdan büyük olmalıdır.");
        var periodStart = ParsePeriod(req.Period);
        if (req.DueDate < periodStart.AddMonths(-1))
            throw new FinanceRuleException("Charge.DueDate", "Vade tarihi dönemden çok önce olamaz.");

        var (type, lines, _) = await BuildLinesAsync(propertyId, req.ChargeTypeId, req.Method, req.AmountMinorUnits,
            req.Period, req.Scope ?? new ChargeScopeInput(), req.CustomAmounts, ct);
        if (lines.Count == 0)
            throw new FinanceRuleException("Charge.NoUnits", "Seçilen kapsamda borçlandırılacak daire yok.");

        var batch = new ChargeBatch
        {
            Id = Guid.NewGuid(), PropertyId = propertyId, Kind = kind, Status = ChargeBatchStatus.Draft, ChargeTypeId = type.Id,
            RecurringPlanId = recurringPlanId, Period = req.Period, Description = req.Description.Trim(), Method = req.Method,
            TotalMinorUnits = lines.Sum(l => l.AmountMinorUnits), LineCount = lines.Count, EntryDate = periodStart, DueDate = req.DueDate,
            CreatedByUserId = actor, CreatedAtUtc = Now
        };
        db.ChargeBatches.Add(batch);
        foreach (var line in lines)
        {
            db.Charges.Add(new Charge
            {
                Id = Guid.NewGuid(), PropertyId = propertyId, BatchId = batch.Id, UnitId = line.UnitId, UnitOccupancyId = line.OccupancyId,
                DebtorRole = line.DebtorRole, DebtorName = line.DebtorName, ChargeTypeId = type.Id, Period = req.Period,
                Description = line.Note is { Length: > 0 } note ? Trim320($"{batch.Description} · {note}") : batch.Description,
                AmountMinorUnits = line.AmountMinorUnits, EntryDate = periodStart, DueDate = req.DueDate,
                Status = ChargeStatus.Open, CreatedByUserId = actor, CreatedAtUtc = Now
            });
        }
        Audit(propertyId, actor, $"ChargeBatchCreated:{kind}", nameof(ChargeBatch), batch.Id.ToString(),
            new { batch.Period, batch.TotalMinorUnits, batch.LineCount, type = type.Code });
        await db.SaveChangesAsync(ct);

        if (req.Publish)
            return await PublishAsync(propertyId, batch.Id, actor, ct);
        return ToDto(batch);
    }

    public async Task<ChargeBatchDto> PublishAsync(Guid propertyId, Guid batchId, Guid actor, CancellationToken ct, bool applyCredit = true)
    {
        var batch = await db.ChargeBatches.FirstOrDefaultAsync(b => b.Id == batchId && b.PropertyId == propertyId, ct)
            ?? throw new FinanceRuleException("Batch.NotFound", "Borçlandırma bulunamadı.");
        if (batch.Status != ChargeBatchStatus.Draft)
            throw new FinanceRuleException("Batch.NotDraft", "Yalnız taslak borçlandırma yayınlanabilir.");
        await EnsurePeriodOpenAsync(propertyId, batch.EntryDate, ct);

        var charges = await db.Charges.Where(c => c.BatchId == batchId).ToListAsync(ct);
        foreach (var charge in charges)
        {
            var entry = new LedgerEntry
            {
                Id = Guid.NewGuid(), PropertyId = propertyId, UnitId = charge.UnitId, UnitOccupancyId = charge.UnitOccupancyId,
                EntryType = charge.IsLateFee ? LedgerEntryType.LateFeeDebit : LedgerEntryType.AssessmentDebit,
                ChargeScope = ChargeScope.Operating, AmountMinorUnits = charge.AmountMinorUnits, Currency = "TRY",
                EntryDate = charge.EntryDate, DueDate = charge.DueDate, Description = Trim320(charge.Description),
                CreatedByUserId = actor, CreatedAtUtc = Now
            };
            db.LedgerEntries.Add(entry);
            charge.LedgerEntryId = entry.Id;
        }

        batch.Status = ChargeBatchStatus.Published;
        batch.PublishedAtUtc = Now;
        Audit(propertyId, actor, "ChargeBatchPublished", nameof(ChargeBatch), batch.Id.ToString(), new { batch.TotalMinorUnits, batch.LineCount });
        await db.SaveChangesAsync(ct);

        // An advance payment (credit) of a unit closes the new charges at once (a refund charge picks its payments itself).
        foreach (var unitId in applyCredit ? charges.Select(c => c.UnitId).Distinct() : [])
            await ApplyCreditAsync(propertyId, unitId, actor, ct);

        // 21.12.2026: queued after the advance is applied, so the message can say what it covered.
        db.NotificationOutbox.Add(new NotificationOutboxItem { Id = Guid.NewGuid(), PropertyId = propertyId, Kind = NotificationEventKind.ChargesPublished, RefId = batch.Id, CreatedAtUtc = Now });
        await db.SaveChangesAsync(ct);
        var covered = await db.Charges.AsNoTracking().Where(c => c.BatchId == batchId && c.PaidMinorUnits > 0)
            .Select(c => new { c.UnitId, c.PaidMinorUnits }).ToListAsync(ct);
        return ToDto(batch) with { CreditAppliedMinorUnits = covered.Sum(c => c.PaidMinorUnits), CreditAppliedUnitCount = covered.Select(c => c.UnitId).Distinct().Count() };
    }

    public async Task<ChargeBatchDto> CancelBatchAsync(Guid propertyId, Guid batchId, string reason, Guid actor, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(reason))
            throw new FinanceRuleException("Batch.Reason", "İptal gerekçesi zorunludur.");
        var batch = await db.ChargeBatches.FirstOrDefaultAsync(b => b.Id == batchId && b.PropertyId == propertyId, ct)
            ?? throw new FinanceRuleException("Batch.NotFound", "Borçlandırma bulunamadı.");
        if (batch.Status == ChargeBatchStatus.Cancelled)
            throw new FinanceRuleException("Batch.Cancelled", "Bu borçlandırma zaten iptal edilmiş.");

        var chargeIds = await db.Charges.Where(c => c.BatchId == batchId && c.Status != ChargeStatus.Cancelled).Select(c => c.Id).ToListAsync(ct);
        foreach (var id in chargeIds)
            await CancelChargeCoreAsync(propertyId, id, reason, actor, ct);

        batch.Status = ChargeBatchStatus.Cancelled;
        batch.CancelledAtUtc = Now;
        batch.CancelReason = reason.Trim();
        Audit(propertyId, actor, "ChargeBatchCancelled", nameof(ChargeBatch), batch.Id.ToString(), new { reason });
        await db.SaveChangesAsync(ct);
        return ToDto(batch);
    }

    public async Task CancelChargeAsync(Guid propertyId, Guid chargeId, string reason, Guid actor, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(reason))
            throw new FinanceRuleException("Charge.Reason", "İptal gerekçesi zorunludur.");
        await CancelChargeCoreAsync(propertyId, chargeId, reason, actor, ct);
        await db.SaveChangesAsync(ct);
    }

    /// <summary>A cancelled charge gets a reversal in the books; what was paid on it returns to the unit's credit.</summary>
    private async Task CancelChargeCoreAsync(Guid propertyId, Guid chargeId, string reason, Guid actor, CancellationToken ct)
    {
        var charge = await db.Charges.FirstOrDefaultAsync(c => c.Id == chargeId && c.PropertyId == propertyId, ct)
            ?? throw new FinanceRuleException("Charge.NotFound", "Borç bulunamadı.");
        if (charge.Status == ChargeStatus.Cancelled) return;

        var allocations = await db.PaymentAllocations.Where(a => a.ChargeId == chargeId && !a.IsReleased).ToListAsync(ct);
        foreach (var allocation in allocations) allocation.IsReleased = true;
        charge.PaidMinorUnits = 0;

        if (charge.LedgerEntryId is { } entryId)
        {
            db.LedgerEntries.Add(new LedgerEntry
            {
                Id = Guid.NewGuid(), PropertyId = propertyId, UnitId = charge.UnitId, UnitOccupancyId = charge.UnitOccupancyId,
                EntryType = LedgerEntryType.Reversal, ChargeScope = ChargeScope.Operating, AmountMinorUnits = -charge.AmountMinorUnits,
                Currency = "TRY", EntryDate = Today, Description = Trim320($"İptal ({reason.Trim()}): {charge.Description}"),
                ReversalOfEntryId = entryId, CreatedByUserId = actor, CreatedAtUtc = Now
            });
        }

        charge.Status = ChargeStatus.Cancelled;
        charge.CancelledAtUtc = Now;
        Audit(propertyId, actor, "ChargeCancelled", nameof(Charge), charge.Id.ToString(), new { reason, charge.AmountMinorUnits });
    }

    public async Task<IReadOnlyList<ChargeBatchDto>> GetBatchesAsync(Guid propertyId, CancellationToken ct, int skip = 0, int take = 200) =>
        (await db.ChargeBatches.AsNoTracking().Where(b => b.PropertyId == propertyId)
            .OrderByDescending(b => b.CreatedAtUtc).Skip(skip).Take(take).ToListAsync(ct)).Select(ToDto).ToList();

    public async Task<IReadOnlyList<ChargeDto>> GetChargesAsync(Guid propertyId, Guid? batchId, Guid? unitId, ChargeStatus? status,
        string? period, IReadOnlyCollection<Guid>? occupancyIds, CancellationToken ct, bool openOnly = false)
    {
        var query = db.Charges.AsNoTracking().Where(c => c.PropertyId == propertyId);
        if (batchId is { } b) query = query.Where(c => c.BatchId == b);
        if (unitId is { } u) query = query.Where(c => c.UnitId == u);
        if (status is { } s) query = query.Where(c => c.Status == s);
        if (openOnly) query = query.Where(c => c.Status == ChargeStatus.Open || c.Status == ChargeStatus.PartiallyPaid);
        if (!string.IsNullOrWhiteSpace(period)) query = query.Where(c => c.Period == period);
        if (occupancyIds is not null) query = query.Where(c => c.UnitOccupancyId.HasValue && occupancyIds.Contains(c.UnitOccupancyId.Value));
        // Drafts are not debts yet: only the manager's batch view shows them.
        if (batchId is null) query = query.Where(c => db.ChargeBatches.Any(x => x.Id == c.BatchId && x.Status != ChargeBatchStatus.Draft));
        // The site-wide list shows the newest first, so the limit drops the oldest history, never this month's debts
        // (15.12.2026: an imported site with 2231 debts lost its open ones). A unit's or a batch's list stays oldest first.
        var ordered = batchId is null && unitId is null && occupancyIds is null
            ? query.OrderByDescending(c => c.DueDate).ThenBy(c => c.UnitId)
            : query.OrderBy(c => c.DueDate).ThenBy(c => c.UnitId);
        return await ProjectAsync(ordered.Take(2000), ct);
    }

    /// <summary>The debts list page by page, searched over every matching debt (18.12.2026: the list stopped at 2000 rows).</summary>
    public async Task<ChargePageDto> GetChargePageAsync(Guid propertyId, Guid? unitId, ChargeStatus? status, string? period, bool openOnly,
        string? search, int skip, int take, CancellationToken ct)
    {
        var query = db.Charges.AsNoTracking().Where(c => c.PropertyId == propertyId
            && db.ChargeBatches.Any(x => x.Id == c.BatchId && x.Status != ChargeBatchStatus.Draft));
        if (unitId is { } u) query = query.Where(c => c.UnitId == u);
        if (status is { } s) query = query.Where(c => c.Status == s);
        if (openOnly) query = query.Where(c => c.Status == ChargeStatus.Open || c.Status == ChargeStatus.PartiallyPaid);
        if (!string.IsNullOrWhiteSpace(period)) query = query.Where(c => c.Period == period);
        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = Paging.Fold(search);
            var compact = Paging.Compact(search);
            var labels = await (from unit in db.Units.AsNoTracking()
                                join block in db.Blocks on unit.BlockId equals block.Id
                                where unit.PropertyId == propertyId
                                select new { unit.Id, block.Name, unit.UnitNumber }).ToListAsync(ct);
            var unitHits = labels.Where(l => compact.Length > 0 && (Paging.Compact(l.UnitNumber) == compact || Paging.Compact($"{l.Name} {l.UnitNumber}") == compact))
                .Select(l => l.Id).ToHashSet();
            var candidates = await query.Select(c => new { c.Id, c.DebtorName, c.Description, c.UnitId }).ToListAsync(ct);
            var ids = candidates.Where(c => unitHits.Contains(c.UnitId) || Paging.Fold(c.DebtorName).Contains(term) || Paging.Fold(c.Description).Contains(term))
                .Select(c => c.Id).ToList();
            query = query.Where(c => ids.Contains(c.Id));
        }
        var count = await query.CountAsync(ct);
        var remaining = await query.Where(c => c.Status != ChargeStatus.Cancelled).SumAsync(c => (long?)(c.AmountMinorUnits - c.PaidMinorUnits), ct) ?? 0;
        var items = await ProjectAsync(query.OrderByDescending(c => c.DueDate).ThenBy(c => c.UnitId).ThenBy(c => c.Id).Skip(skip).Take(take), ct);
        return new ChargePageDto(items, count, remaining);
    }

    private async Task<IReadOnlyList<ChargeDto>> ProjectAsync(IQueryable<Charge> query, CancellationToken ct) =>
        await (from c in query
               join unit in db.Units on c.UnitId equals unit.Id
               join block in db.Blocks on unit.BlockId equals block.Id
               join type in db.ChargeTypes on c.ChargeTypeId equals type.Id
               select new ChargeDto(c.Id, c.BatchId, c.UnitId, block.Name, unit.UnitNumber, c.UnitOccupancyId, c.DebtorRole, c.DebtorName,
                   c.ChargeTypeId, type.Name, type.Color, c.Period, c.Description, c.AmountMinorUnits, c.PaidMinorUnits,
                   c.Status == ChargeStatus.Cancelled ? 0 : c.AmountMinorUnits - c.PaidMinorUnits, c.DueDate, c.Status, c.IsLateFee))
            .ToListAsync(ct);

    private async Task<(ChargeType Type, List<ChargePreviewLine> Lines, List<string> Warnings)> BuildLinesAsync(
        Guid propertyId, Guid chargeTypeId, DistributionMethod method, long amount, string period, ChargeScopeInput scope,
        IReadOnlyList<UnitAmountInput>? custom, CancellationToken ct)
    {
        await EnsureDefaultTypesAsync(propertyId, ct);
        var type = await db.ChargeTypes.AsNoTracking().FirstOrDefaultAsync(t => t.Id == chargeTypeId && t.PropertyId == propertyId, ct)
            ?? throw new FinanceRuleException("ChargeType.NotFound", "Borç türü bulunamadı.");
        if (!type.IsActive || type.Code == LateFeeCode)
            throw new FinanceRuleException("ChargeType.NotUsable", "Bu borç türüyle borçlandırma yapılamaz.");
        var property = await db.Properties.AsNoTracking().FirstAsync(p => p.Id == propertyId, ct);
        var periodStart = ParsePeriod(period);
        var periodEnd = periodStart.AddMonths(1).AddDays(-1);

        var unitsQuery = db.Units.AsNoTracking().Where(u => u.PropertyId == propertyId && u.IsActive);
        if (scope.BlockIds is { Count: > 0 } blocks) unitsQuery = unitsQuery.Where(u => blocks.Contains(u.BlockId));
        if (scope.UnitIds is { Count: > 0 } ids) unitsQuery = unitsQuery.Where(u => ids.Contains(u.Id));
        if (scope.UnitTypes is { Count: > 0 } types) unitsQuery = unitsQuery.Where(u => types.Contains(u.UnitType));
        if (custom is { Count: > 0 })
        {
            var customIds = custom.Select(c => c.UnitId).ToList();
            unitsQuery = unitsQuery.Where(u => customIds.Contains(u.Id));
        }
        if (scope.ExcludedUnitIds is { Count: > 0 } excluded) unitsQuery = unitsQuery.Where(u => !excluded.Contains(u.Id));

        var units = (await unitsQuery.Include(u => u.Block).ToListAsync(ct))
            .OrderBy(u => u.Block!.Name, NaturalComparer.Instance).ThenBy(u => u.FloorNumber).ThenBy(u => u.UnitNumber, NaturalComparer.Instance).ToList();
        var unitIds = units.Select(u => u.Id).ToList();
        var occupancies = (await db.UnitOccupancies.AsNoTracking().Where(o => unitIds.Contains(o.UnitId)).ToListAsync(ct))
            .GroupBy(o => o.UnitId).ToDictionary(g => g.Key, g => g.Select(o =>
                new ChargeEngine.OccupancyInput(o.Id, o.Role, o.FullName, o.StartDate, o.IsActive ? o.EndDate : o.EndDate ?? o.StartDate)).ToList());

        var warnings = new List<string>();
        if (!scope.IncludeVacant)
        {
            units = units.Where(u => occupancies.TryGetValue(u.Id, out var occ) && ChargeEngine.ActiveOn(occ, periodStart).Any()).ToList();
        }

        var coefficients = await db.UnitChargeCoefficients.AsNoTracking()
            .Where(c => c.PropertyId == propertyId && (c.ChargeTypeId == null || c.ChargeTypeId == type.Id)).ToListAsync(ct);
        // 14.12.2026: an exempt unit (the manager's flat, say) pays none of this type; its share goes to the others.
        var exempt = await ExemptUnitsAsync(propertyId, type.Id, periodStart, ct);
        foreach (var unit in units.Where(u => exempt.ContainsKey(u.Id)))
        {
            // 14.12.2026: with per-unit amounts (a heat cost list), the exempt flat's own amount is not charged; the site pays it.
            var own = custom?.Where(c => c.UnitId == unit.Id).Sum(c => c.AmountMinorUnits) ?? 0;
            warnings.Add(own > 0
                ? $"{unit.Block?.Name} {unit.UnitNumber}: muaf ({ExemptionLabel(exempt[unit.Id])}); {(own / 100m).ToString("N2", System.Globalization.CultureInfo.GetCultureInfo("tr-TR"))} TL borç yazılmayacak, siteden karşılanır."
                : $"{unit.Block?.Name} {unit.UnitNumber}: muaf ({ExemptionLabel(exempt[unit.Id])}); borç yazılmayacak.");
        }
        decimal Coefficient(Guid unitId) =>
            exempt.ContainsKey(unitId) ? 0m
            : coefficients.FirstOrDefault(c => c.UnitId == unitId && c.ChargeTypeId == type.Id)?.Coefficient
            ?? coefficients.FirstOrDefault(c => c.UnitId == unitId && c.ChargeTypeId == null)?.Coefficient
            ?? 1m;

        var notes = custom is { Count: > 0 }
            ? custom.Where(c => !string.IsNullOrWhiteSpace(c.Note)).GroupBy(c => c.UnitId).ToDictionary(g => g.Key, g => g.First().Note!.Trim())
            : [];
        IReadOnlyDictionary<Guid, long> amounts = custom is { Count: > 0 }
            ? custom.Where(c => c.AmountMinorUnits > 0 && !exempt.ContainsKey(c.UnitId)).GroupBy(c => c.UnitId).ToDictionary(g => g.Key, g => g.Sum(c => c.AmountMinorUnits))
            : ChargeEngine.Distribute(method, amount,
                units.Select(u => new ChargeEngine.UnitWeight(u.Id, u.LandShareRatio, u.AreaSquareMeters, Coefficient(u.Id))).ToList(),
                rotation: periodStart.Month);

        if (method == DistributionMethod.LandShare && units.Any(u => u.LandShareRatio <= 0))
            warnings.Add("Arsa payı girilmemiş daireler eşit ağırlıkla hesaplandı.");
        if (method == DistributionMethod.SquareMeters && units.Any(u => u.AreaSquareMeters <= 0))
            warnings.Add("m² girilmemiş daireler eşit ağırlıkla hesaplandı.");

        var existingSamePeriod = await db.Charges.AsNoTracking()
            .Where(c => c.PropertyId == propertyId && c.ChargeTypeId == type.Id && c.Period == period && c.Status != ChargeStatus.Cancelled
                && unitIds.Contains(c.UnitId))
            .Select(c => c.UnitId).Distinct().CountAsync(ct);
        if (existingSamePeriod > 0)
            warnings.Add($"{existingSamePeriod} dairede bu dönem için aynı türde borç zaten var (mükerrer olabilir).");

        var lines = new List<ChargePreviewLine>();
        foreach (var unit in units)
        {
            if (!amounts.TryGetValue(unit.Id, out var unitAmount) || unitAmount <= 0) continue;
            var shares = ChargeEngine.ResolveDebtors(occupancies.GetValueOrDefault(unit.Id) ?? [], type.Assignment, type.TenantSharePercent,
                periodStart, periodEnd, property.MidMonthMoveRule, unitAmount);
            foreach (var share in shares)
            {
                if (share.OccupancyId is null)
                    warnings.Add($"{unit.Block?.Name} {unit.UnitNumber}: malik tanımsız; borç daireye yazılacak.");
                lines.Add(new ChargePreviewLine(unit.Id, unit.Block?.Name ?? "", unit.UnitNumber, share.OccupancyId, share.Role, share.Name, share.AmountMinorUnits,
                    notes.GetValueOrDefault(unit.Id)));
            }
        }

        return (type, lines, warnings.Distinct().ToList());
    }

    // ---------------- Exemptions (14.12.2026) ----------------

    private static string ExemptionLabel(ExemptionReason reason) => reason switch
    {
        ExemptionReason.Manager => "Yönetici",
        ExemptionReason.Caretaker => "Kapıcı",
        _ => "Diğer"
    };

    private static List<Guid> TypesOf(UnitExemption e) => JsonSerializer.Deserialize<List<Guid>>(e.ChargeTypeIdsJson) ?? [];

    private static bool ActiveOn(UnitExemption e, DateOnly day) => e.StartDate <= day && (e.EndDate is null || e.EndDate >= day);

    /// <summary>The units exempt from <paramref name="chargeTypeId"/> on <paramref name="day"/>, with the reason.</summary>
    private async Task<Dictionary<Guid, ExemptionReason>> ExemptUnitsAsync(Guid propertyId, Guid chargeTypeId, DateOnly day, CancellationToken ct)
    {
        var rows = await db.UnitExemptions.AsNoTracking()
            .Where(e => e.PropertyId == propertyId && e.StartDate <= day && (e.EndDate == null || e.EndDate >= day)).ToListAsync(ct);
        var result = new Dictionary<Guid, ExemptionReason>();
        foreach (var row in rows.Where(r => TypesOf(r).Contains(chargeTypeId)))
            result.TryAdd(row.UnitId, row.Reason);
        return result;
    }

    public async Task<IReadOnlyList<ExemptionDto>> GetExemptionsAsync(Guid propertyId, CancellationToken ct)
    {
        var today = Today;
        var rows = await (from e in db.UnitExemptions.AsNoTracking()
                          join u in db.Units on e.UnitId equals u.Id
                          join b in db.Blocks on u.BlockId equals b.Id
                          where e.PropertyId == propertyId
                          select new { e, b.Name, u.UnitNumber }).ToListAsync(ct);
        return rows
            .Select(x => new ExemptionDto(x.e.Id, x.e.UnitId, x.Name, x.UnitNumber, x.e.Reason, x.e.Note, TypesOf(x.e), x.e.StartDate, x.e.EndDate,
                ActiveOn(x.e, today) || x.e.StartDate > today))
            .OrderByDescending(x => x.IsActive).ThenBy(x => x.Reason).ThenByDescending(x => x.StartDate).ToList();
    }

    private async Task ValidateExemptionAsync(Guid propertyId, UpsertExemptionRequest req, Guid? exemptionId, CancellationToken ct)
    {
        if (!Enum.IsDefined(req.Reason)) throw new FinanceRuleException("Exemption.Reason", "Muafiyet nedeni geçerli değil.");
        if ((req.Note?.Trim().Length ?? 0) > 200) throw new FinanceRuleException("Exemption.Note", "Not en çok 200 karakter olabilir.");
        if (!await db.Units.AnyAsync(u => u.Id == req.UnitId && u.PropertyId == propertyId, ct))
            throw new FinanceRuleException("Exemption.Unit", "Daire bu siteye ait değil.");
        var types = req.ChargeTypeIds?.Distinct().ToList() ?? [];
        if (types.Count == 0) throw new FinanceRuleException("Exemption.Types", "En az bir borç türü seçin.");
        var valid = await db.ChargeTypes.CountAsync(t => t.PropertyId == propertyId && types.Contains(t.Id) && t.Code != LateFeeCode, ct);
        if (valid != types.Count) throw new FinanceRuleException("Exemption.Types", "Seçilen borç türlerinden biri bu sitede yok.");

        var others = await db.UnitExemptions.AsNoTracking()
            .Where(e => e.PropertyId == propertyId && e.Id != exemptionId && (e.EndDate == null || e.EndDate >= req.StartDate)).ToListAsync(ct);
        if (others.Any(e => e.UnitId == req.UnitId))
            throw new FinanceRuleException("Exemption.Overlap", "Bu dairenin bu tarihte geçerli bir muafiyeti zaten var; onu düzenleyin.");
        if (req.Reason == ExemptionReason.Manager && others.Any(e => e.Reason == ExemptionReason.Manager))
            throw new FinanceRuleException("Exemption.ManagerExists", "Yönetici dairesi zaten tanımlı. Yönetici değiştiyse \"Başka daireye taşı\"yı kullanın.");
    }

    public async Task<ExemptionDto> CreateExemptionAsync(Guid propertyId, UpsertExemptionRequest req, Guid actor, CancellationToken ct)
    {
        await ValidateExemptionAsync(propertyId, req, null, ct);
        var row = new UnitExemption
        {
            Id = Guid.NewGuid(), PropertyId = propertyId, UnitId = req.UnitId, Reason = req.Reason, Note = Clean(req.Note),
            ChargeTypeIdsJson = JsonSerializer.Serialize(req.ChargeTypeIds.Distinct().ToList()), StartDate = req.StartDate,
            CreatedByUserId = actor, CreatedAtUtc = Now, UpdatedAtUtc = Now
        };
        db.UnitExemptions.Add(row);
        Audit(propertyId, actor, "ExemptionCreated", nameof(UnitExemption), row.Id.ToString(), req);
        await db.SaveChangesAsync(ct);
        return (await GetExemptionsAsync(propertyId, ct)).First(x => x.Id == row.Id);
    }

    public async Task<ExemptionDto?> UpdateExemptionAsync(Guid propertyId, Guid id, UpsertExemptionRequest req, Guid actor, CancellationToken ct)
    {
        var row = await db.UnitExemptions.FirstOrDefaultAsync(e => e.Id == id && e.PropertyId == propertyId, ct);
        if (row is null) return null;
        if (row.UnitId != req.UnitId)
            throw new FinanceRuleException("Exemption.UnitChange", "Daireyi değiştirmek için \"Başka daireye taşı\"yı kullanın.");
        if (row.EndDate is { } end && end < req.StartDate)
            throw new FinanceRuleException("Exemption.Dates", "Başlangıç bitişten sonra olamaz.");
        await ValidateExemptionAsync(propertyId, req, id, ct);
        row.Reason = req.Reason;
        row.Note = Clean(req.Note);
        row.ChargeTypeIdsJson = JsonSerializer.Serialize(req.ChargeTypeIds.Distinct().ToList());
        row.StartDate = req.StartDate;
        row.UpdatedAtUtc = Now;
        Audit(propertyId, actor, "ExemptionUpdated", nameof(UnitExemption), id.ToString(), req);
        await db.SaveChangesAsync(ct);
        return (await GetExemptionsAsync(propertyId, ct)).First(x => x.Id == id);
    }

    public async Task<ExemptionDto?> EndExemptionAsync(Guid propertyId, Guid id, DateOnly endDate, Guid actor, CancellationToken ct)
    {
        var row = await db.UnitExemptions.FirstOrDefaultAsync(e => e.Id == id && e.PropertyId == propertyId, ct);
        if (row is null) return null;
        if (endDate < row.StartDate.AddDays(-1))
            throw new FinanceRuleException("Exemption.Dates", "Bitiş başlangıçtan önce olamaz.");
        row.EndDate = endDate;
        row.UpdatedAtUtc = Now;
        Audit(propertyId, actor, "ExemptionEnded", nameof(UnitExemption), id.ToString(), new { EndDate = endDate });
        await db.SaveChangesAsync(ct);
        return (await GetExemptionsAsync(propertyId, ct)).First(x => x.Id == id);
    }

    /// <summary>The manager changed, say: the exemption ends the day before <see cref="MoveExemptionRequest.Date"/> and starts on the new unit.</summary>
    public async Task<ExemptionDto?> MoveExemptionAsync(Guid propertyId, Guid id, MoveExemptionRequest req, Guid actor, CancellationToken ct)
    {
        var row = await db.UnitExemptions.FirstOrDefaultAsync(e => e.Id == id && e.PropertyId == propertyId, ct);
        if (row is null) return null;
        if (row.UnitId == req.UnitId) throw new FinanceRuleException("Exemption.SameUnit", "Muafiyet zaten bu dairede.");
        if (req.Date <= row.StartDate) throw new FinanceRuleException("Exemption.Dates", "Taşıma tarihi muafiyetin başlangıcından sonra olmalıdır.");
        if (row.EndDate is { } end && end < req.Date) throw new FinanceRuleException("Exemption.Ended", "Bu muafiyet o tarihten önce bitmiş.");

        // The old row ends the day before, so it is left out of the overlap check of the new one.
        await ValidateExemptionAsync(propertyId, new UpsertExemptionRequest(req.UnitId, row.Reason, row.Note, TypesOf(row), req.Date), row.Id, ct);
        row.EndDate = req.Date.AddDays(-1);
        row.UpdatedAtUtc = Now;
        var moved = new UnitExemption
        {
            Id = Guid.NewGuid(), PropertyId = propertyId, UnitId = req.UnitId, Reason = row.Reason, Note = row.Note,
            ChargeTypeIdsJson = row.ChargeTypeIdsJson, StartDate = req.Date, CreatedByUserId = actor, CreatedAtUtc = Now, UpdatedAtUtc = Now
        };
        db.UnitExemptions.Add(moved);
        Audit(propertyId, actor, "ExemptionMoved", nameof(UnitExemption), row.Id.ToString(), new { From = row.UnitId, To = req.UnitId, req.Date, NewId = moved.Id });
        await db.SaveChangesAsync(ct);
        return (await GetExemptionsAsync(propertyId, ct)).First(x => x.Id == moved.Id);
    }

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    // ---------------- Recurring plans ----------------

    public async Task<IReadOnlyList<RecurringPlanDto>> GetPlansAsync(Guid propertyId, CancellationToken ct) =>
        (await db.RecurringChargePlans.AsNoTracking().Where(p => p.PropertyId == propertyId).OrderBy(p => p.Name).ToListAsync(ct))
        .Select(p => ToDto(p)).ToList();

    public async Task<RecurringPlanDto> UpsertPlanAsync(Guid propertyId, Guid? id, UpsertRecurringPlanRequest req, Guid actor, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(req.Name)) throw new FinanceRuleException("Plan.Name", "Plan adı zorunludur.");
        if (req.AmountMinorUnits <= 0) throw new FinanceRuleException("Plan.Amount", "Tutar sıfırdan büyük olmalıdır.");
        if (req.FrequencyMonths is not (1 or 3 or 6 or 12)) throw new FinanceRuleException("Plan.Frequency", "Sıklık 1, 3, 6 ya da 12 ay olmalıdır.");
        if (req.CreateDayOfMonth is < 1 or > 28 || req.DueDayOfMonth is < 1 or > 31)
            throw new FinanceRuleException("Plan.Days", "Oluşturma günü 1–28, vade günü 1–31 olmalıdır.");
        var start = ParsePeriod(req.StartPeriod);
        DateOnly? end = string.IsNullOrWhiteSpace(req.EndPeriod) ? null : ParsePeriod(req.EndPeriod);
        if (end is { } e && e < start) throw new FinanceRuleException("Plan.End", "Bitiş dönemi başlangıçtan önce olamaz.");
        await EnsureDefaultTypesAsync(propertyId, ct);
        if (!await db.ChargeTypes.AnyAsync(t => t.Id == req.ChargeTypeId && t.PropertyId == propertyId && t.Code != LateFeeCode, ct))
            throw new FinanceRuleException("ChargeType.NotFound", "Borç türü bulunamadı.");

        RecurringChargePlan plan;
        if (id is null)
        {
            plan = new RecurringChargePlan { Id = Guid.NewGuid(), PropertyId = propertyId, CreatedByUserId = actor, CreatedAtUtc = Now };
            db.RecurringChargePlans.Add(plan);
        }
        else
        {
            plan = await db.RecurringChargePlans.FirstOrDefaultAsync(p => p.Id == id && p.PropertyId == propertyId, ct)
                ?? throw new FinanceRuleException("Plan.NotFound", "Plan bulunamadı.");
        }

        plan.ChargeTypeId = req.ChargeTypeId;
        plan.Name = req.Name.Trim();
        plan.Method = req.Method;
        plan.AmountMinorUnits = req.AmountMinorUnits;
        plan.FrequencyMonths = req.FrequencyMonths;
        plan.CreateDayOfMonth = req.CreateDayOfMonth;
        plan.DueDayOfMonth = req.DueDayOfMonth;
        plan.StartPeriod = start;
        plan.EndPeriod = end;
        plan.IncludeVacantUnits = req.IncludeVacantUnits;
        plan.ExcludedUnitIdsJson = JsonSerializer.Serialize(req.ExcludedUnitIds ?? []);
        plan.AutoPublish = req.AutoPublish;
        plan.IsActive = req.IsActive;
        plan.UpdatedAtUtc = Now;
        Audit(propertyId, actor, id is null ? "RecurringPlanCreated" : "RecurringPlanUpdated", nameof(RecurringChargePlan), plan.Id.ToString(), req);
        await db.SaveChangesAsync(ct);
        return ToDto(plan);
    }

    /// <summary>
    /// Plan 2.3c: creates every due period of every active plan up to <paramref name="asOf"/>. Idempotent — a plan
    /// has at most one batch per period (unique index), so a second run or a second server creates nothing.
    /// </summary>
    public async Task<RecurringRunResult> RunRecurringAsync(Guid? propertyId, DateOnly asOf, CancellationToken ct)
    {
        var plans = await db.RecurringChargePlans.Where(p => p.IsActive && (propertyId == null || p.PropertyId == propertyId))
            .Where(p => db.Properties.Any(x => x.Id == p.PropertyId && x.Status == PropertyStatus.Active)).ToListAsync(ct);
        int batches = 0, charges = 0;
        foreach (var plan in plans)
        {
            foreach (var period in DuePeriods(plan, asOf))
            {
                var key = ChargeEngine.PeriodOf(period);
                if (await db.ChargeBatches.AnyAsync(b => b.RecurringPlanId == plan.Id && b.Period == key, ct)) continue;
                try
                {
                    var request = new ChargeRequest(plan.ChargeTypeId, plan.Method, plan.AmountMinorUnits, key,
                        ChargeEngine.DayInMonth(key, plan.DueDayOfMonth), $"{plan.Name} — {MonthName(period)}",
                        new ChargeScopeInput(IncludeVacant: plan.IncludeVacantUnits,
                            ExcludedUnitIds: JsonSerializer.Deserialize<List<Guid>>(plan.ExcludedUnitIdsJson) ?? []),
                        null, plan.AutoPublish);
                    var batch = await CreateAsync(plan.PropertyId, request, ChargeBatchKind.Recurring, plan.CreatedByUserId, ct, plan.Id);
                    batches++;
                    charges += batch.LineCount;
                    plan.LastGeneratedPeriod = key;
                    await db.SaveChangesAsync(ct);
                }
                catch (DbUpdateException)
                {
                    db.ChangeTracker.Clear(); // another server created the same period
                }
                catch (FinanceRuleException)
                {
                    // e.g. no units yet or a closed period: retried on the next run
                }
            }
        }

        return new RecurringRunResult(plans.Count, batches, charges);
    }

    private static IEnumerable<DateOnly> DuePeriods(RecurringChargePlan plan, DateOnly asOf)
    {
        for (var period = plan.StartPeriod; period <= asOf; period = period.AddMonths(plan.FrequencyMonths))
        {
            if (plan.EndPeriod is { } end && period > end) yield break;
            if (ChargeEngine.DayInMonth(ChargeEngine.PeriodOf(period), plan.CreateDayOfMonth) <= asOf) yield return period;
        }
    }

    private static readonly string[] Months =
        ["Ocak", "Şubat", "Mart", "Nisan", "Mayıs", "Haziran", "Temmuz", "Ağustos", "Eylül", "Ekim", "Kasım", "Aralık"];

    private static string MonthName(DateOnly period) => $"{Months[period.Month - 1]} {period.Year}";

    // ---------------- Payments and allocation ----------------

    public async Task<PaymentResultDto> RecordPaymentAsync(Guid propertyId, RecordPaymentRequest req, Guid actor, CancellationToken ct,
        IReadOnlyCollection<Guid>? onlyOccupancies = null)
    {
        if (req.AmountMinorUnits <= 0) throw new FinanceRuleException("Payment.Amount", "Tahsilat tutarı sıfırdan büyük olmalıdır.");
        await EnsurePeriodOpenAsync(propertyId, req.PaymentDate, ct);

        // Fees up to the payment day are charged first, so the allocation order (TBK m.100) can apply to them.
        await RunLateFeesAsync(propertyId, req.PaymentDate, actor, ct, req.UnitId);

        var receipt = await NextReceiptNumberAsync(propertyId, req.PaymentDate, ct);
        var debtor = await db.UnitOccupancies.AsNoTracking()
            .Where(o => o.PropertyId == propertyId && o.UnitId == req.UnitId && o.IsActive)
            .OrderByDescending(o => o.Role == OccupancyRole.Tenant).Select(o => (Guid?)o.Id).FirstOrDefaultAsync(ct);
        var entry = new LedgerEntry
        {
            Id = Guid.NewGuid(), PropertyId = propertyId, UnitId = req.UnitId, UnitOccupancyId = debtor, FinancialAccountId = req.FinancialAccountId,
            EntryType = LedgerEntryType.PaymentCredit, PaymentMethod = req.PaymentMethod, AmountMinorUnits = req.AmountMinorUnits, Currency = "TRY",
            EntryDate = req.PaymentDate, Description = Trim320(string.IsNullOrWhiteSpace(req.Description) ? "Tahsilat" : req.Description.Trim()),
            ReceiptNumber = receipt, CreatedByUserId = actor, CreatedAtUtc = Now
        };
        db.LedgerEntries.Add(entry);
        db.NotificationOutbox.Add(new NotificationOutboxItem { Id = Guid.NewGuid(), PropertyId = propertyId, Kind = NotificationEventKind.PaymentRecorded, RefId = entry.Id, CreatedAtUtc = Now });
        Audit(propertyId, actor, "PaymentRecorded", nameof(LedgerEntry), entry.Id.ToString(), new { req.AmountMinorUnits, receipt, req.PaymentMethod });
        await db.SaveChangesAsync(ct);

        var allocations = await AllocateAsync(propertyId, req.UnitId, entry.Id, req.AmountMinorUnits, req.PaymentDate, req.ChargeIds, onlyOccupancies, ct);
        await db.SaveChangesAsync(ct);
        return new PaymentResultDto(entry.Id, receipt, allocations, await CreditOfUnitAsync(propertyId, req.UnitId, ct));
    }

    /// <summary>Allocates the unallocated part of every payment of the unit (credit) to its open charges.</summary>
    public async Task ApplyCreditAsync(Guid propertyId, Guid unitId, Guid actor, CancellationToken ct)
    {
        var payments = await UnitPaymentsAsync(propertyId, unitId, ct);
        foreach (var (paymentId, left, date) in payments.Where(p => p.Left > 0).OrderBy(p => p.Date))
            await AllocateAsync(propertyId, unitId, paymentId, left, Today > date ? Today : date, null, null, ct);
        await db.SaveChangesAsync(ct);
    }

    private async Task<IReadOnlyList<AllocationDto>> AllocateAsync(Guid propertyId, Guid unitId, Guid paymentId, long amount, DateOnly on,
        IReadOnlyList<Guid>? preferred, IReadOnlyCollection<Guid>? onlyOccupancies, CancellationToken ct)
    {
        var property = await db.Properties.AsNoTracking().FirstAsync(p => p.Id == propertyId, ct);
        var open = await db.Charges
            .Where(c => c.PropertyId == propertyId && c.UnitId == unitId && (c.Status == ChargeStatus.Open || c.Status == ChargeStatus.PartiallyPaid))
            .Where(c => db.ChargeBatches.Any(b => b.Id == c.BatchId && b.Status == ChargeBatchStatus.Published))
            .ToListAsync(ct);
        if (onlyOccupancies is not null)
            open = open.Where(c => c.UnitOccupancyId.HasValue && onlyOccupancies.Contains(c.UnitOccupancyId.Value)).ToList();

        var result = new List<AllocationDto>();
        var left = amount;
        void Take(IEnumerable<Charge> charges)
        {
            var items = charges.Select(c => new ChargeEngine.OpenItem(c.Id, c.IsLateFee, c.DueDate, c.EntryDate, c.AmountMinorUnits - c.PaidMinorUnits)).ToList();
            var (allocations, rest) = ChargeEngine.Allocate(items, left, property.AllocationOrder);
            foreach (var (chargeId, value) in allocations)
            {
                var charge = open.First(c => c.Id == chargeId);
                charge.PaidMinorUnits += value;
                charge.Status = charge.PaidMinorUnits >= charge.AmountMinorUnits ? ChargeStatus.Paid : ChargeStatus.PartiallyPaid;
                db.PaymentAllocations.Add(new PaymentAllocation
                {
                    Id = Guid.NewGuid(), PropertyId = propertyId, PaymentLedgerEntryId = paymentId, ChargeId = chargeId,
                    AmountMinorUnits = value, AllocatedOn = on, CreatedAtUtc = Now
                });
                result.Add(new AllocationDto(chargeId, value));
            }
            left = rest;
        }

        if (preferred is { Count: > 0 }) Take(open.Where(c => preferred.Contains(c.Id)));
        if (left > 0) Take(open.Where(c => c.AmountMinorUnits > c.PaidMinorUnits));
        return result;
    }

    public async Task ReversePaymentAsync(Guid propertyId, Guid paymentEntryId, string reason, Guid actor, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(reason)) throw new FinanceRuleException("Payment.Reason", "Ters kayıt gerekçesi zorunludur.");
        var entry = await db.LedgerEntries.FirstOrDefaultAsync(e => e.Id == paymentEntryId && e.PropertyId == propertyId
            && e.EntryType == LedgerEntryType.PaymentCredit, ct) ?? throw new FinanceRuleException("Payment.NotFound", "Tahsilat bulunamadı.");
        if (await db.LedgerEntries.AnyAsync(e => e.ReversalOfEntryId == paymentEntryId, ct))
            throw new FinanceRuleException("Payment.Reversed", "Bu tahsilat zaten ters kaydedilmiş.");

        var allocations = await db.PaymentAllocations.Where(a => a.PaymentLedgerEntryId == paymentEntryId && !a.IsReleased).ToListAsync(ct);
        var chargeIds = allocations.Select(a => a.ChargeId).ToList();
        var charges = await db.Charges.Where(c => chargeIds.Contains(c.Id)).ToListAsync(ct);
        foreach (var allocation in allocations)
        {
            allocation.IsReleased = true;
            var charge = charges.First(c => c.Id == allocation.ChargeId);
            if (charge.Status == ChargeStatus.Cancelled) continue;
            charge.PaidMinorUnits -= allocation.AmountMinorUnits;
            charge.Status = charge.PaidMinorUnits <= 0 ? ChargeStatus.Open : ChargeStatus.PartiallyPaid;
        }

        db.LedgerEntries.Add(new LedgerEntry
        {
            Id = Guid.NewGuid(), PropertyId = propertyId, UnitId = entry.UnitId, UnitOccupancyId = entry.UnitOccupancyId,
            FinancialAccountId = entry.FinancialAccountId, EntryType = LedgerEntryType.Reversal, PaymentMethod = entry.PaymentMethod,
            AmountMinorUnits = -entry.AmountMinorUnits, Currency = entry.Currency, EntryDate = Today,
            Description = Trim320($"Tahsilat iptali ({reason.Trim()}): {entry.Description}"), ReversalOfEntryId = entry.Id,
            CreatedByUserId = actor, CreatedAtUtc = Now
        });
        Audit(propertyId, actor, "PaymentReversed", nameof(LedgerEntry), entry.Id.ToString(), new { reason, entry.AmountMinorUnits, entry.ReceiptNumber });
        await db.SaveChangesAsync(ct);
    }

    private async Task<List<(Guid PaymentId, long Left, DateOnly Date)>> UnitPaymentsAsync(Guid propertyId, Guid unitId, CancellationToken ct)
    {
        var payments = await db.LedgerEntries.AsNoTracking()
            .Where(e => e.PropertyId == propertyId && e.UnitId == unitId && e.EntryType == LedgerEntryType.PaymentCredit
                && !db.LedgerEntries.Any(r => r.ReversalOfEntryId == e.Id))
            .Select(e => new { e.Id, e.AmountMinorUnits, e.EntryDate }).ToListAsync(ct);
        var ids = payments.Select(p => p.Id).ToList();
        var used = await db.PaymentAllocations.AsNoTracking().Where(a => ids.Contains(a.PaymentLedgerEntryId) && !a.IsReleased)
            .GroupBy(a => a.PaymentLedgerEntryId).Select(g => new { g.Key, Sum = g.Sum(a => a.AmountMinorUnits) }).ToListAsync(ct);
        // Allocations added in this unit of work are not in the database yet.
        var pending = db.ChangeTracker.Entries<PaymentAllocation>().Where(e => e.State == EntityState.Added && ids.Contains(e.Entity.PaymentLedgerEntryId))
            .GroupBy(e => e.Entity.PaymentLedgerEntryId).ToDictionary(g => g.Key, g => g.Sum(e => e.Entity.AmountMinorUnits));
        return payments.Select(p => (p.Id,
                p.AmountMinorUnits - (used.FirstOrDefault(u => u.Key == p.Id)?.Sum ?? 0) - pending.GetValueOrDefault(p.Id), p.EntryDate))
            .ToList();
    }

    public async Task<long> CreditOfUnitAsync(Guid propertyId, Guid unitId, CancellationToken ct) =>
        (await UnitPaymentsAsync(propertyId, unitId, ct)).Sum(p => Math.Max(0, p.Left));

    private async Task<string> NextReceiptNumberAsync(Guid propertyId, DateOnly date, CancellationToken ct)
    {
        int number;
        if (db.Database.IsRelational())
        {
            // An atomic increment: two cashiers never get the same receipt number.
            number = (await db.Database.SqlQuery<int>(
                    $"UPDATE \"Properties\" SET \"LastReceiptNumber\" = \"LastReceiptNumber\" + 1 WHERE \"Id\" = {propertyId} RETURNING \"LastReceiptNumber\" AS \"Value\"")
                .ToListAsync(ct)).First();
        }
        else
        {
            var p = await db.Properties.FirstAsync(x => x.Id == propertyId, ct);
            number = ++p.LastReceiptNumber;
        }

        return $"{date.Year}-{number:D6}";
    }

    // ---------------- Late fees ----------------

    /// <summary>
    /// Plan 2.5: writes the late fee accrued up to <paramref name="asOf"/> minus the fee already written, per overdue
    /// charge. Idempotent for a day; does nothing when the manager turned late fees off.
    /// </summary>
    public async Task<LateFeeRunResult> RunLateFeesAsync(Guid propertyId, DateOnly asOf, Guid actor, CancellationToken ct, Guid? unitId = null)
    {
        var property = await db.Properties.AsNoTracking().FirstAsync(p => p.Id == propertyId, ct);
        if (!property.LateFeeEnabled || property.MonthlyLateFeePercent <= 0) return new LateFeeRunResult(0, 0);
        await EnsureDefaultTypesAsync(propertyId, ct);
        var feeType = await db.ChargeTypes.AsNoTracking().FirstAsync(t => t.PropertyId == propertyId && t.Code == LateFeeCode, ct);
        var policy = new ChargeEngine.LateFeePolicy(true, property.MonthlyLateFeePercent, property.LateFeeGraceDays, property.LateFeeFromDueDate);

        var sources = await db.Charges.AsNoTracking()
            .Where(c => c.PropertyId == propertyId && !c.IsLateFee && c.Status != ChargeStatus.Cancelled && c.DueDate < asOf
                && (unitId == null || c.UnitId == unitId))
            .Where(c => db.ChargeTypes.Any(t => t.Id == c.ChargeTypeId && t.LateFeeApplies))
            .Where(c => db.ChargeBatches.Any(b => b.Id == c.BatchId && b.Status == ChargeBatchStatus.Published))
            .ToListAsync(ct);
        if (sources.Count == 0) return new LateFeeRunResult(0, 0);
        var sourceIds = sources.Select(s => s.Id).ToList();
        var payments = (await db.PaymentAllocations.AsNoTracking().Where(a => sourceIds.Contains(a.ChargeId) && !a.IsReleased).ToListAsync(ct))
            .GroupBy(a => a.ChargeId).ToDictionary(g => g.Key, g => g.Select(a => (a.AllocatedOn, a.AmountMinorUnits)).ToList());
        var charged = (await db.Charges.AsNoTracking().Where(c => c.LateFeeSourceChargeId != null && sourceIds.Contains(c.LateFeeSourceChargeId.Value)
                && c.Status != ChargeStatus.Cancelled).ToListAsync(ct))
            .GroupBy(c => c.LateFeeSourceChargeId!.Value).ToDictionary(g => g.Key, g => g.Sum(c => c.AmountMinorUnits));

        var fees = new List<Charge>();
        foreach (var source in sources)
        {
            var accrued = ChargeEngine.AccruedLateFee(source.AmountMinorUnits, source.DueDate, payments.GetValueOrDefault(source.Id) ?? [], asOf, policy);
            var delta = accrued - charged.GetValueOrDefault(source.Id);
            if (delta <= 0 || delta < property.LateFeeMinimumMinorUnits) continue;
            fees.Add(new Charge
            {
                Id = Guid.NewGuid(), PropertyId = propertyId, UnitId = source.UnitId, UnitOccupancyId = source.UnitOccupancyId,
                DebtorRole = source.DebtorRole, DebtorName = source.DebtorName, ChargeTypeId = feeType.Id, Period = ChargeEngine.PeriodOf(asOf),
                Description = Trim320($"Gecikme tazminatı ({asOf:dd.MM.yyyy}): {source.Description}"), AmountMinorUnits = delta,
                EntryDate = asOf, DueDate = asOf, IsLateFee = true, LateFeeSourceChargeId = source.Id, CreatedByUserId = actor, CreatedAtUtc = Now
            });
        }
        if (fees.Count == 0) return new LateFeeRunResult(0, 0);

        await EnsurePeriodOpenAsync(propertyId, asOf, ct);
        var batch = new ChargeBatch
        {
            Id = Guid.NewGuid(), PropertyId = propertyId, Kind = ChargeBatchKind.LateFee, Status = ChargeBatchStatus.Draft, ChargeTypeId = feeType.Id,
            Period = ChargeEngine.PeriodOf(asOf), Description = $"Gecikme tazminatı {asOf:dd.MM.yyyy}", Method = DistributionMethod.FixedPerUnit,
            TotalMinorUnits = fees.Sum(f => f.AmountMinorUnits), LineCount = fees.Count, EntryDate = asOf, DueDate = asOf,
            CreatedByUserId = actor, CreatedAtUtc = Now
        };
        db.ChargeBatches.Add(batch);
        foreach (var fee in fees) { fee.BatchId = batch.Id; db.Charges.Add(fee); }
        await db.SaveChangesAsync(ct);
        await PublishAsync(propertyId, batch.Id, actor, ct);
        return new LateFeeRunResult(fees.Count, batch.TotalMinorUnits);
    }

    // ---------------- Accounts ----------------

    public async Task<UnitAccountDto> GetUnitAccountAsync(Guid propertyId, Guid unitId, IReadOnlyCollection<Guid>? onlyOccupancies, CancellationToken ct)
    {
        var charges = await GetChargesAsync(propertyId, null, unitId, null, null, onlyOccupancies, ct);
        var live = charges.Where(c => c.Status != ChargeStatus.Cancelled).ToList();
        return new UnitAccountDto(unitId, charges,
            live.Sum(c => c.RemainingMinorUnits),
            live.Where(c => c.DueDate < Today).Sum(c => c.RemainingMinorUnits),
            await CreditOfUnitAsync(propertyId, unitId, ct));
    }

    /// <summary>14.12.2026: the unit's residents, current ones first, each with their own charges; null when the unit is not here.</summary>
    public async Task<IReadOnlyList<ResidentDto>?> GetResidentsAsync(Guid propertyId, Guid unitId, CancellationToken ct)
    {
        if (!await db.Units.AnyAsync(u => u.Id == unitId && u.PropertyId == propertyId, ct)) return null;
        var people = await db.UnitOccupancies.AsNoTracking().Where(o => o.PropertyId == propertyId && o.UnitId == unitId).ToListAsync(ct);
        var charges = await db.Charges.AsNoTracking()
            .Where(c => c.PropertyId == propertyId && c.UnitId == unitId && c.Status != ChargeStatus.Cancelled && c.UnitOccupancyId != null)
            .Select(c => new { c.UnitOccupancyId, c.AmountMinorUnits, c.PaidMinorUnits, c.DueDate }).ToListAsync(ct);
        var today = Today;
        return people
            .OrderByDescending(o => o.IsActive).ThenByDescending(o => o.EndDate ?? DateOnly.MaxValue).ThenByDescending(o => o.StartDate)
            .Select(o =>
            {
                var mine = charges.Where(c => c.UnitOccupancyId == o.Id).ToList();
                return new ResidentDto(o.Id, o.Role, o.FullName, o.PhoneNumber, o.Email, o.StartDate, o.EndDate, o.IsActive, o.IdentityUserId != null,
                    mine.Sum(c => c.AmountMinorUnits), mine.Sum(c => c.PaidMinorUnits), mine.Sum(c => c.AmountMinorUnits - c.PaidMinorUnits),
                    mine.Where(c => c.DueDate < today).Sum(c => c.AmountMinorUnits - c.PaidMinorUnits), o.NoContact);
            }).ToList();
    }

    /// <summary>14.12.2026: the last messages sent to the unit's present and past residents (newest first).</summary>
    public async Task<IReadOnlyList<UnitMessageDto>?> GetUnitMessagesAsync(Guid propertyId, Guid unitId, CancellationToken ct, int skip = 0, int take = 100)
    {
        if (!await db.Units.AnyAsync(u => u.Id == unitId && u.PropertyId == propertyId, ct)) return null;
        var people = await db.UnitOccupancies.AsNoTracking().Where(o => o.PropertyId == propertyId && o.UnitId == unitId)
            .Select(o => new { o.Id, o.IdentityUserId, o.FullName }).ToListAsync(ct);
        var occIds = people.Select(p => p.Id).ToList();
        var userIds = people.Where(p => p.IdentityUserId != null).Select(p => p.IdentityUserId!.Value).ToList();
        var rows = await db.MessageLogs.AsNoTracking()
            .Where(m => m.PropertyId == propertyId && (m.UnitId == unitId || (m.OccupancyId != null && occIds.Contains(m.OccupancyId.Value))
                || (m.UnitId == null && m.UserId != null && userIds.Contains(m.UserId.Value))))
            .OrderByDescending(m => m.CreatedAtUtc).Skip(skip).Take(take).ToListAsync(ct);
        string? Who(MessageLog m) =>
            people.FirstOrDefault(p => (m.OccupancyId != null && p.Id == m.OccupancyId) || (m.UserId != null && p.IdentityUserId == m.UserId))?.FullName;
        return rows.Select(m => new UnitMessageDto(m.CreatedAtUtc, m.Channel, m.Recipient, m.Category, m.Title, Who(m))).ToList();
    }

    // ---------------- Periods ----------------

    public async Task<IReadOnlyList<PeriodLockDto>> GetLocksAsync(Guid propertyId, CancellationToken ct) =>
        await db.PeriodLocks.AsNoTracking().Where(l => l.PropertyId == propertyId).OrderByDescending(l => l.Period)
            .Select(l => new PeriodLockDto(l.Period, l.LockedAtUtc)).ToListAsync(ct);

    public async Task LockAsync(Guid propertyId, string period, Guid actor, CancellationToken ct)
    {
        var start = ParsePeriod(period);
        if (start > Today) throw new FinanceRuleException("Period.Future", "Gelecek bir dönem kapatılamaz.");
        if (await db.PeriodLocks.AnyAsync(l => l.PropertyId == propertyId && l.Period == period, ct)) return;
        db.PeriodLocks.Add(new PeriodLock { Id = Guid.NewGuid(), PropertyId = propertyId, Period = period, LockedByUserId = actor, LockedAtUtc = Now });
        Audit(propertyId, actor, "PeriodLocked", nameof(PeriodLock), period, null);
        await db.SaveChangesAsync(ct);
    }

    public async Task UnlockAsync(Guid propertyId, string period, string reason, Guid actor, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(reason)) throw new FinanceRuleException("Period.Reason", "Kilit açma gerekçesi zorunludur.");
        var row = await db.PeriodLocks.FirstOrDefaultAsync(l => l.PropertyId == propertyId && l.Period == period, ct);
        if (row is null) return;
        db.PeriodLocks.Remove(row);
        Audit(propertyId, actor, "PeriodUnlocked", nameof(PeriodLock), period, new { reason });
        await db.SaveChangesAsync(ct);
    }

    /// <summary>Plan 2.1: nothing is written into a closed month.</summary>
    public async Task EnsurePeriodOpenAsync(Guid propertyId, DateOnly date, CancellationToken ct)
    {
        var period = ChargeEngine.PeriodOf(date);
        if (await db.PeriodLocks.AnyAsync(l => l.PropertyId == propertyId && l.Period == period, ct))
            throw new FinanceRuleException("Period.Locked", $"{period} dönemi kapatılmış; bu tarihe kayıt yazılamaz.");
    }

    // ---------------- Helpers ----------------

    private static DateOnly ParsePeriod(string? period)
    {
        if (string.IsNullOrWhiteSpace(period) || !DateOnly.TryParseExact(period.Trim() + "-01", "yyyy-MM-dd",
                System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var start))
            throw new FinanceRuleException("Period.Invalid", "Dönem YYYY-AA biçiminde olmalıdır.");
        return start;
    }

    private static string Trim320(string value) => value.Length <= 320 ? value : value[..320];

    private void Audit(Guid propertyId, Guid actor, string action, string entity, string? entityId, object? details) =>
        db.AuditLogEntries.Add(new AuditLogEntry
        {
            Id = Guid.NewGuid(), PropertyId = propertyId, ActorUserId = actor, Action = action, EntityType = entity, EntityId = entityId,
            DetailsJson = details is null ? null : JsonSerializer.Serialize(details), CreatedAtUtc = Now
        });

    private static ChargeBatchDto ToDto(ChargeBatch b) => new(b.Id, b.Kind, b.Status, b.ChargeTypeId, b.Period, b.Description,
        b.TotalMinorUnits, b.LineCount, b.DueDate, b.CreatedAtUtc, b.PublishedAtUtc);

    private RecurringPlanDto ToDto(RecurringChargePlan p)
    {
        var next = new List<string>();
        var cursor = p.LastGeneratedPeriod is { } last ? ChargeEngine.PeriodStart(last).AddMonths(p.FrequencyMonths) : p.StartPeriod;
        for (var i = 0; i < 3 && (p.EndPeriod is null || cursor <= p.EndPeriod); i++, cursor = cursor.AddMonths(p.FrequencyMonths))
            next.Add(ChargeEngine.PeriodOf(cursor));
        return new RecurringPlanDto(p.Id, p.ChargeTypeId, p.Name, p.Method, p.AmountMinorUnits, p.FrequencyMonths, p.CreateDayOfMonth,
            p.DueDayOfMonth, ChargeEngine.PeriodOf(p.StartPeriod), p.EndPeriod is { } e ? ChargeEngine.PeriodOf(e) : null, p.IncludeVacantUnits,
            JsonSerializer.Deserialize<List<Guid>>(p.ExcludedUnitIdsJson) ?? [], p.AutoPublish, p.IsActive, p.LastGeneratedPeriod, next);
    }
}
