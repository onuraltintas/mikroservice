using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SiteManagement.Application;
using SiteManagement.Application.Charges;
using SiteManagement.Domain;

namespace SiteManagement.Infrastructure;

public interface ISiteManagementFinanceOperations
{
    Task<Guid?> ReverseLedgerEntryAsync(Guid propertyId, Guid ledgerEntryId, string reason, Guid actorUserId, CancellationToken ct);
    Task<ExpenseListItemDto> RecordExpenseAsync(Guid propertyId, RecordExpenseRequest req, Guid actorUserId, CancellationToken ct);
    Task<IReadOnlyList<ExpenseListItemDto>> GetExpensesAsync(Guid propertyId, bool? hasDocument, string? category, DateOnly? from, DateOnly? to, CancellationToken ct);
    Task<bool> AttachExpenseDocumentFlagAsync(Guid propertyId, Guid expenseId, Guid actorUserId, CancellationToken ct);
    Task<ExpenseListItemDto?> UpdateExpenseDetailsAsync(Guid propertyId, Guid expenseId, UpdateExpenseDetailsRequest req, Guid actorUserId, CancellationToken ct);
    Task<PropertyFinanceSummaryDto> GetFinanceSummaryAsync(Guid propertyId, CancellationToken ct);
}

public sealed class SiteManagementFinanceOperations(SiteManagementDbContext db, TimeProvider timeProvider) : ISiteManagementFinanceOperations
{

    public async Task<Guid?> ReverseLedgerEntryAsync(Guid propertyId, Guid ledgerEntryId, string reason, Guid actorUserId, CancellationToken ct)
    {
        var original = await db.LedgerEntries.FirstOrDefaultAsync(x => x.Id == ledgerEntryId && x.PropertyId == propertyId, ct);
        if (original is null) return null;

        var alreadyReversed = await db.LedgerEntries.AnyAsync(x => x.ReversalOfEntryId == ledgerEntryId && x.PropertyId == propertyId, ct);
        if (alreadyReversed) return null;

        var now = timeProvider.GetUtcNow();
        var reversal = new LedgerEntry
        {
            Id = Guid.NewGuid(),
            PropertyId = propertyId,
            UnitId = original.UnitId,
            UnitOccupancyId = original.UnitOccupancyId,
            FinancialAccountId = original.FinancialAccountId,
            EntryType = LedgerEntryType.Reversal,
            ChargeScope = original.ChargeScope,
            PaymentMethod = original.PaymentMethod,
            AmountMinorUnits = -original.AmountMinorUnits,
            Currency = original.Currency,
            EntryDate = DateOnly.FromDateTime(now.UtcDateTime),
            Description = $"Ters Kayıt ({reason.Trim()}): {original.Description}",
            ReversalOfEntryId = original.Id,
            CreatedByUserId = actorUserId,
            CreatedAtUtc = now
        };
        db.LedgerEntries.Add(reversal);

        db.AuditLogEntries.Add(new AuditLogEntry
        {
            Id = Guid.NewGuid(),
            PropertyId = propertyId,
            ActorUserId = actorUserId,
            Action = "LedgerEntryReversed",
            EntityType = nameof(LedgerEntry),
            EntityId = original.Id.ToString(),
            CreatedAtUtc = now
        });

        await db.SaveChangesAsync(ct);
        return reversal.Id;
    }

    public async Task<ExpenseListItemDto> RecordExpenseAsync(Guid propertyId, RecordExpenseRequest req, Guid actorUserId, CancellationToken ct)
    {
        var now = timeProvider.GetUtcNow();
        var ledger = new LedgerEntry
        {
            Id = Guid.NewGuid(),
            PropertyId = propertyId,
            FinancialAccountId = req.FinancialAccountId,
            EntryType = LedgerEntryType.ExpenseDebit,
            AmountMinorUnits = Math.Abs(req.AmountMinorUnits),
            Currency = "TRY",
            EntryDate = req.ExpenseDate,
            Description = FormatExpenseDescription(req.Category, req.Title),
            CreatedByUserId = actorUserId,
            CreatedAtUtc = now
        };
        db.LedgerEntries.Add(ledger);

        var expense = new ExpenseRecord
        {
            Id = Guid.NewGuid(),
            PropertyId = propertyId,
            FinancialAccountId = req.FinancialAccountId,
            LedgerEntryId = ledger.Id,
            Category = req.Category.Trim(),
            Title = req.Title.Trim(),
            VendorName = req.VendorName?.Trim(),
            AmountMinorUnits = Math.Abs(req.AmountMinorUnits),
            ExpenseDate = req.ExpenseDate,
            HasDocument = req.HasDocument,
            NoDocumentReason = req.HasDocument ? null : req.NoDocumentReason?.Trim(),
            CreatedByUserId = actorUserId,
            CreatedAtUtc = now
        };
        db.ExpenseRecords.Add(expense);

        db.AuditLogEntries.Add(new AuditLogEntry
        {
            Id = Guid.NewGuid(),
            PropertyId = propertyId,
            ActorUserId = actorUserId,
            Action = req.HasDocument ? "DocumentedExpenseRecorded" : "UndocumentedExpenseRecorded",
            EntityType = nameof(ExpenseRecord),
            EntityId = expense.Id.ToString(),
            CreatedAtUtc = now
        });

        await db.SaveChangesAsync(ct);
        return new ExpenseListItemDto(
            expense.Id, expense.FinancialAccountId, expense.Category, expense.Title, expense.VendorName,
            expense.AmountMinorUnits, expense.ExpenseDate, expense.HasDocument, expense.NoDocumentReason, expense.CreatedAtUtc, expense.LedgerEntryId);
    }

