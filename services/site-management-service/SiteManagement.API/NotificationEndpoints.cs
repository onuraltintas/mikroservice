using System.Security.Claims;
using SiteManagement.API.Security;
using SiteManagement.Application.Charges;
using SiteManagement.Domain;
using SiteManagement.Infrastructure.Notifications;

namespace SiteManagement.API;

/// <summary>Plan section 3: a user's notification preferences, the site's reminder rules and the manager's messages.</summary>
public static class NotificationEndpoints
{
    public sealed record RecipientPreviewRequest(BroadcastTarget Target, IReadOnlyList<Guid>? TargetIds);

    public static void MapNotificationEndpoints(this WebApplication app)
    {
        var me = app.MapGroup("/api/site-management/v1/me").RequireAuthorization("SiteManagement");
        // The bell reads /api/notifications/inbox?app=site-takip (notification service) since 28.11.2026.
        me.MapGet("/notification-preferences", async (ClaimsPrincipal user, NotificationOperations ops, CancellationToken ct) =>
            Results.Ok(await ops.GetPreferencesAsync(UserId(user), ct)));
        me.MapPut("/notification-preferences", async (NotificationPreferencesDto request, ClaimsPrincipal user, NotificationOperations ops, CancellationToken ct) =>
            Results.Ok(await ops.SetPreferencesAsync(UserId(user), request, ct)));

        var api = app.MapGroup("/api/site-management/v1/properties/{propertyId:guid}")
            .RequireAuthorization("SiteManagement")
            .AddEndpointFilter(async (context, next) =>
            {
                try { return await next(context); }
                catch (FinanceRuleException ex) { return Results.BadRequest(new { code = ex.Code, message = ex.Message }); }
            });
        var managers = api.MapGroup("").RequirePropertyRoles(PropertyRoleSets.Manager);

        managers.MapGet("/notification-settings", async (Guid propertyId, NotificationOperations ops, CancellationToken ct) =>
            Results.Ok(await ops.GetSettingsAsync(propertyId, ct)));
        managers.MapPut("/notification-settings", async (Guid propertyId, NotificationSettingsDto request, NotificationOperations ops, CancellationToken ct) =>
            Results.Ok(await ops.SetSettingsAsync(propertyId, request, ct)));

        managers.MapGet("/broadcasts", async (Guid propertyId, int? skip, int? take, NotificationOperations ops, CancellationToken ct) =>
        {
            var page = SiteManagement.Infrastructure.Paging.Of(skip, take, 100, 200);
            return Results.Ok(await ops.GetBroadcastsAsync(propertyId, ct, page.Skip, page.Take));
        });
        managers.MapPost("/broadcasts/preview", async (Guid propertyId, RecipientPreviewRequest request, NotificationOperations ops, CancellationToken ct) =>
            Results.Ok(await ops.PreviewRecipientsAsync(propertyId, request.Target, request.TargetIds, ct)));
        managers.MapPost("/broadcasts", async (Guid propertyId, BroadcastRequest request, ClaimsPrincipal user, NotificationOperations ops, CancellationToken ct) =>
            Results.Ok(await ops.CreateBroadcastAsync(propertyId, request, UserId(user), ct)));

        // 15.12.2026: the manager picks debtor units and reminds them now, by the channels he chooses.
        managers.MapPost("/debt-reminders", async (Guid propertyId, DebtReminderRequest request, NotificationOperations ops, CancellationToken ct) =>
        {
            try { return Results.Ok(await ops.SendDebtRemindersAsync(propertyId, request, ct)); }
            catch (FinanceRuleException ex) { return Results.BadRequest(new { code = ex.Code, message = ex.Message }); }
        });

        // Reminders run on their own every hour; a manager can run today's check now.
        managers.MapPost("/reminders/run-due-check", async (Guid propertyId, NotificationOperations ops, TimeProvider time, CancellationToken ct) =>
        {
            var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(time.GetUtcNow(), TimeZoneInfo.FindSystemTimeZoneById("Europe/Istanbul")).DateTime);
            return Results.Ok(await ops.RunRemindersAsync(propertyId, today, ct));
        });
    }

    private static Guid UserId(ClaimsPrincipal user) => Guid.TryParse(user.FindFirstValue("sub"), out var id) ? id : Guid.Empty;
}
