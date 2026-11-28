using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using SiteManagement.API.Security;
using SiteManagement.Application.Charges;
using SiteManagement.Domain;
using SiteManagement.Infrastructure;
using SiteManagement.Infrastructure.Payments;

namespace SiteManagement.API;

/// <summary>Plan 2.6a: card payment settings (manager) and starting a payment (resident), through the shared payment service.</summary>
public static class CardPaymentEndpoints
{
    public static void MapCardPaymentEndpoints(this WebApplication app)
    {
        var api = app.MapGroup("/api/site-management/v1/properties/{propertyId:guid}")
            .RequireAuthorization("SiteManagement")
            .AddEndpointFilter(async (context, next) =>
            {
                try { return await next(context); }
                catch (FinanceRuleException ex) { return Results.BadRequest(new { code = ex.Code, message = ex.Message }); }
            });
        var managers = api.MapGroup("").RequirePropertyRoles(PropertyRoleSets.Manager);
        var members = api.MapGroup("").RequirePropertyRoles(PropertyRoleSets.AnyMember);

        managers.MapGet("/card-settings", async (Guid propertyId, CardPaymentOperations ops, CancellationToken ct) =>
            Results.Ok(await ops.GetSettingsAsync(propertyId, ct)));
        managers.MapPut("/card-settings", async (Guid propertyId, UpdateCardSettingsRequest request, ClaimsPrincipal user, CardPaymentOperations ops, CancellationToken ct) =>
            Results.Ok(await ops.UpdateSettingsAsync(propertyId, request, Guid.Parse(user.FindFirstValue("sub")!), ct)));

        members.MapPost("/payments/card/start", async (Guid propertyId, StartCardPaymentRequest request, HttpContext http, ClaimsPrincipal user,
            SiteManagementDbContext db, IConfiguration configuration, CardPaymentOperations ops, CancellationToken ct) =>
        {
            var access = PropertyAccessContext.Get(http);
            var profile = await db.UserProfiles.AsNoTracking().FirstOrDefaultAsync(p => p.IdentityUserId == access.UserId, ct);
            var fullName = (profile?.FullName ?? "Site Sakini").Trim();
            var space = fullName.LastIndexOf(' ');
            var buyer = new CardBuyer(space > 0 ? fullName[..space] : fullName, space > 0 ? fullName[(space + 1)..] : "-",
                user.FindFirstValue(ClaimTypes.Email) ?? user.FindFirstValue("email") ?? profile?.Email ?? "sakin@onalsitetakip.com",
                profile?.PhoneNumber ?? "+900000000000", ClientIp(http));
            var webBase = configuration["SiteManagement:WebBaseUrl"] ?? $"{http.Request.Scheme}://{http.Request.Host}";
            return Results.Ok(await ops.StartAsync(propertyId, access.UserId, request, buyer, webBase, ct));
        });
        members.MapGet("/payments/card/{intentId:guid}", async (Guid propertyId, Guid intentId, HttpContext http, CardPaymentOperations ops, CancellationToken ct) =>
        {
            var access = PropertyAccessContext.Get(http);
            var status = await ops.GetStatusAsync(propertyId, intentId, access.UserId, access.Has(PropertyRole.PropertyManager, PropertyRole.BoardMember, PropertyRole.Auditor), ct);
            return status is null ? Results.NotFound() : Results.Ok(status);
        });
        // Provider callbacks go to the shared payment service (/api/payments/callbacks, 28.11.2026); its result arrives as an event.
    }

    private static string ClientIp(HttpContext http)
    {
        var forwarded = http.Request.Headers["X-Forwarded-For"].ToString();
        return !string.IsNullOrWhiteSpace(forwarded) ? forwarded.Split(',')[0].Trim() : http.Connection.RemoteIpAddress?.ToString() ?? "127.0.0.1";
    }
}
