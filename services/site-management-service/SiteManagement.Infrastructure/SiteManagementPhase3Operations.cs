using System.Globalization;
using System.Text;
using Microsoft.EntityFrameworkCore;
using SiteManagement.Application;
using SiteManagement.Domain;

namespace SiteManagement.Infrastructure;

public interface ISiteManagementPhase3Operations
{
    Task<IReadOnlyList<LedgerReportRowDto>> QueryLedgerAsync(Guid propertyId, LedgerFilterQuery filter, CancellationToken ct, int skip = 0, int? take = 500);
    Task<LedgerPageDto> QueryLedgerPageAsync(Guid propertyId, LedgerFilterQuery filter, int skip, int take, CancellationToken ct);
    Task<byte[]> ExportLedgerXlsxAsync(Guid propertyId, LedgerFilterQuery filter, CancellationToken ct);
    Task<byte[]> ExportExpensesXlsxAsync(Guid propertyId, bool? hasDocument, string? category, DateOnly? from, DateOnly? to, CancellationToken ct);
    Task<IReadOnlyList<UnitBalanceAgingDto>> GetUnitBalancesWithAgingAsync(Guid propertyId, DateOnly asOfDate, CancellationToken ct);
    Task<IReadOnlyList<AuditLogItemDto>> GetAuditLogsAsync(Guid propertyId, int take, CancellationToken ct);
    Task<ResidentDashboardSummaryDto?> GetResidentSummaryAsync(Guid propertyId, Guid residentIdentityUserId, CancellationToken ct);

    Task<AnnouncementDto> CreateAnnouncementAsync(Guid propertyId, CreateAnnouncementRequest req, Guid actorUserId, CancellationToken ct);
    Task<IReadOnlyList<AnnouncementDto>> GetAnnouncementsAsync(Guid propertyId, CancellationToken ct, int skip = 0, int take = 50);
    Task<MaintenanceTicketDto> CreateTicketAsync(Guid propertyId, CreateTicketRequest req, Guid actorUserId, CancellationToken ct);
    Task<IReadOnlyList<MaintenanceTicketDto>> GetTicketsAsync(Guid propertyId, Guid? onlyCreatedByUserId, CancellationToken ct, string? state = null, int skip = 0, int take = 100);
    Task<MaintenanceTicketDto?> UpdateTicketStatusAsync(Guid propertyId, Guid ticketId, UpdateTicketStatusRequest req, Guid actorUserId, CancellationToken ct);
}

public sealed class SiteManagementPhase3Operations(SiteManagementDbContext db, TimeProvider timeProvider) : ISiteManagementPhase3Operations
{
    public async Task<IReadOnlyList<LedgerReportRowDto>> QueryLedgerAsync(Guid propertyId, LedgerFilterQuery filter, CancellationToken ct, int skip = 0, int? take = 500)
    {
        var (query, units) = await LedgerQueryAsync(propertyId, filter, ct);
        var ordered = query.OrderByDescending(x => x.EntryDate).ThenByDescending(x => x.CreatedAtUtc).Skip(skip);
        // No take is the Excel export: every matching row (18.12.2026: it stopped at 500 and dropped the oldest payments).
        return await ToLedgerRowsAsync(take is { } t ? ordered.Take(t) : ordered, units, ct);
    }

    public async Task<LedgerPageDto> QueryLedgerPageAsync(Guid propertyId, LedgerFilterQuery filter, int skip, int take, CancellationToken ct)
    {
        var (query, units) = await LedgerQueryAsync(propertyId, filter, ct);
        var count = await query.CountAsync(ct);
        // The total leaves out cancelled payments, as the receipts they replaced no longer count.
        var total = await query.Where(x => !db.LedgerEntries.Any(r => r.ReversalOfEntryId == x.Id)).SumAsync(x => (long?)x.AmountMinorUnits, ct) ?? 0;
        var items = await ToLedgerRowsAsync(query.OrderByDescending(x => x.EntryDate).ThenByDescending(x => x.CreatedAtUtc).Skip(skip).Take(take), units, ct);
        return new LedgerPageDto(items, count, total);
    }

