using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using SiteManagement.Application;
using SiteManagement.Application.Charges;
using SiteManagement.Domain;

namespace SiteManagement.Infrastructure.Payables;

/// <summary>16.12.2026: a bill's file: upload and read it, keep it with the payable, copy it to the expense that pays it.</summary>
public sealed partial class PayableOperations
{
    public const long MaxFileBytes = 10 * 1024 * 1024;
    private static readonly TimeSpan DraftLifetime = TimeSpan.FromDays(2);

    /// <summary>Saves the upload and reads it; the manager confirms the form, which then creates the payable with this file.</summary>
    public async Task<InvoiceScanDto> ScanAsync(Guid propertyId, string fileName, byte[] content, Guid actor, CancellationToken ct)
    {
        var file = await SaveFileAsync(propertyId, null, fileName, content, actor, ct);
        var draft = await reader.ReadAsync(content, file.ContentType, ct);

        // A known biller (by tax or subscriber number) gives the payee and category the manager chose before.
        var keys = draft.TaxNumbers.Select(t => "vkn:" + t).ToList();
        if (draft.SubscriberNo is { } sub) keys.Insert(0, "abone:" + sub);
        var vendors = await db.PayableVendors.AsNoTracking().Where(v => v.PropertyId == propertyId && keys.Contains(v.Key)).ToListAsync(ct);
        var vendor = keys.Select(k => vendors.FirstOrDefault(v => v.Key == k)).FirstOrDefault(v => v is not null);
        var tax = vendor?.Key.StartsWith("vkn:", StringComparison.Ordinal) == true ? vendor.Key[4..] : draft.TaxNumbers.FirstOrDefault();

        var uncertain = new HashSet<string>(draft.Uncertain);
        var payee = draft.PayeeName;
        if (vendor is not null) { payee = vendor.PayeeName; uncertain.Remove("payeeName"); }
        else if (payee is null && draft.TaxNumbers.Count > 0) uncertain.Add("payeeName");
        var category = vendor?.Category ?? (payee is null ? null : await CategoryOfPayeeAsync(propertyId, payee, ct));

        file.TaxNumber = tax;
        file.SubscriberNo = CutOrNull(draft.SubscriberNo, 40);
        file.InvoiceNumber = CutOrNull(draft.InvoiceNumber, 40);
        await db.SaveChangesAsync(ct);

        Guid? duplicate = null;
        if (draft.InvoiceNumber is { } number)
            duplicate = await db.PayableFiles.AsNoTracking()
                .Where(f => f.PropertyId == propertyId && f.PayableId != null && f.InvoiceNumber == number && (tax == null || f.TaxNumber == tax))
                .Where(f => db.Payables.Any(p => p.Id == f.PayableId && !p.IsCancelled))
                .Select(f => f.PayableId).FirstOrDefaultAsync(ct);

        var found = new[] { payee, draft.InvoiceNumber, draft.AmountMinorUnits?.ToString(), draft.DueDate?.ToString() }.Count(v => v is not null);
        var message = draft.Source == "none" || found == 0
            ? "Faturadan bilgi okunamadı; alanları siz doldurun. Dosya kayda eklenecek."
            : uncertain.Count > 0 ? "Sarı işaretli alanları faturayla karşılaştırın." : null;
        return new InvoiceScanDto(file.Id, file.OriginalFileName, draft.Source, payee, tax, draft.SubscriberNo, draft.InvoiceNumber, draft.InvoiceDate,
            draft.DueDate, draft.AmountMinorUnits, category, TitleOf(category, draft), uncertain.Order(StringComparer.Ordinal).ToList(), vendor is not null,
            duplicate, message);
    }

    /// <summary>Adds a file to an existing payable.</summary>
    public async Task<PayableFileDto?> AddFileAsync(Guid propertyId, Guid payableId, string fileName, byte[] content, Guid actor, CancellationToken ct)
    {
        if (!await db.Payables.AnyAsync(p => p.Id == payableId && p.PropertyId == propertyId, ct)) return null;
        var file = await SaveFileAsync(propertyId, payableId, fileName, content, actor, ct);
        await db.SaveChangesAsync(ct);
        // Already paid in part or in full: the expense gets the bill too.
        foreach (var expenseId in await LivePayments(propertyId).Where(x => x.PayableId == payableId).Select(x => x.ExpenseRecordId).ToListAsync(ct))
            await CopyFilesToExpenseAsync(propertyId, payableId, expenseId, actor, ct);
        return ToFileDto(file);
    }

