using System.Buffers.Binary;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using SiteManagement.Domain;

namespace SiteManagement.Infrastructure;

public interface ISiteAttachmentScanner
{
    Task<(bool IsClean, string? Reason)> ScanAsync(byte[] content, string fileName, CancellationToken ct);
}

public sealed class DevelopmentSiteAttachmentScanner : ISiteAttachmentScanner
{
    public Task<(bool IsClean, string? Reason)> ScanAsync(byte[] content, string fileName, CancellationToken ct) =>
        Task.FromResult((true, (string?)null));
}

/// <summary>Outside Development no file is accepted until a real virus scanner (ClamAV) is configured.</summary>
public sealed class UnavailableSiteAttachmentScanner : ISiteAttachmentScanner
{
    public Task<(bool IsClean, string? Reason)> ScanAsync(byte[] content, string fileName, CancellationToken ct) =>
        Task.FromResult((false, (string?)"Dosya yükleme şu anda kapalı: virüs taraması yapılandırılmadı."));
}

/// <summary>
/// 15.12.2026: files are checked by the shared ClamAV daemon (clamd INSTREAM over TCP) before they are stored; when the
/// scanner cannot be reached the file is refused with a message, never stored unchecked.
/// </summary>
public sealed class ClamAvSiteAttachmentScanner(string host, int port, TimeSpan timeout) : ISiteAttachmentScanner
{
    public async Task<(bool IsClean, string? Reason)> ScanAsync(byte[] content, string fileName, CancellationToken ct)
    {
        try
        {
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
            limit.CancelAfter(timeout);
            using var client = new TcpClient();
            await client.ConnectAsync(host, port, limit.Token);
            await using var network = client.GetStream();
            await network.WriteAsync("zINSTREAM\0"u8.ToArray(), limit.Token);
            var length = new byte[sizeof(int)];
            for (var offset = 0; offset < content.Length; offset += 64 * 1024)
            {
                var size = Math.Min(64 * 1024, content.Length - offset);
                BinaryPrimitives.WriteInt32BigEndian(length, size);
                await network.WriteAsync(length, limit.Token);
                await network.WriteAsync(content.AsMemory(offset, size), limit.Token);
            }
            await network.WriteAsync(new byte[sizeof(int)], limit.Token);
            await network.FlushAsync(limit.Token);
            var response = new List<byte>(128);
            var one = new byte[1];
            while (response.Count < 4096 && await network.ReadAsync(one, limit.Token) == 1 && one[0] is not ((byte)'\n' or 0)) response.Add(one[0]);
            var text = Encoding.UTF8.GetString(response.ToArray()).Trim();
            if (text.EndsWith("OK", StringComparison.OrdinalIgnoreCase)) return (true, null);
            if (text.Contains("FOUND", StringComparison.OrdinalIgnoreCase)) return (false, "Dosyada zararlı içerik bulundu; yüklenmedi.");
            return (false, "Dosya taranamadı; biraz sonra yeniden deneyin.");
        }
        catch (Exception ex) when (ex is SocketException or IOException or OperationCanceledException && !ct.IsCancellationRequested)
        {
            return (false, "Dosya taranamadı; biraz sonra yeniden deneyin.");
        }
    }
}

public sealed record AttachmentUploadResult(bool Succeeded, string? Error, Guid? AttachmentId, string? FileName, long SizeBytes);

public interface ISiteAttachmentService
{
    Task<AttachmentUploadResult> UploadExpenseAttachmentAsync(
        Guid propertyId, Guid expenseId, string fileName, byte[] content, Guid actorUserId, CancellationToken ct);
    Task<(bool Found, byte[]? Bytes, string? ContentType, string? FileName)> DownloadExpenseAttachmentAsync(
        Guid propertyId, Guid attachmentId, CancellationToken ct);
    /// <summary>15.12.2026: a photo on a request; JPEG or PNG, at most <see cref="LocalSiteAttachmentService.MaxTicketPhotos"/> per request.</summary>
    Task<AttachmentUploadResult> UploadTicketPhotoAsync(Guid propertyId, Guid ticketId, string fileName, byte[] content, Guid actorUserId, CancellationToken ct);
    Task<(bool Found, byte[]? Bytes, string? ContentType)> DownloadTicketPhotoAsync(Guid propertyId, Guid ticketId, Guid photoId, CancellationToken ct);
}