    private async Task<(IQueryable<LedgerEntry> Query, Dictionary<Guid, Unit> Units)> LedgerQueryAsync(Guid propertyId, LedgerFilterQuery filter, CancellationToken ct)
    {
        var units = await db.Units.AsNoTracking()
            .Where(u => u.PropertyId == propertyId)
            .Include(u => u.Block)
            .ToDictionaryAsync(u => u.Id, ct);

        var query = db.LedgerEntries.AsNoTracking().Where(x => x.PropertyId == propertyId);
        if (filter.FromDate.HasValue) query = query.Where(x => x.EntryDate >= filter.FromDate.Value);
        if (filter.ToDate.HasValue) query = query.Where(x => x.EntryDate <= filter.ToDate.Value);
        if (filter.EntryType.HasValue) query = query.Where(x => x.EntryType == filter.EntryType.Value);
        if (filter.UnitId.HasValue) query = query.Where(x => x.UnitId == filter.UnitId.Value);
        if (filter.PaymentMethod.HasValue) query = query.Where(x => x.PaymentMethod == filter.PaymentMethod.Value);
        if (filter.MinAmountMinorUnits.HasValue) query = query.Where(x => Math.Abs(x.AmountMinorUnits) >= filter.MinAmountMinorUnits.Value);
        if (filter.MaxAmountMinorUnits.HasValue) query = query.Where(x => Math.Abs(x.AmountMinorUnits) <= filter.MaxAmountMinorUnits.Value);

        if (filter.BlockId.HasValue)
        {
            var blockUnitIds = units.Values.Where(u => u.BlockId == filter.BlockId.Value).Select(u => u.Id).ToHashSet();
            query = query.Where(x => x.UnitId.HasValue && blockUnitIds.Contains(x.UnitId.Value));
        }

        if (!string.IsNullOrWhiteSpace(filter.SearchText))
        {
            // Searched over every matching row, in Turkish case, in the description, the receipt number and the flat (G-7, "G Blok G7").
            var term = Paging.Fold(filter.SearchText);
            var compact = Paging.Compact(filter.SearchText);
            var unitHits = units.Values.Where(u => compact.Length > 0 &&
                    (Paging.Compact(u.UnitNumber) == compact || Paging.Compact($"{u.Block?.Name} {u.UnitNumber}") == compact))
                .Select(u => u.Id).ToHashSet();
            var candidates = await query.Select(x => new { x.Id, x.Description, x.ReceiptNumber, x.UnitId }).ToListAsync(ct);
            var ids = candidates.Where(c => Paging.Fold(c.Description).Contains(term) || Paging.Fold(c.ReceiptNumber).Contains(term)
                    || (c.UnitId is { } u && unitHits.Contains(u)))
                .Select(c => c.Id).ToList();
            query = query.Where(x => ids.Contains(x.Id));
        }
        return (query, units);
    }

    private async Task<IReadOnlyList<LedgerReportRowDto>> ToLedgerRowsAsync(IQueryable<LedgerEntry> page, Dictionary<Guid, Unit> units, CancellationToken ct)
    {
        var items = await page.ToListAsync(ct);
        var ids = items.Select(x => x.Id).ToList();
        var reversed = (await db.LedgerEntries.AsNoTracking().Where(e => e.ReversalOfEntryId != null && ids.Contains(e.ReversalOfEntryId.Value))
            .Select(e => e.ReversalOfEntryId!.Value).ToListAsync(ct)).ToHashSet();
        return items.Select(x =>
        {
            Unit? u = x.UnitId.HasValue ? units.GetValueOrDefault(x.UnitId.Value) : null;
            return new LedgerReportRowDto(
                x.Id, x.EntryDate, x.DueDate, x.EntryType, x.ChargeScope, x.PaymentMethod,
                u?.Block?.Name, u?.UnitNumber, x.AmountMinorUnits, x.Description, x.ReversalOfEntryId, x.CreatedAtUtc, x.ReceiptNumber, reversed.Contains(x.Id));
        }).ToList();
    }

