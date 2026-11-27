using System.Security.Claims;
using SiteManagement.Application;
using SiteManagement.Domain;
using SiteManagement.Infrastructure;

namespace SiteManagement.API;

public static class Phase3Endpoints
{
    public static void MapPhase3Endpoints(this WebApplication app)
    {
        var api = app.MapGroup("/api/site-management/v1/properties/{propertyId:guid}")
            .RequireAuthorization("SiteManagement");

        // ---- Detailed Filtering & Reports (Manager & Auditor) ----
        api.MapGet("/reports/ledger", async (
            Guid propertyId,
            DateOnly? from,
            DateOnly? to,
            LedgerEntryType? entryType,
            Guid? blockId,
            Guid? unitId,
            PaymentMethod? paymentMethod,
            long? minMinor,
            long? maxMinor,
            string? q,
            ISiteManagementPhase3Operations ops,
            CancellationToken ct) =>
        {
            var filter = new LedgerFilterQuery(from, to, entryType, blockId, unitId, paymentMethod, minMinor, maxMinor, q);
            return Results.Ok(await ops.QueryLedgerAsync(propertyId, filter, ct));
        });

        api.MapGet("/reports/ledger/export-csv", async (
            Guid propertyId,
            DateOnly? from,
            DateOnly? to,
            LedgerEntryType? entryType,
            Guid? blockId,
            Guid? unitId,
            PaymentMethod? paymentMethod,
            string? q,
            ISiteManagementPhase3Operations ops,
            CancellationToken ct) =>
        {
            var filter = new LedgerFilterQuery(from, to, entryType, blockId, unitId, paymentMethod, null, null, q);
            var bytes = await ops.ExportLedgerCsvAsync(propertyId, filter, ct);
            return Results.File(bytes, "text/csv; charset=utf-8", $"hesap-hareketleri-{propertyId:N}.csv");
        });

        api.MapGet("/reports/expenses/export-csv", async (
            Guid propertyId,
            bool? hasDocument,
            string? category,
            DateOnly? from,
            DateOnly? to,
            ISiteManagementPhase3Operations ops,
            CancellationToken ct) =>
        {
            var bytes = await ops.ExportExpensesCsvAsync(propertyId, hasDocument, category, from, to, ct);
            return Results.File(bytes, "text/csv; charset=utf-8", $"harcama-raporu-{propertyId:N}.csv");
        });

        api.MapGet("/reports/unit-balances", async (
            Guid propertyId,
            DateOnly? asOf,
            ISiteManagementPhase3Operations ops,
            CancellationToken ct) =>
        {
            var date = asOf ?? DateOnly.FromDateTime(DateTime.UtcNow);
            return Results.Ok(await ops.GetUnitBalancesWithAgingAsync(propertyId, date, ct));
        });

        api.MapGet("/audit-logs", async (
            Guid propertyId,
            int? take,
            ISiteManagementPhase3Operations ops,
            CancellationToken ct) =>
            Results.Ok(await ops.GetAuditLogsAsync(propertyId, take ?? 100, ct)));

        // ---- KVKK-safe Resident Dashboard ----
        api.MapGet("/me/resident-summary", async (
            Guid propertyId,
            ClaimsPrincipal user,
            ISiteManagementPhase3Operations ops,
            CancellationToken ct) =>
        {
            var summary = await ops.GetResidentSummaryAsync(propertyId, GetUserId(user), ct);
            return summary is null ? Results.NotFound() : Results.Ok(summary);
        });

        // ---- Announcements & Maintenance Tickets ----
        api.MapGet("/announcements", async (Guid propertyId, ISiteManagementPhase3Operations ops, CancellationToken ct) =>
            Results.Ok(await ops.GetAnnouncementsAsync(propertyId, ct)));

        api.MapPost("/announcements", async (
            Guid propertyId,
            CreateAnnouncementRequest request,
            ClaimsPrincipal user,
            ISiteManagementPhase3Operations ops,
            CancellationToken ct) =>
        {
            if (string.IsNullOrWhiteSpace(request.Title) || string.IsNullOrWhiteSpace(request.Content))
                return Results.BadRequest(new { code = "Announcement.Invalid", message = "Başlık ve içerik zorunludur." });

            var created = await ops.CreateAnnouncementAsync(propertyId, request, GetUserId(user), ct);
            return Results.Created($"/api/site-management/v1/properties/{propertyId}/announcements", created);
        });

        api.MapGet("/tickets", async (
            Guid propertyId,
            bool? mineOnly,
            ClaimsPrincipal user,
            ISiteManagementPhase3Operations ops,
            CancellationToken ct) =>
            Results.Ok(await ops.GetTicketsAsync(propertyId, mineOnly == true ? GetUserId(user) : null, ct)));

        api.MapPost("/tickets", async (
            Guid propertyId,
            CreateTicketRequest request,
            ClaimsPrincipal user,
            ISiteManagementPhase3Operations ops,
            CancellationToken ct) =>
        {
            if (string.IsNullOrWhiteSpace(request.Title) || string.IsNullOrWhiteSpace(request.Category))
                return Results.BadRequest(new { code = "Ticket.Invalid", message = "Kategori ve başlık zorunludur." });

            var created = await ops.CreateTicketAsync(propertyId, request, GetUserId(user), ct);
            return Results.Created($"/api/site-management/v1/properties/{propertyId}/tickets", created);
        });

        api.MapPatch("/tickets/{ticketId:guid}/status", async (
            Guid propertyId,
            Guid ticketId,
            UpdateTicketStatusRequest request,
            ClaimsPrincipal user,
            ISiteManagementPhase3Operations ops,
            CancellationToken ct) =>
        {
            var updated = await ops.UpdateTicketStatusAsync(propertyId, ticketId, request, GetUserId(user), ct);
            return updated is null ? Results.NotFound() : Results.Ok(updated);
        });
    }

    private static Guid GetUserId(ClaimsPrincipal user)
    {
        var raw = user.FindFirstValue("sub");
        return Guid.TryParse(raw, out var id) ? id : Guid.Empty;
    }
}
