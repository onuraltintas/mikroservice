using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using SiteManagement.Domain;
using SiteManagement.Infrastructure.Payments;

namespace SiteManagement.Infrastructure.Files;

/// <summary>The kinds of stored file; the admin panel lists, sizes and deletes them by kind.</summary>
public static class SiteFileKinds
{
    public const string NoticeReceipt = "dekont";          // a resident's bank receipt on a transfer notice
    public const string PaymentReceipt = "tahsilat-dekontu"; // a receipt the manager attached to a payment
    public const string TicketPhoto = "talep-fotografi";
    public const string ExpenseDocument = "gider-belgesi";
    public static readonly string[] All = [NoticeReceipt, PaymentReceipt, TicketPhoto, ExpenseDocument];
}

/// <summary>How long each kind is kept (days); 0 keeps it for ever. Configurable under SiteManagement:Retention.</summary>
public sealed record SiteFileRetention(int ReceiptDays, int TicketPhotoDays, int ExpenseDocumentDays)
{
    public static SiteFileRetention From(IConfiguration c) => new(
        c.GetValue("SiteManagement:Retention:ReceiptDays", 365),
        c.GetValue("SiteManagement:Retention:TicketPhotoDays", 365),
        c.GetValue("SiteManagement:Retention:ExpenseDocumentDays", 3653));
}

public sealed record SiteFileKindSummary(string Kind, int Count, long Bytes, DateTimeOffset? Oldest);
public sealed record SiteFileItem(Guid Id, string Kind, string FileName, string ContentType, long Bytes, DateTimeOffset UploadedAtUtc, string Owner);
public sealed record RetentionResult(int NoticeReceipts, int PaymentReceipts, int TicketPhotos, int ExpenseDocuments);
public sealed record SharedInvoiceFile(Guid Id, string FileName, string ContentType);
public sealed record SharedInvoiceDto(Guid Id, string Category, string Title, string? VendorName, long AmountMinorUnits, DateOnly ExpenseDate, IReadOnlyList<SharedInvoiceFile> Files);