    public async Task<byte[]> ExportLedgerXlsxAsync(Guid propertyId, LedgerFilterQuery filter, CancellationToken ct)
    {
        var rows = await QueryLedgerAsync(propertyId, filter, ct, take: null);
        var site = await db.Properties.AsNoTracking().Where(p => p.Id == propertyId).Select(p => p.Name).FirstAsync(ct);
        var title = filter.EntryType == LedgerEntryType.PaymentCredit ? "Tahsilatlar" : "Hesap hareketleri";
        return Reports.XlsxWriter.Write([new Reports.XlsxSheet(title, $"{site} — {title.ToLower(new CultureInfo("tr-TR"))}{Span(filter.FromDate, filter.ToDate)}",
            ["Tarih", "Vade", "Tür", "Yöntem", "Blok", "Daire", "Açıklama", "Makbuz", "İptal", "Tutar"],
            rows.Select(r => (IReadOnlyList<object?>)[r.EntryDate, r.DueDate, EntryLabel(r.EntryType), MethodLabel(r.PaymentMethod), r.BlockName, r.UnitNumber,
                r.Description, r.ReceiptNumber, r.IsReversed ? "Evet" : "", r.AmountMinorUnits]).ToList())]);
    }

    public async Task<byte[]> ExportExpensesXlsxAsync(
        Guid propertyId, bool? hasDocument, string? category, DateOnly? from, DateOnly? to, CancellationToken ct)
    {
        var query = db.ExpenseRecords.AsNoTracking().Where(x => x.PropertyId == propertyId);
        if (hasDocument.HasValue) query = query.Where(x => x.HasDocument == hasDocument.Value);
        if (!string.IsNullOrWhiteSpace(category)) query = query.Where(x => x.Category == category.Trim());
        if (from.HasValue) query = query.Where(x => x.ExpenseDate >= from.Value);
        if (to.HasValue) query = query.Where(x => x.ExpenseDate <= to.Value);

        var rows = await query.OrderByDescending(x => x.ExpenseDate).ToListAsync(ct);
        var site = await db.Properties.AsNoTracking().Where(p => p.Id == propertyId).Select(p => p.Name).FirstAsync(ct);
        return Reports.XlsxWriter.Write([new Reports.XlsxSheet("Giderler", $"{site} — giderler{Span(from, to)}",
            ["Tarih", "Kategori", "Açıklama", "Tedarikçi", "Belge", "Belgesiz gerekçe", "Tutar"],
            rows.Select(r => (IReadOnlyList<object?>)[r.ExpenseDate, r.Category, r.Title, r.VendorName, r.HasDocument ? "Var" : "Yok", r.NoDocumentReason, r.AmountMinorUnits]).ToList(),
            ["Toplam", null, null, null, null, null, rows.Sum(r => r.AmountMinorUnits)])]);
    }

    private static string Span(DateOnly? from, DateOnly? to) =>
        from is null && to is null ? "" : $" ({from?.ToString("dd.MM.yyyy") ?? "…"} – {to?.ToString("dd.MM.yyyy") ?? "…"})";

    private static string EntryLabel(LedgerEntryType t) => t switch
    {
        LedgerEntryType.AssessmentDebit => "Borç",
        LedgerEntryType.LateFeeDebit => "Gecikme tazminatı",
        LedgerEntryType.PaymentCredit => "Tahsilat",
        LedgerEntryType.ExpenseDebit => "Gider",
        LedgerEntryType.Reversal => "İptal kaydı",
        _ => t.ToString()
    };

    private static string MethodLabel(PaymentMethod? m) => m switch
    {
        PaymentMethod.ManualCash => "Nakit",
        PaymentMethod.ManualBankTransfer => "Havale/EFT",
        PaymentMethod.BankStatementAuto => "Banka ekstresi",
        PaymentMethod.OnlineCard => "Kart",
        _ => ""
    };

