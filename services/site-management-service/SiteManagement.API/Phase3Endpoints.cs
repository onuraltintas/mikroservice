using Microsoft.EntityFrameworkCore;
using System.Security.Claims;
using SiteManagement.Application;
using SiteManagement.API.Security;
using SiteManagement.Domain;
using SiteManagement.Infrastructure;
using SiteManagement.Infrastructure.Notifications;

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
            int? skip,
            int? take,
            ISiteManagementPhase3Operations ops,
            CancellationToken ct) =>
        {
            var filter = new LedgerFilterQuery(from, to, entryType, blockId, unitId, paymentMethod, minMinor, maxMinor, q);
            var page = Paging.Of(skip, take, 500, 1000);
            return Results.Ok(await ops.QueryLedgerAsync(propertyId, filter, ct, page.Skip, page.Take));
        });

        // 18.12.2026: the same rows page by page, with the count and the total of every matching row.
        readers.MapGet("/reports/ledger/page", async (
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
            int? skip,
            int? take,
            ISiteManagementPhase3Operations ops,
            CancellationToken ct) =>
        {
            var filter = new LedgerFilterQuery(from, to, entryType, blockId, unitId, paymentMethod, minMinor, maxMinor, q);
            var page = Paging.Of(skip, take, 50, 500);
            return Results.Ok(await ops.QueryLedgerPageAsync(propertyId, filter, page.Skip, page.Take, ct));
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
        members.MapGet("/announcements", async (Guid propertyId, int? skip, int? take, ISiteManagementPhase3Operations ops, CancellationToken ct) =>
        {
            var page = Paging.Of(skip, take, 50, 200);
            return Results.Ok(await ops.GetAnnouncementsAsync(propertyId, ct, page.Skip, page.Take));
        });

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
            string? state,
            int? skip,
            int? take,
            HttpContext http,
            ISiteManagementPhase3Operations ops,
            CancellationToken ct) =>
        {
            // A resident sees only their own requests; management and staff may filter.
            var access = PropertyAccessContext.Get(http);
            var onlyMine = mineOnly == true || !access.Has(PropertyRole.PropertyManager, PropertyRole.BoardMember, PropertyRole.Staff);
            var page = Paging.Of(skip, take, 100, 200);
            return Results.Ok(await ops.GetTicketsAsync(propertyId, onlyMine ? access.UserId : null, ct, state, page.Skip, page.Take));
        });

        members.MapPost("/tickets", async (
            Guid propertyId,
            CreateTicketRequest request,
            ClaimsPrincipal user,
            HttpContext http,
            SiteManagementDbContext db,
            ISiteManagementPhase3Operations ops,
            NotificationOperations notify,
            CancellationToken ct) =>
        {
            if (string.IsNullOrWhiteSpace(request.Title) || string.IsNullOrWhiteSpace(request.Category))
                return Results.BadRequest(new { code = "Ticket.Invalid", message = "Kategori ve başlık zorunludur." });
            if (!await PropertyAccessContext.Get(http).CanActOnUnitAsync(db, request.UnitId, ct))
                return Results.BadRequest(new { code = "Ticket.UnitNotAllowed", message = "Bu daire için talep açamazsınız." });

            var created = await ops.CreateTicketAsync(propertyId, request, GetUserId(user), ct);
            // 15.12.2026: the managers hear of a new request at once.
            await notify.NotifyAsync(new NotificationRequest(propertyId, await notify.ManagersAsync(propertyId, ct), NotificationCategories.Ticket,
                $"Yeni talep: {created.Title}", $"{created.Category} · {created.Description}", TicketLink(created.Id)), ct);
            return Results.Created($"/api/site-management/v1/properties/{propertyId}/tickets", created);
        });

        operations.MapPatch("/tickets/{ticketId:guid}/status", async (
            Guid propertyId,
            Guid ticketId,
            UpdateTicketStatusRequest request,
            ClaimsPrincipal user,
            ISiteManagementPhase3Operations ops,
            SiteManagementDbContext db,
            NotificationOperations notify,
            CancellationToken ct) =>
        {
            var updated = await ops.UpdateTicketStatusAsync(propertyId, ticketId, request, GetUserId(user), ct);
            if (updated is null) return Results.NotFound();
            // 15.12.2026: the resident who opened it hears what happened.
            var opener = await db.MaintenanceTickets.AsNoTracking().Where(t => t.Id == ticketId).Select(t => t.CreatedByUserId).FirstAsync(ct);
            if (opener != GetUserId(user))
                await notify.NotifyAsync(new NotificationRequest(propertyId, [opener], NotificationCategories.Ticket, $"Talebiniz: {StatusText(updated.Status)}",
                    string.IsNullOrWhiteSpace(updated.ManagerNote) ? updated.Title : $"{updated.Title} · {updated.ManagerNote}", TicketLink(ticketId)), ct);
            return Results.Ok(updated);
        });

        // ---- 15.12.2026: a request's messages and photos. The resident who opened it, management and staff take part. ----
        members.MapGet("/tickets/{ticketId:guid}/thread", async (Guid propertyId, Guid ticketId, HttpContext http, SiteManagementDbContext db, CancellationToken ct) =>
        {
            var access = PropertyAccessContext.Get(http);
            var ticket = await db.MaintenanceTickets.AsNoTracking().FirstOrDefaultAsync(t => t.Id == ticketId && t.PropertyId == propertyId, ct);
            if (ticket is null || !SeesTicket(access, ticket)) return Results.NotFound();
            var unit = ticket.UnitId is { } unitId
                ? await (from u in db.Units.AsNoTracking() join b in db.Blocks.AsNoTracking() on u.BlockId equals b.Id where u.Id == unitId select b.Name + " / " + u.UnitNumber).FirstOrDefaultAsync(ct)
                : null;
            var opener = await db.UserProfiles.AsNoTracking().Where(p => p.IdentityUserId == ticket.CreatedByUserId).Select(p => p.FullName).FirstOrDefaultAsync(ct);
            var comments = await db.TicketComments.AsNoTracking().Where(c => c.TicketId == ticketId).OrderBy(c => c.CreatedAtUtc)
                .Select(c => new TicketCommentDto(c.Id, c.AuthorName, c.FromManagement, c.AuthorUserId == access.UserId, c.Body, c.CreatedAtUtc)).ToListAsync(ct);
            var photos = await db.TicketPhotos.AsNoTracking().Where(p => p.TicketId == ticketId).OrderBy(p => p.UploadedAtUtc).Select(p => p.Id).ToListAsync(ct);
            return Results.Ok(new TicketThreadDto(new MaintenanceTicketDto(ticket.Id, ticket.UnitId, ticket.Category, ticket.Title, ticket.Description,
                    ticket.HasPhotoAttachment, ticket.Status, ticket.ManagerNote, ticket.CreatedAtUtc, ticket.UpdatedAtUtc),
                unit, opener ?? "", comments, photos, access.Has(PropertyRoleSets.Operations)));
        });

        members.MapPost("/tickets/{ticketId:guid}/comments", async (Guid propertyId, Guid ticketId, TicketCommentRequest request, HttpContext http,
            SiteManagementDbContext db, NotificationOperations notify, TimeProvider time, CancellationToken ct) =>
        {
            var access = PropertyAccessContext.Get(http);
            var ticket = await db.MaintenanceTickets.FirstOrDefaultAsync(t => t.Id == ticketId && t.PropertyId == propertyId, ct);
            if (ticket is null || !SeesTicket(access, ticket)) return Results.NotFound();
            var body = request.Body?.Trim() ?? "";
            if (body.Length is 0 or > 2000) return Results.BadRequest(new { code = "Ticket.Comment", message = "Mesaj 1-2000 karakter olmalı." });
            var fromManagement = access.Has(PropertyRole.PropertyManager, PropertyRole.BoardMember, PropertyRole.Staff) && ticket.CreatedByUserId != access.UserId;
            var name = await db.UserProfiles.AsNoTracking().Where(p => p.IdentityUserId == access.UserId).Select(p => p.FullName).FirstOrDefaultAsync(ct);
            var comment = new TicketComment
            {
                Id = Guid.NewGuid(), PropertyId = propertyId, TicketId = ticketId, AuthorUserId = access.UserId,
                AuthorName = string.IsNullOrWhiteSpace(name) ? (fromManagement ? "Site yönetimi" : "Sakin") : name.Trim()[..Math.Min(120, name.Trim().Length)],
                FromManagement = fromManagement, Body = body, CreatedAtUtc = time.GetUtcNow()
            };
            db.TicketComments.Add(comment);
            ticket.UpdatedAtUtc = comment.CreatedAtUtc;
            // A reply from management to a new request means someone is on it.
            if (fromManagement && ticket.Status == TicketStatus.Open) ticket.Status = TicketStatus.InProgress;
            await db.SaveChangesAsync(ct);
            List<Guid> to = fromManagement ? [ticket.CreatedByUserId] : await notify.ManagersAsync(propertyId, ct);
            await notify.NotifyAsync(new NotificationRequest(propertyId, to.Where(u => u != access.UserId).ToList(), NotificationCategories.Ticket,
                fromManagement ? $"Talebinize yanıt: {ticket.Title}" : $"Talebe mesaj: {ticket.Title}", body, TicketLink(ticketId)), ct);
            return Results.Ok(new TicketCommentDto(comment.Id, comment.AuthorName, comment.FromManagement, true, comment.Body, comment.CreatedAtUtc));
        });

        members.MapPost("/tickets/{ticketId:guid}/photos", async (Guid propertyId, Guid ticketId, IFormFile file, HttpContext http,
            SiteManagementDbContext db, ISiteAttachmentService attachments, CancellationToken ct) =>
        {
            var access = PropertyAccessContext.Get(http);
            var ticket = await db.MaintenanceTickets.AsNoTracking().FirstOrDefaultAsync(t => t.Id == ticketId && t.PropertyId == propertyId, ct);
            if (ticket is null || !SeesTicket(access, ticket)) return Results.NotFound();
            await using var ms = new MemoryStream();
            await file.CopyToAsync(ms, ct);
            var result = await attachments.UploadTicketPhotoAsync(propertyId, ticketId, file.FileName, ms.ToArray(), access.UserId, ct);
            return result.Succeeded ? Results.Ok(new { id = result.AttachmentId }) : Results.BadRequest(new { code = "Ticket.Photo", message = result.Error });
        }).DisableAntiforgery();

        members.MapGet("/tickets/{ticketId:guid}/photos/{photoId:guid}", async (Guid propertyId, Guid ticketId, Guid photoId, HttpContext http,
            SiteManagementDbContext db, ISiteAttachmentService attachments, CancellationToken ct) =>
        {
            var access = PropertyAccessContext.Get(http);
            var ticket = await db.MaintenanceTickets.AsNoTracking().FirstOrDefaultAsync(t => t.Id == ticketId && t.PropertyId == propertyId, ct);
            if (ticket is null || !SeesTicket(access, ticket)) return Results.NotFound();
            var (found, bytes, type) = await attachments.DownloadTicketPhotoAsync(propertyId, ticketId, photoId, ct);
            return found ? Results.File(bytes!, type!) : Results.NotFound();
        });
    }

    private static bool SeesTicket(PropertyAccessContext access, MaintenanceTicket ticket) =>
        ticket.CreatedByUserId == access.UserId || access.Has(PropertyRole.PropertyManager, PropertyRole.BoardMember, PropertyRole.Staff);

    private static string TicketLink(Guid ticketId) => $"/panel/talepler?talep={ticketId}";

    private static string StatusText(TicketStatus status) => status switch
    {
        TicketStatus.InProgress => "işleme alındı", TicketStatus.Resolved => "çözüldü", TicketStatus.Closed => "kapatıldı", _ => "açık"
    };

    private static Guid GetUserId(ClaimsPrincipal user)
    {
        var raw = user.FindFirstValue("sub");
        return Guid.TryParse(raw, out var id) ? id : Guid.Empty;
    }
}

public sealed record TicketCommentRequest(string? Body);

/// <summary>15.12.2026: one message on a request; <paramref name="Mine"/> marks the caller's own.</summary>
public sealed record TicketCommentDto(Guid Id, string AuthorName, bool FromManagement, bool Mine, string Body, DateTimeOffset CreatedAtUtc);

public sealed record TicketThreadDto(MaintenanceTicketDto Ticket, string? Unit, string OpenedBy, IReadOnlyList<TicketCommentDto> Comments,
    IReadOnlyList<Guid> Photos, bool CanUpdateStatus);
