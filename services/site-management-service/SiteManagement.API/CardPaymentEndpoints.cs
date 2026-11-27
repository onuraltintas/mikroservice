using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using SiteManagement.API.Security;
using SiteManagement.Application.Charges;
using SiteManagement.Domain;
using SiteManagement.Infrastructure;
using SiteManagement.Infrastructure.Payments;

namespace SiteManagement.API;

/// <summary>Plan 2.6a: card payment settings (manager), starting a payment (resident) and provider notifications.</summary>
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
            var apiBase = configuration["SiteManagement:PublicApiBaseUrl"] ?? $"{http.Request.Scheme}://{http.Request.Host}";
            var webBase = configuration["SiteManagement:WebBaseUrl"] ?? apiBase;
            return Results.Ok(await ops.StartAsync(propertyId, access.UserId, request, buyer, apiBase, webBase, ct));
        });
        members.MapGet("/payments/card/{intentId:guid}", async (Guid propertyId, Guid intentId, HttpContext http, CardPaymentOperations ops, CancellationToken ct) =>
        {
            var access = PropertyAccessContext.Get(http);
            var status = await ops.GetStatusAsync(propertyId, intentId, access.UserId, access.Has(PropertyRole.PropertyManager, PropertyRole.BoardMember, PropertyRole.Auditor), ct);
            return status is null ? Results.NotFound() : Results.Ok(status);
        });

        // ---- Provider notifications (anonymous; authenticity comes from the provider check) ----
        app.MapPost("/api/site-management/v1/webhooks/card/iyzico/{intentId:guid}", async (Guid intentId, HttpRequest request, IConfiguration configuration,
            CardPaymentOperations ops, CancellationToken ct) =>
        {
            var form = request.HasFormContentType ? (await request.ReadFormAsync(ct)).ToDictionary(k => k.Key, v => v.Value.ToString()) : [];
            var status = await ops.CompleteAsync("iyzico", intentId, form, ct);
            var web = configuration["SiteManagement:WebBaseUrl"] ?? "";
            return status is null ? Results.BadRequest() : Results.Redirect($"{web.TrimEnd('/')}/panel/odeme-sonuc?odeme={intentId}");
        }).AllowAnonymous().DisableAntiforgery();

        app.MapPost("/api/site-management/v1/webhooks/card/paytr", async (HttpRequest request, CardPaymentOperations ops, CancellationToken ct) =>
        {
            if (!request.HasFormContentType) return Results.BadRequest();
            var form = (await request.ReadFormAsync(ct)).ToDictionary(k => k.Key, v => v.Value.ToString());
            if (!Guid.TryParseExact(form.GetValueOrDefault("merchant_oid") ?? "", "N", out var intentId)) return Results.BadRequest();
            var status = await ops.CompleteAsync("paytr", intentId, form, ct);
            // PayTR expects the plain text "OK" once the notification is accepted.
            return status is null ? Results.BadRequest("PAYTR notification failed: bad hash") : Results.Text("OK");
        }).AllowAnonymous().DisableAntiforgery();
    }

    private static string ClientIp(HttpContext http)
    {
        var forwarded = http.Request.Headers["X-Forwarded-For"].ToString();
        return !string.IsNullOrWhiteSpace(forwarded) ? forwarded.Split(',')[0].Trim() : http.Connection.RemoteIpAddress?.ToString() ?? "127.0.0.1";
    }
}
