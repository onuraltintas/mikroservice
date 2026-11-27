using System.Security.Claims;
using SiteManagement.Application;
using SiteManagement.Infrastructure;

namespace SiteManagement.API;

public static class PushNotificationEndpoints
{
    public static void MapPushNotificationEndpoints(this WebApplication app)
    {
        var api = app.MapGroup("/api/site-management/v1").RequireAuthorization("SiteManagement");

        api.MapPost("/devices/register", async (
            RegisterDeviceTokenRequest request,
            ClaimsPrincipal user,
            ISiteManagementPushOperations ops,
            CancellationToken ct) =>
        {
            if (string.IsNullOrWhiteSpace(request.PushToken))
                return Results.BadRequest(new { message = "Push token zorunludur." });

            var saved = await ops.RegisterDeviceAsync(GetUserId(user), request, ct);
            return Results.Ok(saved);
        });

        api.MapDelete("/devices/unregister", async (
            string pushToken,
            ClaimsPrincipal user,
            ISiteManagementPushOperations ops,
            CancellationToken ct) =>
        {
            if (string.IsNullOrWhiteSpace(pushToken))
                return Results.BadRequest(new { message = "Push token zorunludur." });

            await ops.UnregisterDeviceAsync(GetUserId(user), pushToken, ct);
            return Results.NoContent();
        });

        // ---- SystemAdmin: Firebase FCM Push Yapılandırma & Test ----
        var admin = app.MapGroup("/api/site-management/v1/admin").RequireAuthorization("SiteManagementAdmin");

        admin.MapGet("/push-config", async (
            ISiteManagementPushOperations ops,
            CancellationToken ct) =>
            Results.Ok(await ops.GetAdminPushConfigAsync(ct)));

        admin.MapPut("/push-config", async (
            UpsertPushProviderConfigRequest request,
            ClaimsPrincipal user,
            ISiteManagementPushOperations ops,
            CancellationToken ct) =>
        {
            var (ok, error, config) = await ops.UpsertAdminPushConfigAsync(request, GetUserId(user), ct);
            return ok ? Results.Ok(config) : Results.BadRequest(new { message = error });
        });

        admin.MapPost("/push-config/test", async (
            SendTestPushRequest request,
            ClaimsPrincipal user,
            ISiteManagementPushOperations ops,
            CancellationToken ct) =>
        {
            var result = await ops.SendTestPushAsync(GetUserId(user), request, ct);
            return result.Succeeded ? Results.Ok(result) : Results.BadRequest(result);
        });
    }

    private static Guid GetUserId(ClaimsPrincipal user)
    {
        var raw = user.FindFirstValue("sub");
        return Guid.TryParse(raw, out var id) ? id : Guid.Empty;
    }
}
