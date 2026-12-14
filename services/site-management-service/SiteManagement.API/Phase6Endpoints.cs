using Microsoft.EntityFrameworkCore;
using System.Security.Claims;
using SiteManagement.API.Security;
using SiteManagement.Infrastructure;

namespace SiteManagement.API;

public static class Phase6Endpoints
{
    public static void MapPhase6Endpoints(this WebApplication app)
    {
        var api = app.MapGroup("/api/site-management/v1/properties/{propertyId:guid}")
            .RequireAuthorization("SiteManagement");
        var readers = api.MapGroup("").RequirePropertyRoles(PropertyRoleSets.Oversight);
        var managers = api.MapGroup("").RequirePropertyRoles(PropertyRoleSets.Manager);

        // Gerçek Fiş / Fatura Upload (PDF, PNG, JPEG — max 10 MB, magic-byte + scanner doğrulamalı)
        managers.MapPost("/expenses/{expenseId:guid}/attachments", async (
            Guid propertyId,
            Guid expenseId,
            IFormFile file,
            ClaimsPrincipal user,
            ISiteAttachmentService attachments,
            CancellationToken ct) =>
        {
            if (file.Length == 0 || file.Length > LocalSiteAttachmentService.MaxFileSizeBytes)
                return Results.BadRequest(new { code = "Attachment.InvalidSize", message = "Dosya 1 byte ile 10 MB arasında olmalıdır." });

            await using var ms = new MemoryStream();
            await file.CopyToAsync(ms, ct);
            var res = await attachments.UploadExpenseAttachmentAsync(propertyId, expenseId, file.FileName, ms.ToArray(), GetUserId(user), ct);
            return res.Succeeded
                ? Results.Created($"/api/site-management/v1/properties/{propertyId}/attachments/{res.AttachmentId}", res)
                : Results.BadRequest(new { code = "Attachment.Rejected", message = res.Error });
        }).DisableAntiforgery();

        // 15.12.2026 (mobile): an expense's documents, to open them from the list.
        readers.MapGet("/expenses/{expenseId:guid}/attachments", async (Guid propertyId, Guid expenseId, SiteManagementDbContext db, CancellationToken ct) =>
            Results.Ok(await db.ExpenseAttachments.AsNoTracking().Where(a => a.PropertyId == propertyId && a.ExpenseRecordId == expenseId)
                .OrderBy(a => a.UploadedAtUtc)
                .Select(a => new { a.Id, FileName = a.OriginalFileName, a.ContentType, a.SizeBytes, a.UploadedAtUtc }).ToListAsync(ct)));

        readers.MapGet("/attachments/{attachmentId:guid}", async (
            Guid propertyId,
            Guid attachmentId,
            ISiteAttachmentService attachments,
            CancellationToken ct) =>
        {
            var (found, bytes, contentType, fileName) = await attachments.DownloadExpenseAttachmentAsync(propertyId, attachmentId, ct);
            return found ? Results.File(bytes!, contentType!, fileName) : Results.NotFound();
        });

        // Sunucu Taraflı QuestPDF Rapor & Tahsilat Makbuzu
        // Plan section 6: the old summary PDF is the new audit report for this year (ReportEndpoints has the period version).
        readers.MapGet("/reports/finance-summary/pdf", async (
            Guid propertyId,
            TimeProvider time,
            SiteManagement.Infrastructure.Reports.ReportOperations ops,
            CancellationToken ct) =>
        {
            var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(time.GetUtcNow(), TimeZoneInfo.FindSystemTimeZoneById("Europe/Istanbul")).DateTime);
            var bytes = SiteManagement.Infrastructure.Reports.AuditReportPdf.Build(await ops.AuditPackAsync(propertyId, new DateOnly(today.Year, 1, 1), today, ct));
            return Results.File(bytes, "application/pdf", $"denetim-raporu-{today.Year}.pdf");
        });

        readers.MapGet("/ledger/{entryId:guid}/receipt/pdf", async (
            Guid propertyId,
            Guid entryId,
            ISitePdfReportService pdf,
            CancellationToken ct) =>
        {
            var bytes = await pdf.GeneratePaymentReceiptPdfAsync(propertyId, entryId, ct);
            return bytes is null ? Results.NotFound() : Results.File(bytes, "application/pdf", $"tahsilat-makbuzu-{entryId:N}.pdf");
        });

        // KVKK Unutulma Hakkı (Internal / SystemAdmin)
        app.MapPost("/api/site-management/v1/admin/privacy/anonymize/{identityUserId:guid}", async (
            Guid identityUserId,
            ISiteManagementAccountErasureService erasure,
            CancellationToken ct) =>
            Results.Ok(await erasure.AnonymizeUserAsync(identityUserId, ct)))
            .RequireAuthorization("SiteManagementAdmin");
        // Review: the ledger is immutable. Direct edit/delete endpoints were removed; corrections are reversals.
    }

    private static Guid GetUserId(ClaimsPrincipal user)
    {
        var raw = user.FindFirstValue("sub");
        return Guid.TryParse(raw, out var id) ? id : Guid.Empty;
    }
}
