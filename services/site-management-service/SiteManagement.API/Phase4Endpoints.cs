using System.Security.Claims;
using System.Text.Json;
using SiteManagement.Application;
using SiteManagement.API.Security;
using SiteManagement.Infrastructure;

namespace SiteManagement.API;

public static class Phase4Endpoints
{
    public static void MapPhase4Endpoints(this WebApplication app)
    {
        var api = app.MapGroup("/api/site-management/v1/properties/{propertyId:guid}")
            .RequireAuthorization("SiteManagement");
        var managers = api.MapGroup("").RequirePropertyRoles(PropertyRoleSets.Manager);
        var members = api.MapGroup("").RequirePropertyRoles(PropertyRoleSets.AnyMember);

        // Plan 2.6a: card payments moved to CardPaymentEndpoints (the site's own iyzico/PayTR account).
        // Plan section 3: due reminders moved to NotificationEndpoints (based on charges with a balance).

    }

    private static Guid GetUserId(ClaimsPrincipal user)
    {
        var raw = user.FindFirstValue("sub");
        return Guid.TryParse(raw, out var id) ? id : Guid.Empty;
    }

    public sealed record Mt940ImportPayload(Guid FinancialAccountId, string? SourceFileName, string Mt940Content);
}
