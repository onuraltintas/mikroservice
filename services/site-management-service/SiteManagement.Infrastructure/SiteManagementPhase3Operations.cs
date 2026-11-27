using System.Globalization;
using System.Text;
using Microsoft.EntityFrameworkCore;
using SiteManagement.Application;
using SiteManagement.Domain;

namespace SiteManagement.Infrastructure;

public interface ISiteManagementPhase3Operations
{
    Task<IReadOnlyList<LedgerReportRowDto>> QueryLedgerAsync(Guid propertyId, LedgerFilterQuery filter, CancellationToken ct);
    Task<byte[]> ExportLedgerCsvAsync(Guid propertyId, LedgerFilterQuery filter, CancellationToken ct);
    Task<byte[]> ExportExpensesCsvAsync(Guid propertyId, bool? hasDocument, string? category, DateOnly? from, DateOnly? to, CancellationToken ct);
    Task<IReadOnlyList<UnitBalanceAgingDto>> GetUnitBalancesWithAgingAsync(Guid propertyId, DateOnly asOfDate, CancellationToken ct);
    Task<IReadOnlyList<AuditLogItemDto>> GetAuditLogsAsync(Guid propertyId, int take, CancellationToken ct);
    Task<ResidentDashboardSummaryDto?> GetResidentSummaryAsync(Guid propertyId, Guid residentIdentityUserId, CancellationToken ct);

    Task<AnnouncementDto> CreateAnnouncementAsync(Guid propertyId, CreateAnnouncementRequest req, Guid actorUserId, CancellationToken ct);
    Task<IReadOnlyList<AnnouncementDto>> GetAnnouncementsAsync(Guid propertyId, CancellationToken ct);
    Task<MaintenanceTicketDto> CreateTicketAsync(Guid propertyId, CreateTicketRequest req, Guid actorUserId, CancellationToken ct);
    Task<IReadOnlyList<MaintenanceTicketDto>> GetTicketsAsync(Guid propertyId, Guid? onlyCreatedByUserId, CancellationToken ct);
    Task<MaintenanceTicketDto?> UpdateTicketStatusAsync(Guid propertyId, Guid ticketId, UpdateTicketStatusRequest req, Guid actorUserId, CancellationToken ct);
}

public sealed class SiteManagementPhase3Operations(SiteManagementDbContext db, TimeProvider timeProvider) : ISiteManagementPhase3Operations
{
    public async Task<IReadOnlyList<LedgerReportRowDto>> QueryLedgerAsync(Guid propertyId, LedgerFilterQuery filter, CancellationToken ct)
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

        var items = await query
            .OrderByDescending(x => x.EntryDate)
            .ThenByDescending(x => x.CreatedAtUtc)
            .Take(500)
            .ToListAsync(ct);

        if (!string.IsNullOrWhiteSpace(filter.SearchText))
        {
            var term = filter.SearchText.Trim().ToUpperInvariant();
            items = items.Where(x => x.Description.ToUpperInvariant().Contains(term)).ToList();
        }

