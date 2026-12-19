using System.Security.Claims;
using SiteManagement.API.Security;
using SiteManagement.Application.Charges;
using SiteManagement.Application.GeneralMeetings;
using SiteManagement.Infrastructure.GeneralMeetings;

namespace SiteManagement.API;

/// <summary>19.12.2026: the general assembly (genel kurul) module.</summary>
public static class GeneralMeetingEndpoints
{
    public static void MapGeneralMeetingEndpoints(this WebApplication app)
    {
        var api = app.MapGroup("/api/site-management/v1/properties/{propertyId:guid}/general-meetings")
            .RequireAuthorization("SiteManagement")
            .AddEndpointFilter(async (context, next) =>
            {
                try { return await next(context); }
                catch (FinanceRuleException ex) { return Results.BadRequest(new { code = ex.Code, message = ex.Message }); }
            });
        var managers = api.MapGroup("").RequirePropertyRoles(PropertyRoleSets.Manager);
        var readers = api.MapGroup("").RequirePropertyRoles(PropertyRoleSets.Oversight);
        var members = api.MapGroup("").RequirePropertyRoles(PropertyRoleSets.AnyMember);

        readers.MapGet("", async (Guid propertyId, GeneralMeetingOperations ops, CancellationToken ct) => Results.Ok(await ops.ListAsync(propertyId, ct)));
        readers.MapGet("/agenda-defaults", () => Results.Ok(MeetingTexts.DefaultAgenda));
        readers.MapGet("/{id:guid}", async (Guid propertyId, Guid id, GeneralMeetingOperations ops, CancellationToken ct) =>
            await ops.GetAsync(propertyId, id, ct) is { } dto ? Results.Ok(dto) : Results.NotFound());
        managers.MapPost("", async (Guid propertyId, SaveMeetingRequest request, ClaimsPrincipal user, GeneralMeetingOperations ops, CancellationToken ct) =>
        {
            var dto = await ops.CreateAsync(propertyId, UserId(user), request, ct);
            return Results.Created($"/api/site-management/v1/properties/{propertyId}/general-meetings/{dto.Id}", dto);
        });
        managers.MapPut("/{id:guid}", async (Guid propertyId, Guid id, SaveMeetingRequest request, GeneralMeetingOperations ops, CancellationToken ct) =>
            await ops.UpdateAsync(propertyId, id, request, ct) is { } dto ? Results.Ok(dto) : Results.NotFound());
        managers.MapDelete("/{id:guid}", async (Guid propertyId, Guid id, GeneralMeetingOperations ops, CancellationToken ct) =>
            await ops.DeleteAsync(propertyId, id, ct) ? Results.NoContent() : Results.NotFound());
        managers.MapPost("/{id:guid}/held", async (Guid propertyId, Guid id, SetHeldRequest request, GeneralMeetingOperations ops, CancellationToken ct) =>
            await ops.SetHeldAsync(propertyId, id, request, ct) is { } dto ? Results.Ok(dto) : Results.NotFound());

        readers.MapGet("/{id:guid}/attendance", async (Guid propertyId, Guid id, GeneralMeetingOperations ops, CancellationToken ct) =>
            await ops.GetAttendanceAsync(propertyId, id, ct) is { } dto ? Results.Ok(dto) : Results.NotFound());
        managers.MapPut("/{id:guid}/attendance", async (Guid propertyId, Guid id, SetPresenceRequest request, GeneralMeetingOperations ops, CancellationToken ct) =>
            await ops.SetPresenceAsync(propertyId, id, request, ct) is { } dto ? Results.Ok(dto) : Results.NotFound());
        readers.MapGet("/{id:guid}/decisions", async (Guid propertyId, Guid id, GeneralMeetingOperations ops, CancellationToken ct) =>
            await ops.GetDecisionsAsync(propertyId, id, ct) is { } dto ? Results.Ok(dto) : Results.NotFound());
        managers.MapPut("/{id:guid}/decisions/{itemId:guid}", async (Guid propertyId, Guid id, Guid itemId, SaveDecisionRequest request, GeneralMeetingOperations ops, CancellationToken ct) =>
            await ops.SaveDecisionAsync(propertyId, id, itemId, request, ct) is { } dto ? Results.Ok(dto) : Results.NotFound());
        readers.MapGet("/{id:guid}/pdf/{kind}", async (Guid propertyId, Guid id, string kind, Guid? unitId, GeneralMeetingOperations ops, CancellationToken ct) =>
            await ops.PdfAsync(propertyId, id, kind, unitId, ct) is { } pdf ? Results.File(pdf.Bytes, "application/pdf", pdf.FileName) : Results.NotFound());
        managers.MapPost("/{id:guid}/send", async (Guid propertyId, Guid id, SendCallRequest request, GeneralMeetingOperations ops, CancellationToken ct) =>
            await ops.SendCallAsync(propertyId, id, request, ct) is { } dto ? Results.Ok(dto) : Results.NotFound());
        readers.MapGet("/{id:guid}/recipients", async (Guid propertyId, Guid id, GeneralMeetingOperations ops, CancellationToken ct) =>
            await ops.RecipientsAsync(propertyId, id, ct) is { } dto ? Results.Ok(dto) : Results.NotFound());
        readers.MapGet("/{id:guid}/delivery-rows", async (Guid propertyId, Guid id, GeneralMeetingOperations ops, CancellationToken ct) =>
            await ops.DeliveryPackAsync(propertyId, id, ct) is { } pack ? Results.Ok(pack.Rows) : Results.NotFound());
        readers.MapGet("/{id:guid}/deliveries", async (Guid propertyId, Guid id, GeneralMeetingOperations ops, CancellationToken ct) =>
            await ops.DeliveriesAsync(propertyId, id, ct) is { } dto ? Results.Ok(dto) : Results.NotFound());
        managers.MapPut("/{id:guid}/deliveries", async (Guid propertyId, Guid id, SaveDeliveryRequest request, GeneralMeetingOperations ops, CancellationToken ct) =>
            await ops.SaveDeliveryAsync(propertyId, id, request, ct) is { } dto ? Results.Ok(dto) : Results.NotFound());

        managers.MapPost("/{id:guid}/publish", async (Guid propertyId, Guid id, ClaimsPrincipal user, GeneralMeetingOperations ops, CancellationToken ct) =>
            await ops.PublishAsync(propertyId, id, UserId(user), ct) is { } dto ? Results.Ok(dto) : Results.NotFound());
        members.MapGet("/{id:guid}/resident", async (Guid propertyId, Guid id, GeneralMeetingOperations ops, CancellationToken ct) =>
            await ops.ResidentAsync(propertyId, id, ct) is { } dto ? Results.Ok(dto) : Results.NotFound());
        members.MapGet("/{id:guid}/resident/pdf/{kind}", async (Guid propertyId, Guid id, string kind, GeneralMeetingOperations ops, CancellationToken ct) =>
            await ops.ResidentPdfAsync(propertyId, id, kind, ct) is { } pdf ? Results.File(pdf.Bytes, "application/pdf", pdf.FileName) : Results.NotFound());

        // The personal link in the e-mail and SMS of people without an account; no sign-in.
        var pub = app.MapGroup("/api/site-management/v1/public/meeting-call").AllowAnonymous();
        const string gone = "Bağlantı geçersiz ya da süresi dolmuş. Site yönetimine başvurabilirsiniz.";
        pub.MapGet("/{token}", async (string token, GeneralMeetingOperations ops, CancellationToken ct) =>
            await ops.PublicCallAsync(token, ct) is { } dto ? Results.Ok(dto) : Results.NotFound(new { code = "MeetingCall.NotFound", message = gone }));
        pub.MapGet("/{token}/pdf", async (string token, GeneralMeetingOperations ops, CancellationToken ct) =>
            await ops.PublicCallPdfAsync(token, ct) is { } pdf ? Results.File(pdf, "application/pdf", "genel-kurul-cagri.pdf")
                : Results.NotFound(new { code = "MeetingCall.NotFound", message = gone }));
    }

    private static Guid UserId(ClaimsPrincipal user) => Guid.TryParse(user.FindFirstValue("sub"), out var id) ? id : Guid.Empty;
}
