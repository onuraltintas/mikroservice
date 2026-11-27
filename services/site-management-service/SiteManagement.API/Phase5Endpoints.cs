using System.Security.Claims;
using SiteManagement.Application;
using SiteManagement.Infrastructure;

namespace SiteManagement.API;

public static class Phase5Endpoints
{
    public static void MapPhase5Endpoints(this WebApplication app)
    {
        var api = app.MapGroup("/api/site-management/v1/properties/{propertyId:guid}")
            .RequireAuthorization("SiteManagement");

        // Sayaç / Pay Ölçer (%30 Sabit + %70 Tüketim)
        api.MapPost("/meters/distribute", async (
            Guid propertyId,
            DistributeMeterBillRequest request,
            ClaimsPrincipal user,
            ISiteManagementPhase5Operations ops,
            CancellationToken ct) =>
            Results.Ok(await ops.DistributeMeterBillAsync(propertyId, request, GetUserId(user), ct)));

        // QR Ziyaretçi Ön Onayı & Güvenlik Check-in
        api.MapPost("/visitors/passes", async (
            Guid propertyId,
            CreateVisitorPassRequest request,
            ClaimsPrincipal user,
            ISiteManagementPhase5Operations ops,
            CancellationToken ct) =>
            Results.Created($"/api/site-management/v1/properties/{propertyId}/visitors/passes",
                await ops.CreateVisitorPassAsync(propertyId, request, GetUserId(user), ct)));

        api.MapPost("/visitors/check-in", async (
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
        api.MapPost("/parcels", async (Guid propertyId, CreateParcelRequest request, ISiteManagementPhase5Operations ops, CancellationToken ct) =>
            Results.Created($"/api/site-management/v1/properties/{propertyId}/parcels", await ops.RegisterParcelAsync(propertyId, request, ct)));

        api.MapPost("/parcels/{parcelId:guid}/deliver", async (Guid propertyId, Guid parcelId, ISiteManagementPhase5Operations ops, CancellationToken ct) =>
        {
            var updated = await ops.DeliverParcelAsync(propertyId, parcelId, ct);
            return updated is null ? Results.NotFound() : Results.Ok(updated);
        });

        // Sosyal Tesis Rezervasyonu
        api.MapPost("/facilities", async (Guid propertyId, CreateFacilityRequest request, ISiteManagementPhase5Operations ops, CancellationToken ct) =>
            Results.Created($"/api/site-management/v1/properties/{propertyId}/facilities", await ops.CreateFacilityAsync(propertyId, request, ct)));

        api.MapPost("/facilities/reservations", async (
            Guid propertyId,
            CreateReservationRequest request,
            ClaimsPrincipal user,
            ISiteManagementPhase5Operations ops,
            CancellationToken ct) =>
        {
            var (ok, conflict, reservation) = await ops.ReserveFacilityAsync(propertyId, request, GetUserId(user), ct);
            return ok ? Results.Created($"/api/site-management/v1/properties/{propertyId}/facilities/reservations", reservation)
                : Results.Conflict(new { message = conflict });
        });

        // Periyodik Bakım Takvimi
        api.MapGet("/maintenance/schedules", async (Guid propertyId, DateOnly? asOf, ISiteManagementPhase5Operations ops, CancellationToken ct) =>
            Results.Ok(await ops.GetMaintenanceSchedulesAsync(propertyId, asOf ?? DateOnly.FromDateTime(DateTime.UtcNow), ct)));

        api.MapPost("/maintenance/schedules", async (Guid propertyId, CreateMaintenanceScheduleRequest request, ISiteManagementPhase5Operations ops, CancellationToken ct) =>
            Results.Created($"/api/site-management/v1/properties/{propertyId}/maintenance/schedules", await ops.CreateMaintenanceScheduleAsync(propertyId, request, ct)));

        api.MapPost("/maintenance/schedules/{scheduleId:guid}/complete", async (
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
