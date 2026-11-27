using System.Text.Encodings.Web;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SiteManagement.Domain;

namespace SiteManagement.Infrastructure;

public sealed record EditLedgerEntryRequest(
    long AmountMinorUnits,
    DateOnly EntryDate,
    DateOnly? DueDate,
    string Description,
    string Reason);

public sealed record DirectMutationResult(bool Succeeded, string? Error, Guid? EntityId);

public interface ISiteManagementDirectMutationOperations
{
    Task<DirectMutationResult> UpdateLedgerEntryAsync(
        Guid propertyId, Guid entryId, EditLedgerEntryRequest req, Guid actorUserId, bool isSystemAdmin, CancellationToken ct);
    Task<DirectMutationResult> DeleteLedgerEntryAsync(
        Guid propertyId, Guid entryId, string reason, Guid actorUserId, bool isSystemAdmin, CancellationToken ct);
    Task<DirectMutationResult> DeleteExpenseAsync(
        Guid propertyId, Guid expenseId, string reason, Guid actorUserId, bool isSystemAdmin, CancellationToken ct);
}

/// <summary>
/// SystemAdmin her zaman; Bina Yöneticisi (PropertyManager) kayıt oluşturulduktan sonraki 48 saat içinde
/// muhasebe/harcama kayıtlarını doğrudan güncelleyebilir veya silebilir.
/// Tüm değişikliklerin eski ve yeni tam JSON snapshot'ı AuditLogEntries.DetailsJson alanına yazılır.
/// </summary>
public sealed class SiteManagementDirectMutationOperations(
    SiteManagementDbContext db,
    TimeProvider timeProvider) : ISiteManagementDirectMutationOperations
{
    public const int ManagerEditWindowHours = 48;
    private static readonly JsonSerializerOptions AuditJsonOptions = new()
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    public async Task<DirectMutationResult> UpdateLedgerEntryAsync(
        Guid propertyId, Guid entryId, EditLedgerEntryRequest req, Guid actorUserId, bool isSystemAdmin, CancellationToken ct)
    {
        if (req.AmountMinorUnits <= 0 || string.IsNullOrWhiteSpace(req.Description) || string.IsNullOrWhiteSpace(req.Reason))
            return new DirectMutationResult(false, "Tutar, açıklama ve düzenleme gerekçesi zorunludur.", null);

        var entry = await db.LedgerEntries.FirstOrDefaultAsync(x => x.Id == entryId && x.PropertyId == propertyId, ct);
        if (entry is null) return new DirectMutationResult(false, "Kayıt bulunamadı.", null);

        var (allowed, err) = await CheckPermissionAndWindowAsync(propertyId, entry.CreatedAtUtc, actorUserId, isSystemAdmin, ct);
        if (!allowed) return new DirectMutationResult(false, err, null);

        var beforeSnapshot = new
        {
            entry.AmountMinorUnits,
            entry.EntryDate,
            entry.DueDate,
            entry.Description
        };

        entry.AmountMinorUnits = req.AmountMinorUnits;
        entry.EntryDate = req.EntryDate;
        entry.DueDate = req.DueDate;
        entry.Description = req.Description.Trim();

        var afterSnapshot = new
        {
            entry.AmountMinorUnits,
            entry.EntryDate,
            entry.DueDate,
            entry.Description
        };

        db.AuditLogEntries.Add(new AuditLogEntry
        {
            Id = Guid.NewGuid(),
            PropertyId = propertyId,
            ActorUserId = actorUserId,
            Action = isSystemAdmin ? "AdminLedgerEntryEdited" : "ManagerLedgerEntryEdited",
            EntityType = nameof(LedgerEntry),
            EntityId = entry.Id.ToString(),
            DetailsJson = JsonSerializer.Serialize(new { reason = req.Reason.Trim(), before = beforeSnapshot, after = afterSnapshot }, AuditJsonOptions),
            CreatedAtUtc = timeProvider.GetUtcNow()
        });

        await db.SaveChangesAsync(ct);
        return new DirectMutationResult(true, null, entry.Id);
    }

    public async Task<DirectMutationResult> DeleteLedgerEntryAsync(
        Guid propertyId, Guid entryId, string reason, Guid actorUserId, bool isSystemAdmin, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(reason))
            return new DirectMutationResult(false, "Silme gerekçesi zorunludur.", null);

        var entry = await db.LedgerEntries.FirstOrDefaultAsync(x => x.Id == entryId && x.PropertyId == propertyId, ct);
        if (entry is null) return new DirectMutationResult(false, "Kayıt bulunamadı.", null);

        var (allowed, err) = await CheckPermissionAndWindowAsync(propertyId, entry.CreatedAtUtc, actorUserId, isSystemAdmin, ct);
        if (!allowed) return new DirectMutationResult(false, err, null);

        var deletedSnapshot = new
        {
            entry.Id,
            entry.EntryType,
            entry.UnitId,
            entry.AmountMinorUnits,
            entry.EntryDate,
            entry.DueDate,
            entry.Description,
            entry.PaymentMethod
        };

        db.LedgerEntries.Remove(entry);
        db.AuditLogEntries.Add(new AuditLogEntry
        {
            Id = Guid.NewGuid(),
            PropertyId = propertyId,
            ActorUserId = actorUserId,
            Action = isSystemAdmin ? "AdminLedgerEntryDeleted" : "ManagerLedgerEntryDeleted",
            EntityType = nameof(LedgerEntry),
            EntityId = entry.Id.ToString(),
            DetailsJson = JsonSerializer.Serialize(new { reason = reason.Trim(), deleted = deletedSnapshot }, AuditJsonOptions),
            CreatedAtUtc = timeProvider.GetUtcNow()
        });

        await db.SaveChangesAsync(ct);
        return new DirectMutationResult(true, null, entry.Id);
    }

    public async Task<DirectMutationResult> DeleteExpenseAsync(
        Guid propertyId, Guid expenseId, string reason, Guid actorUserId, bool isSystemAdmin, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(reason))
            return new DirectMutationResult(false, "Silme gerekçesi zorunludur.", null);

        var expense = await db.ExpenseRecords.FirstOrDefaultAsync(x => x.Id == expenseId && x.PropertyId == propertyId, ct);
        if (expense is null) return new DirectMutationResult(false, "Harcama kaydı bulunamadı.", null);

        var (allowed, err) = await CheckPermissionAndWindowAsync(propertyId, expense.CreatedAtUtc, actorUserId, isSystemAdmin, ct);
        if (!allowed) return new DirectMutationResult(false, err, null);

        if (expense.LedgerEntryId.HasValue)
        {
            var linkedLedger = await db.LedgerEntries.FirstOrDefaultAsync(x => x.Id == expense.LedgerEntryId.Value, ct);
            if (linkedLedger is not null) db.LedgerEntries.Remove(linkedLedger);
        }

        var snapshot = new { expense.Id, expense.Category, expense.Title, expense.AmountMinorUnits, expense.ExpenseDate, expense.HasDocument };
        db.ExpenseRecords.Remove(expense);

        db.AuditLogEntries.Add(new AuditLogEntry
        {
            Id = Guid.NewGuid(),
            PropertyId = propertyId,
            ActorUserId = actorUserId,
            Action = isSystemAdmin ? "AdminExpenseDeleted" : "ManagerExpenseDeleted",
            EntityType = nameof(ExpenseRecord),
            EntityId = expense.Id.ToString(),
            DetailsJson = JsonSerializer.Serialize(new { reason = reason.Trim(), deleted = snapshot }, AuditJsonOptions),
            CreatedAtUtc = timeProvider.GetUtcNow()
        });

        await db.SaveChangesAsync(ct);
        return new DirectMutationResult(true, null, expense.Id);
    }

    private async Task<(bool Allowed, string? Error)> CheckPermissionAndWindowAsync(
        Guid propertyId, DateTimeOffset createdAtUtc, Guid actorUserId, bool isSystemAdmin, CancellationToken ct)
    {
        if (isSystemAdmin) return (true, null);

        var isManager = await db.PropertyMemberships.AnyAsync(
            x => x.PropertyId == propertyId && x.IdentityUserId == actorUserId && x.Role == PropertyRole.PropertyManager && x.IsActive, ct);
        if (!isManager)
            return (false, "Doğrudan düzenleme/silme yetkisi yalnızca Site Yöneticisi veya Sistem Yöneticisine aittir.");

        var ageHours = (timeProvider.GetUtcNow() - createdAtUtc).TotalHours;
        if (ageHours > ManagerEditWindowHours)
            return (false, $"Bina yöneticisi için {ManagerEditWindowHours} saatlik doğrudan düzenleme/silme süresi dolmuş. Ters kayıt (Reversal) kullanabilir veya Sistem Yöneticisinden destek alabilirsiniz.");

        return (true, null);
    }
}
