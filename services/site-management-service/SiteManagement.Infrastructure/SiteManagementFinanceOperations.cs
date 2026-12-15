using Microsoft.EntityFrameworkCore;
using SiteManagement.Application;
using SiteManagement.Domain;

namespace SiteManagement.Infrastructure;

public interface ISiteManagementFinanceOperations
{
    Task<Guid?> ReverseLedgerEntryAsync(Guid propertyId, Guid ledgerEntryId, string reason, Guid actorUserId, CancellationToken ct);
    Task<ExpenseListItemDto> RecordExpenseAsync(Guid propertyId, RecordExpenseRequest req, Guid actorUserId, CancellationToken ct);
    Task<IReadOnlyList<ExpenseListItemDto>> GetExpensesAsync(Guid propertyId, bool? hasDocument, string? category, DateOnly? from, DateOnly? to, CancellationToken ct);
    Task<bool> AttachExpenseDocumentFlagAsync(Guid propertyId, Guid expenseId, Guid actorUserId, CancellationToken ct);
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
            Description = $"{req.Category.Trim()} — {req.Title.Trim()}",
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

        return new PropertyFinanceSummaryDto(cashAndBank, assessed, collected, expenses, Math.Max(0, overdue), docCount, undocCount, rate);
    }
}