    /// <summary>Plan 2.8: balances and aging from the charges (cancelled ones excluded, drafts not yet debts).</summary>
    public async Task<IReadOnlyList<UnitBalanceAgingDto>> GetUnitBalancesWithAgingAsync(Guid propertyId, DateOnly asOfDate, CancellationToken ct)
    {
        var units = (await db.Units.AsNoTracking()
            .Where(u => u.PropertyId == propertyId && u.IsActive)
            .Include(u => u.Block)
            .ToListAsync(ct))
            .OrderBy(u => u.Block!.Name, NaturalComparer.Instance)
            .ThenBy(u => u.FloorNumber)
            .ThenBy(u => u.UnitNumber, NaturalComparer.Instance)
            .ToList();

        var occs = await db.UnitOccupancies.AsNoTracking()
            .Where(o => o.PropertyId == propertyId && o.IsActive)
            .ToListAsync(ct);

        var charges = await db.Charges.AsNoTracking()
            .Where(c => c.PropertyId == propertyId && c.Status != ChargeStatus.Cancelled)
            .Where(c => db.ChargeBatches.Any(b => b.Id == c.BatchId && b.Status == ChargeBatchStatus.Published))
            .Select(c => new { c.UnitId, c.AmountMinorUnits, c.PaidMinorUnits, c.DueDate })
            .ToListAsync(ct);
        var byUnit = charges.GroupBy(c => c.UnitId).ToDictionary(g => g.Key, g => g.ToList());

        return units.Select(u =>
        {
            var list = byUnit.GetValueOrDefault(u.Id) ?? [];
            var assessed = list.Sum(c => c.AmountMinorUnits);
            var paid = list.Sum(c => c.PaidMinorUnits);
            var oldestOverdue = list.Where(c => c.AmountMinorUnits > c.PaidMinorUnits && c.DueDate < asOfDate)
                .Select(c => (DateOnly?)c.DueDate).Min();
            var days = oldestOverdue is { } d ? asOfDate.DayNumber - d.DayNumber : 0;
            var bucket = days == 0 ? "Güncel" : days <= 30 ? "0–30 Gün" : days <= 60 ? "31–60 Gün" : days <= 90 ? "61–90 Gün" : "90+ Gün";
            var resident = occs.Where(o => o.UnitId == u.Id).OrderByDescending(o => o.Role == OccupancyRole.Tenant).FirstOrDefault()?.FullName;
            return new UnitBalanceAgingDto(u.Id, u.Block?.Name ?? "", u.UnitNumber, resident, assessed, paid,
                Math.Max(0, assessed - paid), days, bucket);
        }).ToList();
    }

    public async Task<IReadOnlyList<AuditLogItemDto>> GetAuditLogsAsync(Guid propertyId, int take, CancellationToken ct)
    {
        return await db.AuditLogEntries.AsNoTracking()
            .Where(x => x.PropertyId == propertyId)
            .OrderByDescending(x => x.CreatedAtUtc)
            .Take(Math.Clamp(take, 1, 500))
            .Select(x => new AuditLogItemDto(x.Id, x.ActorUserId, x.ImpersonatedByAdminId, x.Action, x.EntityType, x.EntityId, x.CreatedAtUtc))
            .ToListAsync(ct);
    }

