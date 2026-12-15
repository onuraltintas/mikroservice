using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using SiteManagement.API.Security;
using SiteManagement.Domain;
using SiteManagement.Infrastructure;
using SiteManagement.Infrastructure.Files;

namespace SiteManagement.API;

/// <summary>15.12.2026: receipts on payments, bills shown to residents, and the admin's view of stored files.</summary>
public static class FileEndpoints
{
    public static void MapFileEndpoints(this WebApplication app)
    {
        var api = app.MapGroup("/api/site-management/v1/properties/{propertyId:guid}").RequireAuthorization("SiteManagement");
        var managers = api.MapGroup("").RequirePropertyRoles(PropertyRoleSets.Manager);
        var readers = api.MapGroup("").RequirePropertyRoles(PropertyRoleSets.Oversight);
        var members = api.MapGroup("").RequirePropertyRoles(PropertyRoleSets.AnyMember);

        // ---- A receipt the manager attaches to a payment taken by hand or by transfer ----
        managers.MapPost("/payments/{entryId:guid}/receipt-file", async (Guid propertyId, Guid entryId, IFormFile file, ClaimsPrincipal user, SiteFileOperations files, CancellationToken ct) =>
        {
            await using var ms = new MemoryStream();
            await file.CopyToAsync(ms, ct);
            var (ok, error) = await files.AttachPaymentReceiptAsync(propertyId, entryId, file.FileName, ms.ToArray(), UserId(user), ct);
            return ok ? Results.NoContent() : Results.BadRequest(new { code = "Payment.Receipt", message = error });
        }).DisableAntiforgery();
        readers.MapGet("/payments/{entryId:guid}/receipt-file", async (Guid propertyId, Guid entryId, SiteFileOperations files, CancellationToken ct) =>
            await files.PaymentReceiptAsync(propertyId, entryId, ct) is { } f ? Results.File(f.Bytes, f.ContentType, f.FileName) : Results.NotFound());

        // ---- Bills the manager shows to owners and tenants ----
        managers.MapPut("/expenses/{expenseId:guid}/share", async (Guid propertyId, Guid expenseId, ShareRequest request, ClaimsPrincipal user, SiteFileOperations files, CancellationToken ct) =>
            await files.ShareExpenseAsync(propertyId, expenseId, request.Share, UserId(user), ct) ? Results.NoContent() : Results.NotFound());
        managers.MapDelete("/expenses/{expenseId:guid}/attachments/{attachmentId:guid}", async (Guid propertyId, Guid expenseId, Guid attachmentId, ClaimsPrincipal user,
            SiteFileOperations files, CancellationToken ct) =>
            await files.DeleteExpenseDocumentAsync(propertyId, expenseId, attachmentId, UserId(user), ct) ? Results.NoContent() : Results.NotFound());
        members.MapGet("/shared-invoices", async (Guid propertyId, SiteFileOperations files, CancellationToken ct) =>
            Results.Ok(await files.SharedInvoicesAsync(propertyId, ct)));
        members.MapGet("/shared-invoices/{expenseId:guid}/files/{fileId:guid}", async (Guid propertyId, Guid expenseId, Guid fileId, SiteFileOperations files, CancellationToken ct) =>
            await files.SharedInvoiceFileAsync(propertyId, expenseId, fileId, ct) is { } f ? Results.File(f.Bytes, f.ContentType, f.FileName) : Results.NotFound());

        // ---- System admin: what each site stores, and deleting it ----
        var admin = app.MapGroup("/api/site-management/v1/admin/properties/{propertyId:guid}/files").RequireAuthorization("SiteManagementAdmin");
        admin.MapGet("", async (Guid propertyId, SiteFileOperations files, CancellationToken ct) => Results.Ok(await files.SummaryAsync(propertyId, ct)));
        admin.MapGet("/{kind}", async (Guid propertyId, string kind, SiteFileOperations files, CancellationToken ct) =>
            SiteFileKinds.All.Contains(kind) ? Results.Ok(await files.ListAsync(propertyId, kind, ct)) : Results.NotFound());
        admin.MapPost("/delete", async (Guid propertyId, FileDeleteRequest request, ClaimsPrincipal user, SiteFileOperations files, CancellationToken ct) =>
        {
            if (!SiteFileKinds.All.Contains(request.Kind)) return Results.BadRequest(new { code = "Files.Kind", message = "Dosya türü geçersiz." });
            if (request.Id is null && request.Before is null) return Results.BadRequest(new { code = "Files.Scope", message = "Bir dosya ya da bir tarih seçin." });
            if (string.IsNullOrWhiteSpace(request.Reason)) return Results.BadRequest(new { code = "Files.Reason", message = "Silme nedenini yazın." });
            var count = await files.AdminDeleteAsync(propertyId, request.Kind, request.Id, request.Before, UserId(user), request.Reason.Trim(), ct);
            return Results.Ok(new { deleted = count });
        });
    }

    private static Guid UserId(ClaimsPrincipal user) => Guid.TryParse(user.FindFirstValue("sub"), out var id) ? id : Guid.Empty;
}

public sealed record ShareRequest(bool Share);
public sealed record FileDeleteRequest(string Kind, Guid? Id, DateTimeOffset? Before, string? Reason);
