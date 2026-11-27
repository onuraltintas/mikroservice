using System.Security.Claims;
using SiteManagement.Application;
using SiteManagement.API.Security;
using SiteManagement.Domain;
using SiteManagement.Infrastructure;

namespace SiteManagement.API;

public static class Phase5Endpoints
{
    public static void MapPhase5Endpoints(this WebApplication app)
    {
        var api = app.MapGroup("/api/site-management/v1/properties/{propertyId:guid}")
            .RequireAuthorization("SiteManagement");
        var managers = api.MapGroup("").RequirePropertyRoles(PropertyRoleSets.Manager);
        var operations = api.MapGroup("").RequirePropertyRoles(PropertyRoleSets.Operations);
        var members = api.MapGroup("").RequirePropertyRoles(PropertyRoleSets.AnyMember);
        var scheduleReaders = api.MapGroup("").RequirePropertyRoles(PropertyRole.PropertyManager, PropertyRole.BoardMember, PropertyRole.Staff);

        // Sayaç / Pay Ölçer (%30 Sabit + %70 Tüketim)
        managers.MapPost("/meters/distribute", async (
            Guid propertyId,
            DistributeMeterBillRequest request,
            ClaimsPrincipal user,
            ISiteManagementPhase5Operations ops,
            CancellationToken ct) =>
            Results.Ok(await ops.DistributeMeterBillAsync(propertyId, request, GetUserId(user), ct)));

        // QR Ziyaretçi Ön Onayı & Güvenlik Check-in
        members.MapPost("/visitors/passes", async (
            Guid propertyId,
            CreateVisitorPassRequest request,
            ClaimsPrincipal user,
            HttpContext http,
            SiteManagementDbContext db,
            ISiteManagementPhase5Operations ops,
            CancellationToken ct) =>
        {
            if (!await PropertyAccessContext.Get(http).CanActOnUnitAsync(db, request.UnitId, ct))
                return Results.BadRequest(new { code = "Visitor.UnitNotAllowed", message = "Bu daire için ziyaretçi daveti oluşturamazsınız." });
            return Results.Created($"/api/site-management/v1/properties/{propertyId}/visitors/passes",
                await ops.CreateVisitorPassAsync(propertyId, request, GetUserId(user), ct));
        });

        operations.MapPost("/visitors/check-in", async (
            Guid propertyId,
            QrCheckInPayload payload,
            ClaimsPrincipal user,
            ISiteManagementPhase5Operations ops,
            CancellationToken ct) =>
        {
            var (ok, message, pass) = await ops.CheckInVisitorByQrAsync(propertyId, payload.QrToken, GetUserId(user), ct);
            return ok ? Results.Ok(new { message, pass }) : Results.BadRequest(new { message });
        });

        // Kargo Takibi
        operations.MapPost("/parcels", async (Guid propertyId, CreateParcelRequest request, ISiteManagementPhase5Operations ops, CancellationToken ct) =>
            Results.Created($"/api/site-management/v1/properties/{propertyId}/parcels", await ops.RegisterParcelAsync(propertyId, request, ct)));

        operations.MapPost("/parcels/{parcelId:guid}/deliver", async (Guid propertyId, Guid parcelId, ISiteManagementPhase5Operations ops, CancellationToken ct) =>
        {
            var updated = await ops.DeliverParcelAsync(propertyId, parcelId, ct);
            return updated is null ? Results.NotFound() : Results.Ok(updated);
        });

        // Sosyal Tesis Rezervasyonu
        managers.MapPost("/facilities", async (Guid propertyId, CreateFacilityRequest request, ISiteManagementPhase5Operations ops, CancellationToken ct) =>
            Results.Created($"/api/site-management/v1/properties/{propertyId}/facilities", await ops.CreateFacilityAsync(propertyId, request, ct)));

        members.MapPost("/facilities/reservations", async (
            Guid propertyId,
            CreateReservationRequest request,
            ClaimsPrincipal user,
            HttpContext http,
            SiteManagementDbContext db,
            ISiteManagementPhase5Operations ops,
            CancellationToken ct) =>
        {
            if (!await PropertyAccessContext.Get(http).CanActOnUnitAsync(db, request.UnitId, ct))
                return Results.BadRequest(new { code = "Reservation.UnitNotAllowed", message = "Bu daire adına rezervasyon yapamazsınız." });
            var (ok, conflict, reservation) = await ops.ReserveFacilityAsync(propertyId, request, GetUserId(user), ct);
            return ok ? Results.Created($"/api/site-management/v1/properties/{propertyId}/facilities/reservations", reservation)
                : Results.Conflict(new { message = conflict });
        });

        // Periyodik Bakım Takvimi
        scheduleReaders.MapGet("/maintenance/schedules", async (Guid propertyId, DateOnly? asOf, ISiteManagementPhase5Operations ops, CancellationToken ct) =>
            Results.Ok(await ops.GetMaintenanceSchedulesAsync(propertyId, asOf ?? DateOnly.FromDateTime(DateTime.UtcNow), ct)));

        operations.MapPost("/maintenance/schedules", async (Guid propertyId, CreateMaintenanceScheduleRequest request, ISiteManagementPhase5Operations ops, CancellationToken ct) =>
            Results.Created($"/api/site-management/v1/properties/{propertyId}/maintenance/schedules", await ops.CreateMaintenanceScheduleAsync(propertyId, request, ct)));

        operations.MapPost("/maintenance/schedules/{scheduleId:guid}/complete", async (
            Guid propertyId,
            Guid scheduleId,
            CompleteMaintenancePayload payload,
            ClaimsPrincipal user,
            ISiteManagementPhase5Operations ops,
            CancellationToken ct) =>
        {
            var updated = await ops.CompleteMaintenanceAsync(
                propertyId, scheduleId, payload.CompletedDate ?? DateOnly.FromDateTime(DateTime.UtcNow), GetUserId(user), ct);
            return updated is null ? Results.NotFound() : Results.Ok(updated);
        });
    }

    private static Guid GetUserId(ClaimsPrincipal user)
    {
        var raw = user.FindFirstValue("sub");
        return Guid.TryParse(raw, out var id) ? id : Guid.Empty;
    }

    public sealed record QrCheckInPayload(string QrToken);
    public sealed record CompleteMaintenancePayload(DateOnly? CompletedDate);
}