    /// <summary>
    /// KVKK Uyumlu Sakin Özeti: Yalnızca oturum açan sakinin kendi dairesinin hareketlerini döner;
    /// komşu dairelerin borçları kesinlikle sızdırılmaz. Site geneli sadece anonim toplam gelir/gider olarak verilir.
    /// </summary>
    public async Task<ResidentDashboardSummaryDto?> GetResidentSummaryAsync(Guid propertyId, Guid residentIdentityUserId, CancellationToken ct)
    {
        var property = await db.Properties.AsNoTracking().FirstOrDefaultAsync(p => p.Id == propertyId, ct);
        if (property is null) return null;

        var myOccs = await db.UnitOccupancies.AsNoTracking()
            .Where(o => o.PropertyId == propertyId && o.IdentityUserId == residentIdentityUserId && o.IsActive)
            .Include(o => o.Unit)
            .ThenInclude(u => u!.Block)
            .ToListAsync(ct);

        var unitLabel = myOccs.FirstOrDefault()?.Unit is { } firstUnit
            ? $"{firstUnit.Block?.Name} · Daire {firstUnit.UnitNumber}"
            : null;

        // Review (KVKK): an owner sees the unit's whole history; a tenant only the entries of their own tenancy,
        // never a previous tenant's.
        var ownedUnitIds = myOccs.Where(o => o.Role == OccupancyRole.Owner).Select(o => o.UnitId).Distinct().ToList();
        var myOccupancyIds = myOccs.Select(o => o.Id).ToList();

        var scoped = myOccs.Count == 0
            ? []
            : await db.LedgerEntries.AsNoTracking()
                .Where(e => e.PropertyId == propertyId && (
                    (e.UnitId.HasValue && ownedUnitIds.Contains(e.UnitId.Value))
                    || (e.UnitOccupancyId.HasValue && myOccupancyIds.Contains(e.UnitOccupancyId.Value))))
                .ToListAsync(ct);

        // Totals over the whole scope (not only the latest page); a reversal counts against the entry it reverses.
        var typeById = scoped.ToDictionary(e => e.Id, e => e.EntryType);
        LedgerEntryType EffectiveType(LedgerEntry e) =>
            e.EntryType == LedgerEntryType.Reversal && e.ReversalOfEntryId is { } original && typeById.TryGetValue(original, out var t) ? t : e.EntryType;

        var assessed = scoped.Where(e => EffectiveType(e) is LedgerEntryType.AssessmentDebit or LedgerEntryType.LateFeeDebit).Sum(e => e.AmountMinorUnits);
        var paid = scoped.Where(e => EffectiveType(e) == LedgerEntryType.PaymentCredit).Sum(e => e.AmountMinorUnits);
        var balance = Math.Max(0, assessed - paid);

        var myEntries = scoped
            .OrderByDescending(e => e.EntryDate)
            .ThenByDescending(e => e.CreatedAtUtc)
            .Take(100)
            .ToList();

        // Anonim site toplamları (KVKK uyumlu)
        var siteIncome = await db.LedgerEntries.AsNoTracking()
            .Where(e => e.PropertyId == propertyId && e.EntryType == LedgerEntryType.PaymentCredit)
            .SumAsync(e => (long?)e.AmountMinorUnits, ct) ?? 0;

        var siteExpense = await db.LedgerEntries.AsNoTracking()
            .Where(e => e.PropertyId == propertyId && e.EntryType == LedgerEntryType.ExpenseDebit)
            .SumAsync(e => (long?)e.AmountMinorUnits, ct) ?? 0;

        var personalDtos = myEntries.Select(e => new ResidentPersonalLedgerItemDto(
            e.Id, e.EntryDate, e.DueDate, e.EntryType, e.AmountMinorUnits, e.Description)).ToList();

        return new ResidentDashboardSummaryDto(
            property.Id, property.Name, unitLabel, assessed, paid, balance, personalDtos, siteIncome, siteExpense);
    }

    public async Task<AnnouncementDto> CreateAnnouncementAsync(Guid propertyId, CreateAnnouncementRequest req, Guid actorUserId, CancellationToken ct)
    {
        var now = timeProvider.GetUtcNow();
        var entity = new Announcement
        {
            Id = Guid.NewGuid(),
            PropertyId = propertyId,
            Title = req.Title.Trim(),
            Content = req.Content.Trim(),
            IsPinned = req.IsPinned,
            CreatedByUserId = actorUserId,
            CreatedAtUtc = now
        };
        db.Announcements.Add(entity);
        await db.SaveChangesAsync(ct);
        return new AnnouncementDto(entity.Id, entity.Title, entity.Content, entity.IsPinned, entity.CreatedAtUtc);
    }