public sealed class LocalSiteAttachmentService(
    SiteManagementDbContext db,
    ISiteAttachmentScanner scanner,
    TimeProvider timeProvider,
    string storageRootPath) : ISiteAttachmentService
{
    public const long MaxFileSizeBytes = 10 * 1024 * 1024; // 10 MiB
    public const int MaxTicketPhotos = 4;

    public static (bool Valid, string? ContentType, string? Error) ValidateMagicBytes(byte[] content, string fileName)
    {
        if (content.Length == 0) return (false, null, "Dosya boş olamaz.");
        if (content.Length > MaxFileSizeBytes) return (false, null, "Dosya boyutu en fazla 10 MB olabilir.");

        // PDF: %PDF-
        if (content.Length >= 5 && content[0] == 0x25 && content[1] == 0x50 && content[2] == 0x44 && content[3] == 0x46 && content[4] == 0x2D)
            return (true, "application/pdf", null);

        // PNG: 89 50 4E 47 0D 0A 1A 0A
        if (content.Length >= 8 && content[0] == 0x89 && content[1] == 0x50 && content[2] == 0x4E && content[3] == 0x47)
            return (true, "image/png", null);

        // JPEG: FF D8 FF
        if (content.Length >= 3 && content[0] == 0xFF && content[1] == 0xD8 && content[2] == 0xFF)
            return (true, "image/jpeg", null);

        return (false, null, $"Desteklenmeyen dosya imzası ({fileName}). Yalnızca geçerli PDF, PNG veya JPEG yüklenebilir.");
    }

    public async Task<AttachmentUploadResult> UploadExpenseAttachmentAsync(
        Guid propertyId, Guid expenseId, string fileName, byte[] content, Guid actorUserId, CancellationToken ct)
    {
        var (valid, contentType, err) = ValidateMagicBytes(content, fileName);
        if (!valid) return new AttachmentUploadResult(false, err, null, null, 0);

        var expense = await db.ExpenseRecords.FirstOrDefaultAsync(x => x.Id == expenseId && x.PropertyId == propertyId, ct);
        if (expense is null) return new AttachmentUploadResult(false, "Harcama kaydı bulunamadı.", null, null, 0);

        var (clean, scanReason) = await scanner.ScanAsync(content, fileName, ct);
        if (!clean) return new AttachmentUploadResult(false, scanReason ?? "Dosya güvenlik taramasından geçemedi.", null, null, 0);

        var id = Guid.NewGuid();
        var ext = contentType switch
        {
            "application/pdf" => ".pdf",
            "image/png" => ".png",
            _ => ".jpg"
        };
        var relPath = Path.Combine(propertyId.ToString("N"), "expenses", $"{id:N}{ext}");
        var fullPath = Path.Combine(storageRootPath, relPath);
        Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);
        await File.WriteAllBytesAsync(fullPath, content, ct);

        var sha256 = Convert.ToHexString(SHA256.HashData(content)).ToLowerInvariant();
        var now = timeProvider.GetUtcNow();

        var entity = new ExpenseAttachment
        {
            Id = id,
            PropertyId = propertyId,
            ExpenseRecordId = expense.Id,
            OriginalFileName = Path.GetFileName(fileName),
            ContentType = contentType!,
            SizeBytes = content.LongLength,
            StorageRelativePath = relPath,
            Sha256Hex = sha256,
            UploadedByUserId = actorUserId,
            UploadedAtUtc = now
        };
        db.ExpenseAttachments.Add(entity);

        expense.HasDocument = true;
        expense.NoDocumentReason = null;

        db.AuditLogEntries.Add(new AuditLogEntry
        {
            Id = Guid.NewGuid(),
            PropertyId = propertyId,
            ActorUserId = actorUserId,
            Action = "ExpenseAttachmentUploaded",
            EntityType = nameof(ExpenseAttachment),
            EntityId = entity.Id.ToString(),
            CreatedAtUtc = now
        });

        await db.SaveChangesAsync(ct);
        return new AttachmentUploadResult(true, null, entity.Id, entity.OriginalFileName, entity.SizeBytes);
    }

    public async Task<AttachmentUploadResult> UploadTicketPhotoAsync(Guid propertyId, Guid ticketId, string fileName, byte[] content, Guid actorUserId, CancellationToken ct)
    {
        var (valid, contentType, err) = ValidateMagicBytes(content, fileName);
        if (!valid) return new AttachmentUploadResult(false, err, null, null, 0);
        if (contentType == "application/pdf") return new AttachmentUploadResult(false, "Talebe yalnızca fotoğraf (JPEG ya da PNG) eklenir.", null, null, 0);
        if (!await db.MaintenanceTickets.AnyAsync(x => x.Id == ticketId && x.PropertyId == propertyId, ct))
            return new AttachmentUploadResult(false, "Talep bulunamadı.", null, null, 0);
        if (await db.TicketPhotos.CountAsync(x => x.TicketId == ticketId, ct) >= MaxTicketPhotos)
            return new AttachmentUploadResult(false, $"Bir talebe en çok {MaxTicketPhotos} fotoğraf eklenir.", null, null, 0);
        var (clean, scanReason) = await scanner.ScanAsync(content, fileName, ct);
        if (!clean) return new AttachmentUploadResult(false, scanReason ?? "Dosya güvenlik taramasından geçemedi.", null, null, 0);

        var id = Guid.NewGuid();
        var relPath = Path.Combine(propertyId.ToString("N"), "tickets", $"{id:N}{(contentType == "image/png" ? ".png" : ".jpg")}");
        var fullPath = Path.Combine(storageRootPath, relPath);
        Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);
        await File.WriteAllBytesAsync(fullPath, content, ct);
        var now = timeProvider.GetUtcNow();
        db.TicketPhotos.Add(new TicketPhoto
        {
            Id = id, PropertyId = propertyId, TicketId = ticketId, ContentType = contentType!, SizeBytes = content.LongLength, StorageRelativePath = relPath,
            Sha256Hex = Convert.ToHexString(SHA256.HashData(content)).ToLowerInvariant(), UploadedByUserId = actorUserId, UploadedAtUtc = now
        });
        var ticket = await db.MaintenanceTickets.FirstAsync(x => x.Id == ticketId, ct);
        ticket.HasPhotoAttachment = true;
        await db.SaveChangesAsync(ct);
        return new AttachmentUploadResult(true, null, id, Path.GetFileName(fileName), content.LongLength);
    }

    public async Task<(bool Found, byte[]? Bytes, string? ContentType)> DownloadTicketPhotoAsync(Guid propertyId, Guid ticketId, Guid photoId, CancellationToken ct)
    {
        var photo = await db.TicketPhotos.AsNoTracking().FirstOrDefaultAsync(x => x.Id == photoId && x.TicketId == ticketId && x.PropertyId == propertyId, ct);
        if (photo is null) return (false, null, null);
        var fullPath = Path.Combine(storageRootPath, photo.StorageRelativePath);
        return File.Exists(fullPath) ? (true, await File.ReadAllBytesAsync(fullPath, ct), photo.ContentType) : (false, null, null);
    }

    public async Task<(bool Found, byte[]? Bytes, string? ContentType, string? FileName)> DownloadExpenseAttachmentAsync(
        Guid propertyId, Guid attachmentId, CancellationToken ct)
    {
        var att = await db.ExpenseAttachments.AsNoTracking()
            .FirstOrDefaultAsync(x => x.Id == attachmentId && x.PropertyId == propertyId, ct);
        if (att is null) return (false, null, null, null);

        var fullPath = Path.Combine(storageRootPath, att.StorageRelativePath);
        if (!File.Exists(fullPath)) return (false, null, null, null);

        var bytes = await File.ReadAllBytesAsync(fullPath, ct);
        return (true, bytes, att.ContentType, att.OriginalFileName);
    }
}
