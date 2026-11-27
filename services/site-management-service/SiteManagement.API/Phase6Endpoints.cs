using System.Security.Claims;
using SiteManagement.Infrastructure;

namespace SiteManagement.API;

public static class Phase6Endpoints
{
    public static void MapPhase6Endpoints(this WebApplication app)
    {
        var api = app.MapGroup("/api/site-management/v1/properties/{propertyId:guid}")
            .RequireAuthorization("SiteManagement");

        // Gerçek Fiş / Fatura Upload (PDF, PNG, JPEG — max 10 MB, magic-byte + scanner doğrulamalı)
        api.MapPost("/expenses/{expenseId:guid}/attachments", async (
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

        api.MapGet("/attachments/{attachmentId:guid}", async (
            Guid propertyId,
            Guid attachmentId,
            ISiteAttachmentService attachments,
            CancellationToken ct) =>
        {
            var (found, bytes, contentType, fileName) = await attachments.DownloadExpenseAttachmentAsync(propertyId, attachmentId, ct);
            return found ? Results.File(bytes!, contentType!, fileName) : Results.NotFound();
        });

        // Sunucu Taraflı QuestPDF Rapor & Tahsilat Makbuzu
        api.MapGet("/reports/finance-summary/pdf", async (
            Guid propertyId,
            ISitePdfReportService pdf,
            CancellationToken ct) =>
        {
            var bytes = await pdf.GenerateFinanceAuditReportPdfAsync(propertyId, ct);
            return bytes is null ? Results.NotFound() : Results.File(bytes, "application/pdf", $"denetim-mizan-raporu-{propertyId:N}.pdf");
        });

        api.MapGet("/ledger/{entryId:guid}/receipt/pdf", async (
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

        // Doğrudan Düzenleme & Silme (SystemAdmin her zaman, Bina Yöneticisi 48 saat içinde — AuditLog eski/yeni JSON snapshot)
        api.MapPut("/ledger/{entryId:guid}", async (
            Guid propertyId,
            Guid entryId,
            EditLedgerEntryRequest request,
            ClaimsPrincipal user,
            ISiteManagementDirectMutationOperations mutations,
            CancellationToken ct) =>
        {
            var res = await mutations.UpdateLedgerEntryAsync(propertyId, entryId, request, GetUserId(user), user.IsInRole("SystemAdmin"), ct);
            return res.Succeeded ? Results.Ok(res) : Results.BadRequest(new { message = res.Error });
        });

        api.MapDelete("/ledger/{entryId:guid}", async (
            Guid propertyId,
            Guid entryId,
            string? reason,
            ClaimsPrincipal user,
            ISiteManagementDirectMutationOperations mutations,
            CancellationToken ct) =>
        {
            var res = await mutations.DeleteLedgerEntryAsync(propertyId, entryId, reason ?? "", GetUserId(user), user.IsInRole("SystemAdmin"), ct);
            return res.Succeeded ? Results.Ok(res) : Results.BadRequest(new { message = res.Error });
        });

        api.MapDelete("/expenses/{expenseId:guid}", async (
            Guid propertyId,
            Guid expenseId,
            string? reason,
            ClaimsPrincipal user,
            ISiteManagementDirectMutationOperations mutations,
            CancellationToken ct) =>
        {
            var res = await mutations.DeleteExpenseAsync(propertyId, expenseId, reason ?? "", GetUserId(user), user.IsInRole("SystemAdmin"), ct);
            return res.Succeeded ? Results.Ok(res) : Results.BadRequest(new { message = res.Error });
        });
    }

    private static Guid GetUserId(ClaimsPrincipal user)
    {
        var raw = user.FindFirstValue("sub");
        return Guid.TryParse(raw, out var id) ? id : Guid.Empty;
    }
}
