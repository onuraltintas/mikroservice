using System.Security.Claims;
using SiteManagement.Application;
using SiteManagement.API.Security;
using SiteManagement.Domain;
using Microsoft.EntityFrameworkCore;
using SiteManagement.Infrastructure;
using SiteManagement.Infrastructure.Notifications;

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
            SiteManagementDbContext db,
            NotificationOperations notify,
            CancellationToken ct) =>
        {
            var (ok, message, pass) = await ops.CheckInVisitorByQrAsync(propertyId, payload.QrToken, GetUserId(user), ct);
            if (ok && pass is not null) await VisitorArrivedAsync(db, notify, propertyId, pass.Id, ct);
            return ok ? Results.Ok(new { message, pass }) : Results.BadRequest(new { message });
        });

        // Kargo Takibi
        operations.MapPost("/parcels", async (Guid propertyId, CreateParcelRequest request, SiteManagementDbContext db, ISiteManagementPhase5Operations ops,
            NotificationOperations notify, CancellationToken ct) =>
        {
            if (!await db.Units.AsNoTracking().AnyAsync(u => u.Id == request.UnitId && u.PropertyId == propertyId, ct))
                return Results.BadRequest(new { code = "Parcel.Unit", message = "Daire bulunamadı." });
            var parcel = await ops.RegisterParcelAsync(propertyId, request, ct);
            // 15.12.2026: the flat hears at once that a parcel waits at the door.
            await notify.NotifyAsync(new NotificationRequest(propertyId, await notify.UnitResidentsAsync(propertyId, request.UnitId, ct), NotificationCategories.Parcel,
                "Kargonuz geldi", $"{parcel.CarrierName} kargosu güvenlikte sizi bekliyor.", "/panel/kargolar", UnitId: request.UnitId), ct);
            return Results.Created($"/api/site-management/v1/properties/{propertyId}/parcels", parcel);
        });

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

        // ---- 15.12.2026 (mobile and web): the lists the gate, the residents and the managers work from ----
        members.MapGet("/visitors/passes", async (Guid propertyId, string? scope, int? skip, int? take, HttpContext http, SiteManagementDbContext db, TimeProvider time, CancellationToken ct) =>
        {
            var access = PropertyAccessContext.Get(http);
            var gate = access.Has(PropertyRole.PropertyManager, PropertyRole.BoardMember, PropertyRole.Staff);
            var now = time.GetUtcNow();
            var query = db.VisitorPasses.AsNoTracking().Where(v => v.PropertyId == propertyId);
            if (!gate || scope == "mine") query = query.Where(v => v.CreatedByUserId == access.UserId);
            if (gate && scope != "mine" && scope != "all") query = query.Where(v => v.ValidUntilUtc >= now.AddHours(-12) && v.ValidFromUtc <= now.AddHours(48));
            var page = Paging.Of(skip, take, 200, 200);
            var passes = await query.OrderByDescending(v => v.ValidFromUtc).ThenBy(v => v.Id).Skip(page.Skip).Take(page.Take).ToListAsync(ct);
            var units = await UnitLabelsAsync(db, passes.Select(p => p.UnitId), ct);
            return Results.Ok(passes.Select(v => new VisitorPassView(v.Id, v.UnitId, units.GetValueOrDefault(v.UnitId) ?? "", v.VisitorName, v.VehiclePlate, v.QrToken,
                v.ValidFromUtc, v.ValidUntilUtc, v.Status == VisitorPassStatus.Active && v.ValidUntilUtc < now ? VisitorPassStatus.Expired : v.Status, v.CheckedInAtUtc)));
        });

        operations.MapPost("/visitors/passes/{passId:guid}/check-in", async (Guid propertyId, Guid passId, ClaimsPrincipal user, SiteManagementDbContext db,
            ISiteManagementPhase5Operations ops, NotificationOperations notify, CancellationToken ct) =>
        {
            var token = await db.VisitorPasses.AsNoTracking().Where(v => v.Id == passId && v.PropertyId == propertyId).Select(v => v.QrToken).FirstOrDefaultAsync(ct);
            if (token is null) return Results.NotFound();
            var (ok, message, pass) = await ops.CheckInVisitorByQrAsync(propertyId, token, GetUserId(user), ct);
            if (ok && pass is not null) await VisitorArrivedAsync(db, notify, propertyId, pass.Id, ct);
            return ok ? Results.Ok(new { message, pass }) : Results.BadRequest(new { message });
        });

        members.MapPost("/visitors/passes/{passId:guid}/revoke", async (Guid propertyId, Guid passId, HttpContext http, SiteManagementDbContext db, CancellationToken ct) =>
        {
            var access = PropertyAccessContext.Get(http);
            var pass = await db.VisitorPasses.FirstOrDefaultAsync(v => v.Id == passId && v.PropertyId == propertyId, ct);
            if (pass is null || (pass.CreatedByUserId != access.UserId && !access.Has(PropertyRoleSets.Operations))) return Results.NotFound();
            if (pass.Status != VisitorPassStatus.Active) return Results.BadRequest(new { code = "Visitor.NotActive", message = "Bu davet artık kullanılmıyor." });
            pass.Status = VisitorPassStatus.Revoked;
            await db.SaveChangesAsync(ct);
            return Results.NoContent();
        });

        members.MapGet("/parcels", async (Guid propertyId, ParcelStatus? status, int? skip, int? take, HttpContext http, SiteManagementDbContext db, CancellationToken ct) =>
        {
            var access = PropertyAccessContext.Get(http);
            var query = db.ParcelRecords.AsNoTracking().Where(p => p.PropertyId == propertyId);
            if (!access.Has(PropertyRole.PropertyManager, PropertyRole.BoardMember, PropertyRole.Staff))
            {
                var mine = await db.UnitOccupancies.AsNoTracking().Where(o => o.PropertyId == propertyId && o.IdentityUserId == access.UserId && o.IsActive)
                    .Select(o => o.UnitId).ToListAsync(ct);
                query = query.Where(p => mine.Contains(p.UnitId));
            }
            if (status is { } s) query = query.Where(p => p.Status == s);
            var page = Paging.Of(skip, take, 200, 200);
            var parcels = await query.OrderByDescending(p => p.ReceivedAtUtc).ThenBy(p => p.Id).Skip(page.Skip).Take(page.Take).ToListAsync(ct);
            var units = await UnitLabelsAsync(db, parcels.Select(p => p.UnitId), ct);
            return Results.Ok(parcels.Select(p => new ParcelView(p.Id, p.UnitId, units.GetValueOrDefault(p.UnitId) ?? "", p.CarrierName, p.TrackingCode, p.Status, p.ReceivedAtUtc, p.DeliveredAtUtc)));
        });

        members.MapGet("/facilities", async (Guid propertyId, SiteManagementDbContext db, CancellationToken ct) =>
            Results.Ok(await db.AmenityFacilities.AsNoTracking().Where(f => f.PropertyId == propertyId && f.IsActive).OrderBy(f => f.Name)
                .Select(f => new { f.Id, f.Name, f.MaxConcurrentCapacity }).ToListAsync(ct)));

        // Who booked is shown to management only; a resident sees the busy hours and their own bookings.
        members.MapGet("/facilities/reservations", async (Guid propertyId, Guid? facilityId, DateOnly? from, DateOnly? to, HttpContext http, SiteManagementDbContext db,
            TimeProvider time, CancellationToken ct) =>
        {
            var access = PropertyAccessContext.Get(http);
            var start = new DateTimeOffset((from ?? DateOnly.FromDateTime(time.GetUtcNow().UtcDateTime)).ToDateTime(TimeOnly.MinValue), TimeSpan.Zero).AddHours(-3);
            var end = new DateTimeOffset((to ?? DateOnly.FromDateTime(time.GetUtcNow().UtcDateTime).AddDays(14)).ToDateTime(TimeOnly.MaxValue), TimeSpan.Zero);
            var list = await db.AmenityReservations.AsNoTracking()
                .Where(r => r.PropertyId == propertyId && !r.IsCancelled && r.EndsAtUtc >= start && r.StartsAtUtc <= end && (facilityId == null || r.FacilityId == facilityId))
                .OrderBy(r => r.StartsAtUtc).Take(500).ToListAsync(ct);
            var seesWho = access.Has(PropertyRole.PropertyManager, PropertyRole.BoardMember, PropertyRole.Staff);
            var units = seesWho ? await UnitLabelsAsync(db, list.Select(r => r.UnitId), ct) : new Dictionary<Guid, string>();
            return Results.Ok(list.Select(r => new ReservationView(r.Id, r.FacilityId, seesWho ? units.GetValueOrDefault(r.UnitId) : null, r.StartsAtUtc, r.EndsAtUtc,
                r.ReservedByUserId == access.UserId)));
        });

        members.MapPost("/facilities/reservations/{reservationId:guid}/cancel", async (Guid propertyId, Guid reservationId, HttpContext http, SiteManagementDbContext db, CancellationToken ct) =>
        {
            var access = PropertyAccessContext.Get(http);
            var r = await db.AmenityReservations.FirstOrDefaultAsync(x => x.Id == reservationId && x.PropertyId == propertyId, ct);
            if (r is null || (r.ReservedByUserId != access.UserId && !access.Has(PropertyRoleSets.Operations))) return Results.NotFound();
            r.IsCancelled = true;
            await db.SaveChangesAsync(ct);
            return Results.NoContent();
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

    private static async Task<Dictionary<Guid, string>> UnitLabelsAsync(SiteManagementDbContext db, IEnumerable<Guid> ids, CancellationToken ct)
    {
        var list = ids.Distinct().ToList();
        return await (from u in db.Units.AsNoTracking() join b in db.Blocks.AsNoTracking() on u.BlockId equals b.Id where list.Contains(u.Id)
                      select new { u.Id, Name = b.Name + " / " + u.UnitNumber }).ToDictionaryAsync(x => x.Id, x => x.Name, ct);
    }

    /// <summary>15.12.2026: the resident who invited the visitor hears they are at the gate.</summary>
    private static async Task VisitorArrivedAsync(SiteManagementDbContext db, NotificationOperations notify, Guid propertyId, Guid passId, CancellationToken ct)
    {
        var pass = await db.VisitorPasses.AsNoTracking().FirstAsync(v => v.Id == passId, ct);
        await notify.NotifyAsync(new NotificationRequest(propertyId, [pass.CreatedByUserId], NotificationCategories.Visitor, "Ziyaretçiniz geldi",
            $"{pass.VisitorName} site girişinden geçti.", "/panel/ziyaretciler", UnitId: pass.UnitId), ct);
    }

    private static Guid GetUserId(ClaimsPrincipal user)
    {
        var raw = user.FindFirstValue("sub");
        return Guid.TryParse(raw, out var id) ? id : Guid.Empty;
    }

    public sealed record QrCheckInPayload(string QrToken);
    public sealed record CompleteMaintenancePayload(DateOnly? CompletedDate);
}

/// <summary>15.12.2026: a visitor pass with its flat's name, for the lists.</summary>
public sealed record VisitorPassView(Guid Id, Guid UnitId, string Unit, string VisitorName, string? VehiclePlate, string QrToken,
    DateTimeOffset ValidFromUtc, DateTimeOffset ValidUntilUtc, VisitorPassStatus Status, DateTimeOffset? CheckedInAtUtc);

public sealed record ParcelView(Guid Id, Guid UnitId, string Unit, string CarrierName, string? TrackingCode, ParcelStatus Status,
    DateTimeOffset ReceivedAtUtc, DateTimeOffset? DeliveredAtUtc);

/// <summary><paramref name="Unit"/> is shown to management and staff only.</summary>
public sealed record ReservationView(Guid Id, Guid FacilityId, string? Unit, DateTimeOffset StartsAtUtc, DateTimeOffset EndsAtUtc, bool Mine);