    public async Task<IReadOnlyList<ExpenseListItemDto>> GetExpensesAsync(
        Guid propertyId, bool? hasDocument, string? category, DateOnly? from, DateOnly? to, CancellationToken ct)
    {
        var query = db.ExpenseRecords.AsNoTracking().Where(x => x.PropertyId == propertyId);
        if (hasDocument.HasValue) query = query.Where(x => x.HasDocument == hasDocument.Value);
        if (!string.IsNullOrWhiteSpace(category)) query = query.Where(x => x.Category == category.Trim());
        if (from.HasValue) query = query.Where(x => x.ExpenseDate >= from.Value);
        if (to.HasValue) query = query.Where(x => x.ExpenseDate <= to.Value);

        return await query
            .OrderByDescending(x => x.ExpenseDate)
            .ThenByDescending(x => x.CreatedAtUtc)
            .Select(x => new ExpenseListItemDto(
                x.Id, x.FinancialAccountId, x.Category, x.Title, x.VendorName,
                x.AmountMinorUnits, x.ExpenseDate, x.HasDocument, x.NoDocumentReason, x.CreatedAtUtc, x.LedgerEntryId,
                x.LedgerEntryId != null && db.LedgerEntries.Any(e => e.ReversalOfEntryId == x.LedgerEntryId), x.SharedWithResidents))
            .ToListAsync(ct);
    }

    public async Task<bool> AttachExpenseDocumentFlagAsync(Guid propertyId, Guid expenseId, Guid actorUserId, CancellationToken ct)
    {
        var expense = await db.ExpenseRecords.FirstOrDefaultAsync(x => x.Id == expenseId && x.PropertyId == propertyId, ct);
        if (expense is null) return false;
        expense.HasDocument = true;
        expense.NoDocumentReason = null;

        db.AuditLogEntries.Add(new AuditLogEntry
        {
            Id = Guid.NewGuid(),
            PropertyId = propertyId,
            ActorUserId = actorUserId,
            Action = "ExpenseDocumentAttached",
            EntityType = nameof(ExpenseRecord),
            EntityId = expense.Id.ToString(),
            CreatedAtUtc = timeProvider.GetUtcNow()
        });
        await db.SaveChangesAsync(ct);
        return true;
    }