    public async Task<(byte[] Bytes, string ContentType, string FileName)?> GetFileAsync(Guid propertyId, Guid fileId, CancellationToken ct)
    {
        var file = await db.PayableFiles.AsNoTracking().FirstOrDefaultAsync(f => f.Id == fileId && f.PropertyId == propertyId, ct);
        if (file is null) return null;
        var path = Path.Combine(storage.RootPath, file.StorageRelativePath);
        return File.Exists(path) ? (await File.ReadAllBytesAsync(path, ct), file.ContentType, file.OriginalFileName) : null;
    }

    private async Task<PayableFile> SaveFileAsync(Guid propertyId, Guid? payableId, string fileName, byte[] content, Guid actor, CancellationToken ct)
    {
        if (content.Length == 0 || content.Length > MaxFileBytes)
            throw new FinanceRuleException("Payable.FileSize", "Dosya 1 bayt ile 10 MB arasında olmalıdır.");
        var contentType = ContentTypeOf(content)
            ?? throw new FinanceRuleException("Payable.FileType", "Yalnız PDF, JPG, PNG ya da e-fatura XML dosyası yüklenebilir.");
        var (clean, reason) = await scanner.ScanAsync(content, fileName, ct);
        if (!clean) throw new FinanceRuleException("Payable.FileUnsafe", reason ?? "Dosya güvenlik taramasından geçemedi.");

        var id = Guid.NewGuid();
        var ext = contentType switch { "application/pdf" => ".pdf", "image/png" => ".png", "application/xml" => ".xml", _ => ".jpg" };
        var relative = Path.Combine(propertyId.ToString("N"), "payables", $"{id:N}{ext}");
        var full = Path.Combine(storage.RootPath, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        await File.WriteAllBytesAsync(full, content, ct);
        var name = Path.GetFileName(string.IsNullOrWhiteSpace(fileName) ? $"fatura{ext}" : fileName);
        var file = new PayableFile
        {
            Id = id, PropertyId = propertyId, PayableId = payableId, OriginalFileName = name.Length <= 260 ? name : name[^260..], ContentType = contentType,
            SizeBytes = content.LongLength, StorageRelativePath = relative, Sha256Hex = Convert.ToHexString(SHA256.HashData(content)).ToLowerInvariant(),
            UploadedByUserId = actor, UploadedAtUtc = Now
        };
        db.PayableFiles.Add(file);
        Audit(propertyId, actor, "PayableFileUploaded", payableId ?? id, new { file.OriginalFileName, file.ContentType, file.SizeBytes });
        return file;
    }

    /// <summary>PDF, PNG, JPEG by their first bytes; XML by its first tag.</summary>
    public static string? ContentTypeOf(byte[] b)
    {
        if (b.Length >= 5 && b[0] == 0x25 && b[1] == 0x50 && b[2] == 0x44 && b[3] == 0x46 && b[4] == 0x2D) return "application/pdf";
        if (b.Length >= 8 && b[0] == 0x89 && b[1] == 0x50 && b[2] == 0x4E && b[3] == 0x47) return "image/png";
        if (b.Length >= 3 && b[0] == 0xFF && b[1] == 0xD8 && b[2] == 0xFF) return "image/jpeg";
        var start = b.Length >= 3 && b[0] == 0xEF && b[1] == 0xBB && b[2] == 0xBF ? 3 : 0;
        while (start < b.Length && b[start] is (byte)' ' or (byte)'\r' or (byte)'\n' or (byte)'\t') start++;
        return start < b.Length && b[start] == (byte)'<' ? "application/xml" : null;
    }

    /// <summary>Uploads of the form become the payable's files; the biller is remembered by its numbers.</summary>
    private async Task AttachFilesAsync(Guid propertyId, Payable payable, IReadOnlyList<Guid>? fileIds, CancellationToken ct)
    {
        if (fileIds is not { Count: > 0 }) return;
        var files = await db.PayableFiles.Where(f => f.PropertyId == propertyId && fileIds.Contains(f.Id) && (f.PayableId == null || f.PayableId == payable.Id)).ToListAsync(ct);
        foreach (var f in files) f.PayableId = payable.Id;
        foreach (var key in files.SelectMany(f => new[] { f.SubscriberNo is { } s ? "abone:" + s : null, f.TaxNumber is { } t ? "vkn:" + t : null })
                     .OfType<string>().Distinct())
        {
            var vendor = await db.PayableVendors.FirstOrDefaultAsync(v => v.PropertyId == propertyId && v.Key == key, ct);
            if (vendor is null)
            {
                vendor = new PayableVendor { Id = Guid.NewGuid(), PropertyId = propertyId, Key = key };
                db.PayableVendors.Add(vendor);
            }
            vendor.PayeeName = payable.PayeeName;
            vendor.Category = payable.Category;
            vendor.UpdatedAtUtc = Now;
        }
        if (payable.InvoiceNumber is null && files.Select(f => f.InvoiceNumber).FirstOrDefault(n => n is not null) is { } number) payable.InvoiceNumber = number;
    }

    /// <summary>The bill's PDF and photos go to the expense that pays it (once per file); XML stays with the payable.</summary>
    private async Task CopyFilesToExpenseAsync(Guid propertyId, Guid payableId, Guid expenseId, Guid actor, CancellationToken ct)
    {
        var files = await db.PayableFiles.AsNoTracking().Where(f => f.PropertyId == propertyId && f.PayableId == payableId && f.ContentType != "application/xml")
            .OrderBy(f => f.UploadedAtUtc).ToListAsync(ct);
        if (files.Count == 0) return;
        var have = await db.ExpenseAttachments.AsNoTracking().Where(a => a.ExpenseRecordId == expenseId).Select(a => a.Sha256Hex).ToListAsync(ct);
        foreach (var file in files.Where(f => !have.Contains(f.Sha256Hex)))
        {
            var path = Path.Combine(storage.RootPath, file.StorageRelativePath);
            if (!File.Exists(path)) continue;
            var result = await attachments.UploadExpenseAttachmentAsync(propertyId, expenseId, file.OriginalFileName, await File.ReadAllBytesAsync(path, ct), actor, ct);
            if (!result.Succeeded) logger.LogWarning("A bill file could not be copied to its expense: {Error}", result.Error);
        }
    }

    /// <summary>Uploads never confirmed into a payable are removed after two days (night run).</summary>
    public async Task<int> RemoveStaleDraftsAsync(CancellationToken ct)
    {
        var before = Now - DraftLifetime;
        var stale = await db.PayableFiles.Where(f => f.PayableId == null && f.UploadedAtUtc < before).Take(500).ToListAsync(ct);
        foreach (var f in stale)
        {
            try { File.Delete(Path.Combine(storage.RootPath, f.StorageRelativePath)); } catch (IOException) { /* gone already */ }
            db.PayableFiles.Remove(f);
        }
        if (stale.Count > 0) await db.SaveChangesAsync(ct);
        return stale.Count;
    }

    /// <summary>The category of earlier expenses or bills of the same payee.</summary>
    private async Task<string?> CategoryOfPayeeAsync(Guid propertyId, string payee, CancellationToken ct)
    {
        var recent = await db.ExpenseRecords.AsNoTracking().Where(e => e.PropertyId == propertyId && e.VendorName != null)
            .OrderByDescending(e => e.ExpenseDate).Take(400).Select(e => new { e.VendorName, e.Title, e.Category }).ToListAsync(ct);
        return recent.FirstOrDefault(e => SamePayee(payee, $"{e.VendorName} {e.Title}") || SamePayee(e.VendorName!, payee))?.Category;
    }

    private static string? TitleOf(string? category, InvoiceDraft draft)
    {
        var month = (draft.InvoiceDate ?? draft.DueDate) is { } d ? $"{Months[d.Month - 1]} {d.Year}" : null;
        var head = category is null ? "Fatura" : $"{category} faturası";
        return CutOrNull(month is null ? head : $"{head} ({month})", 180);
    }

    private static string? CutOrNull(string? value, int max) => value is null ? null : value.Length <= max ? value : value[..max];

    private static PayableFileDto ToFileDto(PayableFile f) => new(f.Id, f.OriginalFileName, f.ContentType, f.SizeBytes, f.UploadedAtUtc);
}
