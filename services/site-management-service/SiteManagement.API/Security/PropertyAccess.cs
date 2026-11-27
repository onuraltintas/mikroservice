using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using SiteManagement.Domain;
using SiteManagement.Infrastructure;

namespace SiteManagement.API.Security;

/// <summary>
/// Role sets of the property (site) endpoints. Plan 27.11.2026, section 1: the role always comes from the
/// server-side membership; a client cannot choose it.
/// </summary>
public static class PropertyRoleSets
{
    public static readonly PropertyRole[] Manager = [PropertyRole.PropertyManager];

    /// <summary>Reads the books and reports: manager, board and auditor. The auditor never writes.</summary>
    public static readonly PropertyRole[] Oversight = [PropertyRole.PropertyManager, PropertyRole.BoardMember, PropertyRole.Auditor];

    /// <summary>Day-to-day building work: manager and staff (doorkeeper, security, reception).</summary>
    public static readonly PropertyRole[] Operations = [PropertyRole.PropertyManager, PropertyRole.Staff];

    /// <summary>Structure (blocks, units, residents): oversight and staff.</summary>
    public static readonly PropertyRole[] StructureReaders =
        [PropertyRole.PropertyManager, PropertyRole.BoardMember, PropertyRole.Auditor, PropertyRole.Staff];

    public static readonly PropertyRole[] Residents = [PropertyRole.ResidentOwner, PropertyRole.ResidentTenant];

    public static readonly PropertyRole[] AnyMember = Enum.GetValues<PropertyRole>();
}

/// <summary>Endpoint metadata: the roles an endpoint under /properties/{propertyId} requires.</summary>
public sealed record PropertyAccessMetadata(IReadOnlyList<PropertyRole> AllowedRoles);

/// <summary>The caller's roles in the property of the current request (set by <see cref="PropertyAccessFilter"/>).</summary>
public sealed record PropertyAccessContext(Guid PropertyId, Guid UserId, bool IsSystemAdmin, IReadOnlyList<PropertyRole> Roles)
{
    public const string ItemKey = "SiteManagement.PropertyAccess";

    public bool Has(params PropertyRole[] roles) => IsSystemAdmin || Roles.Any(roles.Contains);

    /// <summary>A resident (owner or tenant) without any management or staff role.</summary>
    public bool IsResidentOnly => !IsSystemAdmin
        && Roles.All(role => role is PropertyRole.ResidentOwner or PropertyRole.ResidentTenant);

    public static PropertyAccessContext Get(HttpContext http) =>
        http.Items[ItemKey] as PropertyAccessContext
        ?? throw new InvalidOperationException("The endpoint has no property access filter.");
}

/// <summary>
/// Review K1 (27.11.2026): every /properties/{propertyId} endpoint checks that the caller has an active membership
/// with one of the allowed roles. Anyone else gets 404, so the property's existence is not revealed.
/// SystemAdmin passes (the admin panel is fully authorised; plan section 4).
/// </summary>
public sealed class PropertyAccessFilter(IReadOnlyList<PropertyRole> allowed) : IEndpointFilter
{
    public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        var http = context.HttpContext;
        if (!http.Request.RouteValues.TryGetValue("propertyId", out var raw) || !Guid.TryParse(raw?.ToString(), out var propertyId))
            return Results.NotFound();

        if (!Guid.TryParse(http.User.FindFirstValue("sub"), out var userId) || userId == Guid.Empty)
            return Results.Unauthorized();

        var db = http.RequestServices.GetRequiredService<SiteManagementDbContext>();
        var isAdmin = http.User.IsInRole("SystemAdmin");
        if (isAdmin)
        {
            if (!await db.Properties.AsNoTracking().AnyAsync(p => p.Id == propertyId, http.RequestAborted))
                return Results.NotFound();
            http.Items[PropertyAccessContext.ItemKey] = new PropertyAccessContext(propertyId, userId, true, []);
            return await next(context);
        }

        var roles = await db.PropertyMemberships.AsNoTracking()
            .Where(m => m.PropertyId == propertyId && m.IdentityUserId == userId && m.IsActive
                && m.Property!.Status == PropertyStatus.Active)
            .Select(m => m.Role)
            .ToListAsync(http.RequestAborted);

        if (!roles.Any(allowed.Contains))
            return Results.NotFound();

        // Plan section 8: when the site's plan has ended, management cannot change anything; residents still can.
        if (!HttpMethods.IsGet(http.Request.Method) && !HttpMethods.IsHead(http.Request.Method)
            && !allowed.Any(r => r is PropertyRole.ResidentOwner or PropertyRole.ResidentTenant))
        {
            var plan = await http.RequestServices.GetRequiredService<SiteManagement.Infrastructure.Billing.PropertyPlans>().GetAsync(propertyId, http.RequestAborted);
            if (!plan.CanWrite)
                return Results.Json(new { code = "Plan.Expired", message = "Aboneliğinizin süresi doldu; site salt okunur. Planınızı yenileyin." },
                    statusCode: StatusCodes.Status402PaymentRequired);
        }

        http.Items[PropertyAccessContext.ItemKey] = new PropertyAccessContext(propertyId, userId, false, roles);
        return await next(context);
    }
}

public static class PropertyAccessExtensions
{
    /// <summary>Requires an active membership in the route's property with one of <paramref name="roles"/>.</summary>
    public static TBuilder RequirePropertyRoles<TBuilder>(this TBuilder builder, params PropertyRole[] roles)
        where TBuilder : IEndpointConventionBuilder
    {
        builder.WithMetadata(new PropertyAccessMetadata(roles));
        builder.AddEndpointFilter(new PropertyAccessFilter(roles));
        return builder;
    }

    /// <summary>Review: an account id sent by a client must belong to the route's property.</summary>
    public static Task<bool> AccountBelongsAsync(this PropertyAccessContext access, SiteManagementDbContext db, Guid accountId, CancellationToken ct) =>
        db.FinancialAccounts.AsNoTracking().AnyAsync(a => a.Id == accountId && a.PropertyId == access.PropertyId, ct);

    /// <summary>
    /// A resident acts only on a unit where they have an active occupancy; managers and staff on any unit of
    /// the property. A unit of another property is never accepted.
    /// </summary>
    public static async Task<bool> CanActOnUnitAsync(
        this PropertyAccessContext access, SiteManagementDbContext db, Guid? unitId, CancellationToken ct)
    {
        if (unitId is null || unitId == Guid.Empty)
            return !access.IsResidentOnly;

        if (!await db.Units.AsNoTracking().AnyAsync(u => u.Id == unitId && u.PropertyId == access.PropertyId && u.IsActive, ct))
            return false;

        if (!access.IsResidentOnly)
            return true;

        return await db.UnitOccupancies.AsNoTracking().AnyAsync(o =>
            o.PropertyId == access.PropertyId && o.UnitId == unitId && o.IdentityUserId == access.UserId && o.IsActive, ct);
    }
}
