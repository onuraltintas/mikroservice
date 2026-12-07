using System.Security.Claims;
using SiteManagement.Application;
using SiteManagement.API.Security;
using SiteManagement.Domain;
using SiteManagement.Infrastructure;

namespace SiteManagement.API;

public static class Phase3Endpoints
{
    private const string Xlsx = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";

    public static void MapPhase3Endpoints(this WebApplication app)
    {
        var api = app.MapGroup("/api/site-management/v1/properties/{propertyId:guid}")
            .RequireAuthorization("SiteManagement");
        var readers = api.MapGroup("").RequirePropertyRoles(PropertyRoleSets.Oversight);
        var managers = api.MapGroup("").RequirePropertyRoles(PropertyRoleSets.Manager);
        var operations = api.MapGroup("").RequirePropertyRoles(PropertyRoleSets.Operations);
        var members = api.MapGroup("").RequirePropertyRoles(PropertyRoleSets.AnyMember);

        // ---- Detailed Filtering & Reports (Manager & Auditor) ----
        readers.MapGet("/reports/ledger", async (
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

        readers.MapGet("/reports/ledger/xlsx", async (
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
            var bytes = await ops.ExportLedgerXlsxAsync(propertyId, filter, ct);
            return Results.File(bytes, Xlsx, entryType == LedgerEntryType.PaymentCredit ? "tahsilatlar.xlsx" : "hesap-hareketleri.xlsx");
        });

        readers.MapGet("/reports/expenses/xlsx", async (
            Guid propertyId,
            bool? hasDocument,
            string? category,
            DateOnly? from,
            DateOnly? to,
            ISiteManagementPhase3Operations ops,
            CancellationToken ct) =>
        {
            var bytes = await ops.ExportExpensesXlsxAsync(propertyId, hasDocument, category, from, to, ct);
            return Results.File(bytes, Xlsx, "giderler.xlsx");
        });

        readers.MapGet("/reports/unit-balances", async (
            Guid propertyId,
            DateOnly? asOf,
            ISiteManagementPhase3Operations ops,
            CancellationToken ct) =>
        {
            var date = asOf ?? DateOnly.FromDateTime(DateTime.UtcNow);
            return Results.Ok(await ops.GetUnitBalancesWithAgingAsync(propertyId, date, ct));
        });

        readers.MapGet("/audit-logs", async (
            Guid propertyId,
            int? take,
            ISiteManagementPhase3Operations ops,
            CancellationToken ct) =>
            Results.Ok(await ops.GetAuditLogsAsync(propertyId, take ?? 100, ct)));

        // ---- KVKK-safe Resident Dashboard ----
        members.MapGet("/me/resident-summary", async (
            Guid propertyId,
            ClaimsPrincipal user,
            ISiteManagementPhase3Operations ops,
            CancellationToken ct) =>
        {
            var summary = await ops.GetResidentSummaryAsync(propertyId, GetUserId(user), ct);
            return summary is null ? Results.NotFound() : Results.Ok(summary);
        });

        // ---- Announcements & Maintenance Tickets ----
        members.MapGet("/announcements", async (Guid propertyId, ISiteManagementPhase3Operations ops, CancellationToken ct) =>
            Results.Ok(await ops.GetAnnouncementsAsync(propertyId, ct)));

        managers.MapPost("/announcements", async (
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

        members.MapGet("/tickets", async (
            Guid propertyId,
            bool? mineOnly,
            HttpContext http,
            ISiteManagementPhase3Operations ops,
            CancellationToken ct) =>
        {
            // A resident sees only their own requests; management and staff may filter.
            var access = PropertyAccessContext.Get(http);
            var onlyMine = mineOnly == true || !access.Has(PropertyRole.PropertyManager, PropertyRole.BoardMember, PropertyRole.Staff);
            return Results.Ok(await ops.GetTicketsAsync(propertyId, onlyMine ? access.UserId : null, ct));
        });

        members.MapPost("/tickets", async (
            Guid propertyId,
            CreateTicketRequest request,
            ClaimsPrincipal user,
            HttpContext http,
            SiteManagementDbContext db,
            ISiteManagementPhase3Operations ops,
            CancellationToken ct) =>
        {
            if (string.IsNullOrWhiteSpace(request.Title) || string.IsNullOrWhiteSpace(request.Category))
                return Results.BadRequest(new { code = "Ticket.Invalid", message = "Kategori ve başlık zorunludur." });
            if (!await PropertyAccessContext.Get(http).CanActOnUnitAsync(db, request.UnitId, ct))
                return Results.BadRequest(new { code = "Ticket.UnitNotAllowed", message = "Bu daire için talep açamazsınız." });

            var created = await ops.CreateTicketAsync(propertyId, request, GetUserId(user), ct);
            return Results.Created($"/api/site-management/v1/properties/{propertyId}/tickets", created);
        });

        operations.MapPatch("/tickets/{ticketId:guid}/status", async (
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