    public async Task<IReadOnlyList<AnnouncementDto>> GetAnnouncementsAsync(Guid propertyId, CancellationToken ct, int skip = 0, int take = 50)
    {
        return await db.Announcements.AsNoTracking()
            .Where(x => x.PropertyId == propertyId)
            .OrderByDescending(x => x.IsPinned)
            .ThenByDescending(x => x.CreatedAtUtc)
            .Skip(skip).Take(take)
            .Select(x => new AnnouncementDto(x.Id, x.Title, x.Content, x.IsPinned, x.CreatedAtUtc, x.GeneralMeetingId))
            .ToListAsync(ct);
    }

    public async Task<MaintenanceTicketDto> CreateTicketAsync(Guid propertyId, CreateTicketRequest req, Guid actorUserId, CancellationToken ct)
    {
        var now = timeProvider.GetUtcNow();
        var entity = new MaintenanceTicket
        {
            Id = Guid.NewGuid(),
            PropertyId = propertyId,
            UnitId = req.UnitId,
            CreatedByUserId = actorUserId,
            Category = req.Category.Trim(),
            Title = req.Title.Trim(),
            Description = req.Description.Trim(),
            HasPhotoAttachment = req.HasPhotoAttachment,
            Status = TicketStatus.Open,
            CreatedAtUtc = now,
            UpdatedAtUtc = now
        };
        db.MaintenanceTickets.Add(entity);
        await db.SaveChangesAsync(ct);

        return new MaintenanceTicketDto(entity.Id, entity.UnitId, entity.Category, entity.Title, entity.Description,
            entity.HasPhotoAttachment, entity.Status, entity.ManagerNote, entity.CreatedAtUtc, entity.UpdatedAtUtc);
    }

    public async Task<IReadOnlyList<MaintenanceTicketDto>> GetTicketsAsync(Guid propertyId, Guid? onlyCreatedByUserId, CancellationToken ct,
        string? state = null, int skip = 0, int take = 100)
    {
        var query = db.MaintenanceTickets.AsNoTracking().Where(x => x.PropertyId == propertyId);
        if (onlyCreatedByUserId.HasValue)
            query = query.Where(x => x.CreatedByUserId == onlyCreatedByUserId.Value);
        // "open": waiting or in progress; "done": resolved or closed (18.12.2026, so a page holds only what the tab shows).
        if (state == "open") query = query.Where(x => x.Status == TicketStatus.Open || x.Status == TicketStatus.InProgress);
        else if (state == "done") query = query.Where(x => x.Status == TicketStatus.Resolved || x.Status == TicketStatus.Closed);

        return await query
            .OrderByDescending(x => x.CreatedAtUtc)
            .Skip(skip).Take(take)
            .Select(x => new MaintenanceTicketDto(x.Id, x.UnitId, x.Category, x.Title, x.Description,
                x.HasPhotoAttachment, x.Status, x.ManagerNote, x.CreatedAtUtc, x.UpdatedAtUtc))
            .ToListAsync(ct);
    }

    public async Task<MaintenanceTicketDto?> UpdateTicketStatusAsync(
        Guid propertyId, Guid ticketId, UpdateTicketStatusRequest req, Guid actorUserId, CancellationToken ct)
    {
        var entity = await db.MaintenanceTickets.FirstOrDefaultAsync(x => x.Id == ticketId && x.PropertyId == propertyId, ct);
        if (entity is null) return null;

        var now = timeProvider.GetUtcNow();
        entity.Status = req.Status;
        entity.ManagerNote = req.ManagerNote?.Trim();
        entity.UpdatedAtUtc = now;

        db.AuditLogEntries.Add(new AuditLogEntry
        {
            Id = Guid.NewGuid(),
            PropertyId = propertyId,
            ActorUserId = actorUserId,
            Action = $"TicketStatusChanged:{req.Status}",
            EntityType = nameof(MaintenanceTicket),
            EntityId = entity.Id.ToString(),
            CreatedAtUtc = now
        });

        await db.SaveChangesAsync(ct);
        return new MaintenanceTicketDto(entity.Id, entity.UnitId, entity.Category, entity.Title, entity.Description,
            entity.HasPhotoAttachment, entity.Status, entity.ManagerNote, entity.CreatedAtUtc, entity.UpdatedAtUtc);
    }

}