    public async Task<ExpenseListItemDto?> UpdateExpenseDetailsAsync(
        Guid propertyId, Guid expenseId, UpdateExpenseDetailsRequest req, Guid actorUserId, CancellationToken ct)
    {
        var title = req.Title?.Trim() ?? "";
        if (title.Length is 0 or > 180)
            throw new FinanceRuleException("Expense.Invalid", "Başlık zorunludur ve en fazla 180 karakter olabilir.");
        var vendor = string.IsNullOrWhiteSpace(req.VendorName) ? null : req.VendorName.Trim();
        if (vendor is { Length: > 120 })
            throw new FinanceRuleException("Expense.Invalid", "Tedarikçi adı en fazla 120 karakter olabilir.");

        var expense = await db.ExpenseRecords.FirstOrDefaultAsync(x => x.Id == expenseId && x.PropertyId == propertyId, ct);
        if (expense is null) return null;

        if (expense.LedgerEntryId is { } entryId && await db.LedgerEntries.AnyAsync(e => e.ReversalOfEntryId == entryId, ct))
            throw new FinanceRuleException("Expense.Reversed", "Ters kaydedilmiş gider düzenlenemez.");

        var reason = string.IsNullOrWhiteSpace(req.NoDocumentReason) ? null : req.NoDocumentReason.Trim();
        if (!expense.HasDocument && reason is { Length: > 400 })
            throw new FinanceRuleException("Expense.Invalid", "Belgesiz gerekçesi en fazla 400 karakter olabilir.");

        var beforeTitle = expense.Title;
        var beforeVendor = expense.VendorName;
        expense.Title = title;
        expense.VendorName = vendor;
        if (!expense.HasDocument)
            expense.NoDocumentReason = reason is { Length: > 240 } ? reason[..240] : reason;

        if (expense.LedgerEntryId is { } ledgerId)
        {
            var ledger = await db.LedgerEntries.FirstOrDefaultAsync(e => e.Id == ledgerId && e.PropertyId == propertyId, ct);
            if (ledger is not null)
                ledger.Description = FormatExpenseDescription(expense.Category, title);
        }

        db.AuditLogEntries.Add(new AuditLogEntry
        {
            Id = Guid.NewGuid(),
            PropertyId = propertyId,
            ActorUserId = actorUserId,
            Action = "ExpenseDetailsChanged",
            EntityType = nameof(ExpenseRecord),
            EntityId = expense.Id.ToString(),
            DetailsJson = JsonSerializer.Serialize(new { beforeTitle, afterTitle = title, beforeVendor, afterVendor = vendor }),
            CreatedAtUtc = timeProvider.GetUtcNow()
        });

        await db.SaveChangesAsync(ct);
        return new ExpenseListItemDto(
            expense.Id, expense.FinancialAccountId, expense.Category, expense.Title, expense.VendorName,
            expense.AmountMinorUnits, expense.ExpenseDate, expense.HasDocument, expense.NoDocumentReason,
            expense.CreatedAtUtc, expense.LedgerEntryId, IsReversed: false, SharedWithResidents: expense.SharedWithResidents);
    }

    private static string FormatExpenseDescription(string category, string title)
    {
        var text = $"{category.Trim()} — {title.Trim()}";
        return text.Length <= 320 ? text : text[..320];
    }

    /// <summary>Plan 2.8: totals from charges and the books; reversals count against what they reverse.</summary>
    public async Task<PropertyFinanceSummaryDto> GetFinanceSummaryAsync(Guid propertyId, CancellationToken ct)
    {
        var opening = await db.FinancialAccounts.AsNoTracking()
            .Where(x => x.PropertyId == propertyId && x.IsActive)
            .SumAsync(x => (long?)x.OpeningBalanceMinorUnits, ct) ?? 0;

        var today = DateOnly.FromDateTime(timeProvider.GetUtcNow().UtcDateTime);
        var charges = db.Charges.AsNoTracking().Where(c => c.PropertyId == propertyId && c.Status != ChargeStatus.Cancelled)
            .Where(c => db.ChargeBatches.Any(b => b.Id == c.BatchId && b.Status == ChargeBatchStatus.Published));
        var assessed = await charges.SumAsync(c => (long?)c.AmountMinorUnits, ct) ?? 0;
        var paidOnCharges = await charges.SumAsync(c => (long?)c.PaidMinorUnits, ct) ?? 0;
        var overdue = await charges.Where(c => c.DueDate < today).SumAsync(c => (long?)(c.AmountMinorUnits - c.PaidMinorUnits), ct) ?? 0;

        var entries = db.LedgerEntries.AsNoTracking().Where(x => x.PropertyId == propertyId);
        var collected = await entries.Where(e => e.EntryType == LedgerEntryType.PaymentCredit
                || (e.EntryType == LedgerEntryType.Reversal && entries.Any(o => o.Id == e.ReversalOfEntryId && o.EntryType == LedgerEntryType.PaymentCredit)))
            .SumAsync(e => (long?)e.AmountMinorUnits, ct) ?? 0;
        var expenses = await entries.Where(e => e.EntryType == LedgerEntryType.ExpenseDebit
                || (e.EntryType == LedgerEntryType.Reversal && entries.Any(o => o.Id == e.ReversalOfEntryId && o.EntryType == LedgerEntryType.ExpenseDebit)))
            .SumAsync(e => (long?)e.AmountMinorUnits, ct) ?? 0;

        var cashAndBank = opening + collected - expenses;
        var rate = assessed > 0 ? Math.Round((decimal)paidOnCharges / assessed * 100m, 1) : 0m;

        var docCount = await db.ExpenseRecords.CountAsync(x => x.PropertyId == propertyId && x.HasDocument, ct);
        var undocCount = await db.ExpenseRecords.CountAsync(x => x.PropertyId == propertyId && !x.HasDocument, ct);

        return new PropertyFinanceSummaryDto(cashAndBank, assessed, collected, expenses, Math.Max(0, overdue), docCount, undocCount, rate,
            Math.Max(0, assessed - paidOnCharges));
    }
}