/// <summary>
/// 15.12.2026: receipts on payments, bills shown to residents, and the life of stored files. Bank receipts and request
/// photos are removed after <see cref="SiteFileRetention"/> (the bank keeps the original receipt); expense documents are
/// kept for ten years by default. The system admin can delete any file earlier; every deletion is written to the audit log.
/// </summary>
public sealed class SiteFileOperations(SiteManagementDbContext db, ISiteAttachmentScanner scanner, SiteFileStorageOptions storage,
    SiteFileRetention retention, TimeProvider time)
{
    public const long MaxReceiptBytes = 5 * 1024 * 1024;
    private DateTimeOffset Now => time.GetUtcNow();

    // ---------------- receipts on payments ----------------

    public async Task<(bool Ok, string? Error)> AttachPaymentReceiptAsync(Guid propertyId, Guid entryId, string fileName, byte[] content, Guid actor, CancellationToken ct)
    {
        if (content.Length == 0 || content.Length > MaxReceiptBytes) return (false, "Dekont 5 MB'tan küçük olmalıdır.");
        var entry = await db.LedgerEntries.AsNoTracking().FirstOrDefaultAsync(e => e.Id == entryId && e.PropertyId == propertyId && e.EntryType == LedgerEntryType.PaymentCredit, ct);
        if (entry is null) return (false, "Tahsilat bulunamadı.");
        var (valid, contentType, error) = LocalSiteAttachmentService.ValidateMagicBytes(content, fileName);
        if (!valid) return (false, error);
        var (clean, reason) = await scanner.ScanAsync(content, fileName, ct);
        if (!clean) return (false, reason ?? "Dosya güvenlik taramasından geçemedi.");

        var existing = await db.PaymentReceiptFiles.FirstOrDefaultAsync(f => f.LedgerEntryId == entryId, ct);
        if (existing is not null) { DeleteFile(existing.StorageRelativePath); db.PaymentReceiptFiles.Remove(existing); }
        var id = Guid.NewGuid();
        var relative = Path.Combine(propertyId.ToString("N"), "payments", $"{id:N}{Extension(contentType!)}");
        var full = Path.Combine(storage.RootPath, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        await File.WriteAllBytesAsync(full, content, ct);
        db.PaymentReceiptFiles.Add(new PaymentReceiptFile
        {
            Id = id, PropertyId = propertyId, LedgerEntryId = entryId, OriginalFileName = Path.GetFileName(fileName), ContentType = contentType!,
            SizeBytes = content.LongLength, StorageRelativePath = relative, UploadedByUserId = actor, UploadedAtUtc = Now
        });
        Audit(propertyId, actor, "PaymentReceiptAttached", nameof(LedgerEntry), entryId.ToString());
        await db.SaveChangesAsync(ct);
        return (true, null);
    }

    /// <summary>The receipt of a payment: the one the manager attached, else the resident's from the approved transfer notice.</summary>
    public async Task<(byte[] Bytes, string ContentType, string FileName)?> PaymentReceiptAsync(Guid propertyId, Guid entryId, CancellationToken ct)
    {
        var own = await db.PaymentReceiptFiles.AsNoTracking().FirstOrDefaultAsync(f => f.LedgerEntryId == entryId && f.PropertyId == propertyId, ct);
        if (own is not null && Read(own.StorageRelativePath) is { } bytes) return (bytes, own.ContentType, own.OriginalFileName);
        var notice = await db.PaymentNotices.AsNoTracking()
            .FirstOrDefaultAsync(n => n.PropertyId == propertyId && n.PaymentLedgerEntryId == entryId && n.ReceiptPath != null, ct);
        if (notice is not null && Read(notice.ReceiptPath!) is { } noticeBytes)
            return (noticeBytes, notice.ReceiptContentType ?? "application/octet-stream", notice.ReceiptFileName ?? "dekont");
        return null;
    }

    /// <summary>Which of these payments have a receipt to open.</summary>
    public async Task<HashSet<Guid>> PaymentsWithReceiptAsync(Guid propertyId, IReadOnlyCollection<Guid> entryIds, CancellationToken ct)
    {
        var own = await db.PaymentReceiptFiles.AsNoTracking().Where(f => f.PropertyId == propertyId && entryIds.Contains(f.LedgerEntryId)).Select(f => f.LedgerEntryId).ToListAsync(ct);
        var notices = await db.PaymentNotices.AsNoTracking()
            .Where(n => n.PropertyId == propertyId && n.PaymentLedgerEntryId != null && entryIds.Contains(n.PaymentLedgerEntryId.Value) && n.ReceiptPath != null)
            .Select(n => n.PaymentLedgerEntryId!.Value).ToListAsync(ct);
        return [.. own, .. notices];
    }

    // ---------------- bills shown to residents ----------------

    public async Task<bool> ShareExpenseAsync(Guid propertyId, Guid expenseId, bool share, Guid actor, CancellationToken ct)
    {
        var expense = await db.ExpenseRecords.FirstOrDefaultAsync(e => e.Id == expenseId && e.PropertyId == propertyId, ct);
        if (expense is null) return false;
        expense.SharedWithResidents = share;
        Audit(propertyId, actor, share ? "ExpenseSharedWithResidents" : "ExpenseUnshared", nameof(ExpenseRecord), expenseId.ToString());
        await db.SaveChangesAsync(ct);
        return true;
    }

    /// <summary>Only bills the manager shared and that have a file; nothing else of the site's expenses.</summary>
    public async Task<IReadOnlyList<SharedInvoiceDto>> SharedInvoicesAsync(Guid propertyId, CancellationToken ct)
    {
        var expenses = await db.ExpenseRecords.AsNoTracking().Where(e => e.PropertyId == propertyId && e.SharedWithResidents)
            .OrderByDescending(e => e.ExpenseDate).Take(200).ToListAsync(ct);
        var ids = expenses.Select(e => e.Id).ToList();
        var files = await db.ExpenseAttachments.AsNoTracking().Where(a => ids.Contains(a.ExpenseRecordId)).OrderBy(a => a.UploadedAtUtc).ToListAsync(ct);
        return expenses.Select(e => new SharedInvoiceDto(e.Id, e.Category, e.Title, e.VendorName, e.AmountMinorUnits, e.ExpenseDate,
                files.Where(f => f.ExpenseRecordId == e.Id).Select(f => new SharedInvoiceFile(f.Id, f.OriginalFileName, f.ContentType)).ToList()))
            .Where(e => e.Files.Count > 0).ToList();
    }

    public async Task<(byte[] Bytes, string ContentType, string FileName)?> SharedInvoiceFileAsync(Guid propertyId, Guid expenseId, Guid fileId, CancellationToken ct)
    {
        var shared = await db.ExpenseRecords.AsNoTracking().AnyAsync(e => e.Id == expenseId && e.PropertyId == propertyId && e.SharedWithResidents, ct);
        if (!shared) return null;
        var file = await db.ExpenseAttachments.AsNoTracking().FirstOrDefaultAsync(a => a.Id == fileId && a.ExpenseRecordId == expenseId, ct);
        return file is not null && Read(file.StorageRelativePath) is { } bytes ? (bytes, file.ContentType, file.OriginalFileName) : null;
    }

    // ---------------- the manager removes a wrong expense document ----------------

    public async Task<bool> DeleteExpenseDocumentAsync(Guid propertyId, Guid expenseId, Guid attachmentId, Guid actor, CancellationToken ct)
    {
        var file = await db.ExpenseAttachments.FirstOrDefaultAsync(a => a.Id == attachmentId && a.ExpenseRecordId == expenseId && a.PropertyId == propertyId, ct);
        if (file is null) return false;
        DeleteFile(file.StorageRelativePath);
        db.ExpenseAttachments.Remove(file);
        if (!await db.ExpenseAttachments.AnyAsync(a => a.ExpenseRecordId == expenseId && a.Id != attachmentId, ct))
        {
            var expense = await db.ExpenseRecords.FirstAsync(e => e.Id == expenseId, ct);
            expense.HasDocument = false;
        }
        Audit(propertyId, actor, "ExpenseAttachmentDeleted", nameof(ExpenseAttachment), attachmentId.ToString());
        await db.SaveChangesAsync(ct);
        return true;
    }

    // ---------------- system admin ----------------

    public async Task<IReadOnlyList<SiteFileKindSummary>> SummaryAsync(Guid propertyId, CancellationToken ct)
    {
        var notices = await db.PaymentNotices.AsNoTracking().Where(n => n.PropertyId == propertyId && n.ReceiptPath != null).Select(n => new { n.ReceiptPath, n.CreatedAtUtc }).ToListAsync(ct);
        var payments = await db.PaymentReceiptFiles.AsNoTracking().Where(f => f.PropertyId == propertyId).Select(f => new { f.SizeBytes, f.UploadedAtUtc }).ToListAsync(ct);
        var photos = await db.TicketPhotos.AsNoTracking().Where(f => f.PropertyId == propertyId).Select(f => new { f.SizeBytes, f.UploadedAtUtc }).ToListAsync(ct);
        var docs = await db.ExpenseAttachments.AsNoTracking().Where(f => f.PropertyId == propertyId).Select(f => new { f.SizeBytes, f.UploadedAtUtc }).ToListAsync(ct);
        return
        [
            new(SiteFileKinds.NoticeReceipt, notices.Count, notices.Sum(n => Size(n.ReceiptPath!)), notices.Count == 0 ? null : notices.Min(n => n.CreatedAtUtc)),
            new(SiteFileKinds.PaymentReceipt, payments.Count, payments.Sum(p => p.SizeBytes), payments.Count == 0 ? null : payments.Min(p => p.UploadedAtUtc)),
            new(SiteFileKinds.TicketPhoto, photos.Count, photos.Sum(p => p.SizeBytes), photos.Count == 0 ? null : photos.Min(p => p.UploadedAtUtc)),
            new(SiteFileKinds.ExpenseDocument, docs.Count, docs.Sum(p => p.SizeBytes), docs.Count == 0 ? null : docs.Min(p => p.UploadedAtUtc)),
        ];
    }

    public async Task<IReadOnlyList<SiteFileItem>> ListAsync(Guid propertyId, string kind, CancellationToken ct) => kind switch
    {
        SiteFileKinds.NoticeReceipt => (await db.PaymentNotices.AsNoTracking().Where(n => n.PropertyId == propertyId && n.ReceiptPath != null)
                .OrderByDescending(n => n.CreatedAtUtc).Take(500).ToListAsync(ct))
            .Select(n => new SiteFileItem(n.Id, kind, n.ReceiptFileName ?? "dekont", n.ReceiptContentType ?? "", Size(n.ReceiptPath!), n.CreatedAtUtc,
                $"{n.TransferDate:dd.MM.yyyy} havale bildirimi")).ToList(),
        SiteFileKinds.PaymentReceipt => (await db.PaymentReceiptFiles.AsNoTracking().Where(f => f.PropertyId == propertyId)
                .OrderByDescending(f => f.UploadedAtUtc).Take(500).ToListAsync(ct))
            .Select(f => new SiteFileItem(f.Id, kind, f.OriginalFileName, f.ContentType, f.SizeBytes, f.UploadedAtUtc, "Tahsilat")).ToList(),
        SiteFileKinds.TicketPhoto => (await db.TicketPhotos.AsNoTracking().Where(f => f.PropertyId == propertyId)
                .OrderByDescending(f => f.UploadedAtUtc).Take(500).ToListAsync(ct))
            .Select(f => new SiteFileItem(f.Id, kind, "fotoğraf", f.ContentType, f.SizeBytes, f.UploadedAtUtc, "Talep")).ToList(),
        SiteFileKinds.ExpenseDocument => (await (from a in db.ExpenseAttachments.AsNoTracking()
                                                  join e in db.ExpenseRecords.AsNoTracking() on a.ExpenseRecordId equals e.Id
                                                  where a.PropertyId == propertyId
                                                  orderby a.UploadedAtUtc descending
                                                  select new { a, e.Title }).Take(500).ToListAsync(ct))
            .Select(x => new SiteFileItem(x.a.Id, kind, x.a.OriginalFileName, x.a.ContentType, x.a.SizeBytes, x.a.UploadedAtUtc, x.Title)).ToList(),
        _ => []
    };

    /// <summary>Deletes one file (<paramref name="id"/>) or every file of the kind uploaded before <paramref name="before"/>.</summary>
    public async Task<int> AdminDeleteAsync(Guid propertyId, string kind, Guid? id, DateTimeOffset? before, Guid actor, string reason, CancellationToken ct)
    {
        var count = kind switch
        {
            SiteFileKinds.NoticeReceipt => await DeleteNoticeReceiptsAsync(db.PaymentNotices.Where(n => n.PropertyId == propertyId && n.ReceiptPath != null
                && (id == null || n.Id == id) && (before == null || n.CreatedAtUtc < before)), ct),
            SiteFileKinds.PaymentReceipt => await DeletePaymentReceiptsAsync(db.PaymentReceiptFiles.Where(f => f.PropertyId == propertyId
                && (id == null || f.Id == id) && (before == null || f.UploadedAtUtc < before)), ct),
            SiteFileKinds.TicketPhoto => await DeleteTicketPhotosAsync(db.TicketPhotos.Where(f => f.PropertyId == propertyId
                && (id == null || f.Id == id) && (before == null || f.UploadedAtUtc < before)), ct),
            SiteFileKinds.ExpenseDocument => await DeleteExpenseDocumentsAsync(db.ExpenseAttachments.Where(f => f.PropertyId == propertyId
                && (id == null || f.Id == id) && (before == null || f.UploadedAtUtc < before)), ct),
            _ => throw new ArgumentException("Bilinmeyen dosya türü.")
        };
        if (count > 0)
        {
            db.AuditLogEntries.Add(new AuditLogEntry
            {
                Id = Guid.NewGuid(), PropertyId = propertyId, ActorUserId = actor, Action = $"FilesDeletedByAdmin:{kind}:{count}",
                EntityType = "SiteFile", EntityId = id?.ToString() ?? before?.ToString("yyyy-MM-dd") ?? "all", CreatedAtUtc = Now,
                DetailsJson = System.Text.Json.JsonSerializer.Serialize(new { reason = Cut(reason, 500) })
            });
            await db.SaveChangesAsync(ct);
        }
        return count;
    }

    // ---------------- retention (hourly, from the finance scheduler) ----------------

    public async Task<RetentionResult> RunRetentionAsync(CancellationToken ct)
    {
        var now = Now;
        var receipts = 0;
        var payments = 0;
        var photos = 0;
        var docs = 0;
        if (retention.ReceiptDays > 0)
        {
            var cut = now.AddDays(-retention.ReceiptDays);
            // A notice still waiting for the manager keeps its receipt.
            receipts = await DeleteNoticeReceiptsAsync(db.PaymentNotices.Where(n => n.ReceiptPath != null && n.Status != PaymentNoticeStatus.Pending && n.CreatedAtUtc < cut), ct);
            payments = await DeletePaymentReceiptsAsync(db.PaymentReceiptFiles.Where(f => f.UploadedAtUtc < cut), ct);
        }
        if (retention.TicketPhotoDays > 0)
        {
            var cut = now.AddDays(-retention.TicketPhotoDays);
            var done = db.MaintenanceTickets.Where(t => (t.Status == TicketStatus.Resolved || t.Status == TicketStatus.Closed) && t.UpdatedAtUtc < cut).Select(t => t.Id);
            photos = await DeleteTicketPhotosAsync(db.TicketPhotos.Where(p => done.Contains(p.TicketId)), ct);
        }
        if (retention.ExpenseDocumentDays > 0)
        {
            var cut = now.AddDays(-retention.ExpenseDocumentDays);
            docs = await DeleteExpenseDocumentsAsync(db.ExpenseAttachments.Where(a => a.UploadedAtUtc < cut), ct);
        }
        await db.SaveChangesAsync(ct);
        return new RetentionResult(receipts, payments, photos, docs);
    }

    // ---------------- helpers ----------------

    private async Task<int> DeleteNoticeReceiptsAsync(IQueryable<PaymentNotice> query, CancellationToken ct)
    {
        var list = await query.Take(1000).ToListAsync(ct);
        foreach (var n in list) { DeleteFile(n.ReceiptPath!); n.ReceiptPath = null; n.ReceiptContentType = null; n.ReceiptFileName = null; }
        await db.SaveChangesAsync(ct);
        return list.Count;
    }

    private async Task<int> DeletePaymentReceiptsAsync(IQueryable<PaymentReceiptFile> query, CancellationToken ct)
    {
        var list = await query.Take(1000).ToListAsync(ct);
        foreach (var f in list) DeleteFile(f.StorageRelativePath);
        db.PaymentReceiptFiles.RemoveRange(list);
        await db.SaveChangesAsync(ct);
        return list.Count;
    }

    private async Task<int> DeleteTicketPhotosAsync(IQueryable<TicketPhoto> query, CancellationToken ct)
    {
        var list = await query.Take(1000).ToListAsync(ct);
        foreach (var f in list) DeleteFile(f.StorageRelativePath);
        db.TicketPhotos.RemoveRange(list);
        await db.SaveChangesAsync(ct);
        var tickets = list.Select(p => p.TicketId).Distinct().ToList();
        foreach (var t in await db.MaintenanceTickets.Where(t => tickets.Contains(t.Id)).ToListAsync(ct))
            t.HasPhotoAttachment = await db.TicketPhotos.AnyAsync(p => p.TicketId == t.Id, ct);
        await db.SaveChangesAsync(ct);
        return list.Count;
    }

    private async Task<int> DeleteExpenseDocumentsAsync(IQueryable<ExpenseAttachment> query, CancellationToken ct)
    {
        var list = await query.Take(1000).ToListAsync(ct);
        foreach (var f in list) DeleteFile(f.StorageRelativePath);
        db.ExpenseAttachments.RemoveRange(list);
        await db.SaveChangesAsync(ct);
        var expenses = list.Select(p => p.ExpenseRecordId).Distinct().ToList();
        foreach (var e in await db.ExpenseRecords.Where(e => expenses.Contains(e.Id)).ToListAsync(ct))
            if (!await db.ExpenseAttachments.AnyAsync(a => a.ExpenseRecordId == e.Id, ct)) e.HasDocument = false;
        await db.SaveChangesAsync(ct);
        return list.Count;
    }

    private void Audit(Guid propertyId, Guid actor, string action, string type, string id) => db.AuditLogEntries.Add(new AuditLogEntry
    {
        Id = Guid.NewGuid(), PropertyId = propertyId, ActorUserId = actor, Action = action, EntityType = type, EntityId = id, CreatedAtUtc = Now
    });

    private string Full(string relative) => Path.Combine(storage.RootPath, relative);
    private byte[]? Read(string relative) => File.Exists(Full(relative)) ? File.ReadAllBytes(Full(relative)) : null;
    private long Size(string relative) => File.Exists(Full(relative)) ? new FileInfo(Full(relative)).Length : 0;
    private void DeleteFile(string relative) { try { if (File.Exists(Full(relative))) File.Delete(Full(relative)); } catch (IOException) { } }
    private static string Extension(string contentType) => contentType switch { "application/pdf" => ".pdf", "image/png" => ".png", _ => ".jpg" };
    private static string Cut(string s, int n) => s.Length <= n ? s : s[..n];
}