        return items.Select(x =>
        {
            Unit? u = x.UnitId.HasValue ? units.GetValueOrDefault(x.UnitId.Value) : null;
            return new LedgerReportRowDto(
                x.Id, x.EntryDate, x.DueDate, x.EntryType, x.ChargeScope, x.PaymentMethod,
                u?.Block?.Name, u?.UnitNumber, x.AmountMinorUnits, x.Description, x.ReversalOfEntryId, x.CreatedAtUtc);
        }).ToList();
    }

    public async Task<byte[]> ExportLedgerCsvAsync(Guid propertyId, LedgerFilterQuery filter, CancellationToken ct)
    {
        var rows = await QueryLedgerAsync(propertyId, filter, ct);
        var sb = new StringBuilder();
        sb.AppendLine("Tarih;Vade;Tur;Blok;Daire;TutarTL;Aciklama");
        foreach (var r in rows)
        {
            var tl = (r.AmountMinorUnits / 100m).ToString("F2", CultureInfo.InvariantCulture);
            sb.AppendLine($"{r.EntryDate:yyyy-MM-dd};{r.DueDate?.ToString("yyyy-MM-dd") ?? ""};{r.EntryType};{Escape(r.BlockName)};{Escape(r.UnitNumber)};{tl};{Escape(r.Description)}");
        }
        return [.. Encoding.UTF8.GetPreamble(), .. Encoding.UTF8.GetBytes(sb.ToString())];
    }

    public async Task<byte[]> ExportExpensesCsvAsync(
        Guid propertyId, bool? hasDocument, string? category, DateOnly? from, DateOnly? to, CancellationToken ct)
    {
        var query = db.ExpenseRecords.AsNoTracking().Where(x => x.PropertyId == propertyId);
        if (hasDocument.HasValue) query = query.Where(x => x.HasDocument == hasDocument.Value);
        if (!string.IsNullOrWhiteSpace(category)) query = query.Where(x => x.Category == category.Trim());
        if (from.HasValue) query = query.Where(x => x.ExpenseDate >= from.Value);
        if (to.HasValue) query = query.Where(x => x.ExpenseDate <= to.Value);

        var rows = await query.OrderByDescending(x => x.ExpenseDate).ToListAsync(ct);
        var sb = new StringBuilder();
        sb.AppendLine("Tarih;Kategori;Baslik;Tedarikci;TutarTL;BelgeDurumu;BelgesizAciklama");
        foreach (var r in rows)
        {
            var tl = (r.AmountMinorUnits / 100m).ToString("F2", CultureInfo.InvariantCulture);
            var doc = r.HasDocument ? "Belgeli" : "Belgesiz";
            sb.AppendLine($"{r.ExpenseDate:yyyy-MM-dd};{Escape(r.Category)};{Escape(r.Title)};{Escape(r.VendorName)};{tl};{doc};{Escape(r.NoDocumentReason)}");
        }
        return [.. Encoding.UTF8.GetPreamble(), .. Encoding.UTF8.GetBytes(sb.ToString())];
    }

    public async Task<IReadOnlyList<UnitBalanceAgingDto>> GetUnitBalancesWithAgingAsync(Guid propertyId, DateOnly asOfDate, CancellationToken ct)
    {
        var units = await db.Units.AsNoTracking()
            .Where(u => u.PropertyId == propertyId && u.IsActive)
            .Include(u => u.Block)
            .OrderBy(u => u.Block!.Name)
            .ThenBy(u => u.FloorNumber)
            .ThenBy(u => u.UnitNumber)
            .ToListAsync(ct);

        var occs = await db.UnitOccupancies.AsNoTracking()
            .Where(o => o.PropertyId == propertyId && o.IsActive)
            .ToListAsync(ct);

        var entries = await db.LedgerEntries.AsNoTracking()
            .Where(e => e.PropertyId == propertyId && e.UnitId != null)
            .ToListAsync(ct);

        var occByUnit = occs.GroupBy(o => o.UnitId).ToDictionary(g => g.Key, g => g.ToList());
        var entriesByUnit = entries.GroupBy(e => e.UnitId!.Value).ToDictionary(g => g.Key, g => g.ToList());

        var result = new List<UnitBalanceAgingDto>(units.Count);
        foreach (var u in units)
        {
            var uEntries = entriesByUnit.GetValueOrDefault(u.Id) ?? [];
            var assessed = uEntries.Where(e => e.EntryType is LedgerEntryType.AssessmentDebit or LedgerEntryType.LateFeeDebit).Sum(e => e.AmountMinorUnits);
            var paid = uEntries.Where(e => e.EntryType == LedgerEntryType.PaymentCredit).Sum(e => e.AmountMinorUnits);
            var paidReversals = uEntries.Where(e => e.EntryType == LedgerEntryType.Reversal && e.PaymentMethod != null).Sum(e => e.AmountMinorUnits);
            var netPaid = Math.Max(0, paid + paidReversals);
            var balance = Math.Max(0, assessed - netPaid);

            var maxOverdueDays = 0;
            if (balance > 0)
            {
                var oldestDue = uEntries
                    .Where(e => e.EntryType == LedgerEntryType.AssessmentDebit && e.DueDate.HasValue && e.DueDate.Value < asOfDate)
                    .Select(e => e.DueDate!.Value)
                    .OrderBy(d => d)
                    .FirstOrDefault();

                if (oldestDue != default)
                    maxOverdueDays = asOfDate.DayNumber - oldestDue.DayNumber;
            }

            var bucket = balance == 0 ? "Borçsuz"
                : maxOverdueDays <= 0 ? "Vadesi Gelmemiş"
                : maxOverdueDays <= 30 ? "1–30 Gün"
                : maxOverdueDays <= 60 ? "31–60 Gün"
                : maxOverdueDays <= 90 ? "61–90 Gün"
                : "90+ Gün";

            var uOccs = occByUnit.GetValueOrDefault(u.Id) ?? [];
            var primary = uOccs.FirstOrDefault(o => o.Role == OccupancyRole.Tenant)?.FullName
                ?? uOccs.FirstOrDefault(o => o.Role == OccupancyRole.Owner)?.FullName;

            result.Add(new UnitBalanceAgingDto(u.Id, u.Block?.Name ?? "", u.UnitNumber, primary, assessed, netPaid, balance, maxOverdueDays, bucket));
        }

        return result;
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

    public async Task<IReadOnlyList<AnnouncementDto>> GetAnnouncementsAsync(Guid propertyId, CancellationToken ct)
    {
        return await db.Announcements.AsNoTracking()
            .Where(x => x.PropertyId == propertyId)
            .OrderByDescending(x => x.IsPinned)
            .ThenByDescending(x => x.CreatedAtUtc)
            .Take(50)
            .Select(x => new AnnouncementDto(x.Id, x.Title, x.Content, x.IsPinned, x.CreatedAtUtc))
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

    public async Task<IReadOnlyList<MaintenanceTicketDto>> GetTicketsAsync(Guid propertyId, Guid? onlyCreatedByUserId, CancellationToken ct)
    {
        var query = db.MaintenanceTickets.AsNoTracking().Where(x => x.PropertyId == propertyId);
        if (onlyCreatedByUserId.HasValue)
            query = query.Where(x => x.CreatedByUserId == onlyCreatedByUserId.Value);

        return await query
            .OrderByDescending(x => x.CreatedAtUtc)
            .Take(100)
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

    private static string Escape(string? value)
    {
        if (string.IsNullOrEmpty(value)) return "";
        var cleaned = value.Replace(";", ",").Replace("\r", " ").Replace("\n", " ");
        // Review: a cell that starts like a formula is opened as text by Excel (CSV formula injection).
        return cleaned.Length > 0 && cleaned[0] is '=' or '+' or '-' or '@' or '\t' ? "'" + cleaned : cleaned;
    }
}
