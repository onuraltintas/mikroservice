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
    }

    private static Guid UserId(ClaimsPrincipal user) => Guid.TryParse(user.FindFirstValue("sub"), out var id) ? id : Guid.Empty;
}
