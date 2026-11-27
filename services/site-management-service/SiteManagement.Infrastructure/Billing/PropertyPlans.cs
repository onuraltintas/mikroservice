using System.Net;
using System.Net.Http.Json;
using EduPlatform.Shared.Contracts.Billing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using SiteManagement.Application.Charges;

namespace SiteManagement.Infrastructure.Billing;

/// <summary>What the billing service says about a site owner's "site-management.property" entitlement.</summary>
public sealed record SiteBillingPlan(bool RequireSubscription, int? UnitLimit, DateTimeOffset? EndsAt)
{
    public static readonly SiteBillingPlan Open = new(false, null, null);
}

/// <summary>
/// Asks the billing service (when Billing:Enabled) as Kurs Yönetimi does: an answer is used for a minute; if billing
/// cannot be reached the last answer of the past day stands, and an owner never asked about is not limited.
/// </summary>
public sealed class SiteBillingPlans(HttpClient httpClient, IConfiguration configuration, IMemoryCache cache, TimeProvider clock, ILogger<SiteBillingPlans> logger)
{
    public const string PropertyEntitlement = "site-management.property";
    private readonly string baseUrl = configuration["Services:BillingService"] ?? "http://localhost:5006";
    private readonly string? serviceApiKey = configuration["INTERNAL_SERVICE_API_KEY"] ?? configuration["Internal:ServiceApiKey"];

    public bool Enabled { get; } = configuration.GetValue("Billing:Enabled", false);

    public static SiteBillingPlan Decide(BillingProductAccessResponse? access, DateTime utcNow)
    {
        if (access is not { RequireSubscription: true }) return SiteBillingPlan.Open;
        var current = (access.Entitlements ?? []).Where(e => e.Key == PropertyEntitlement && e.EndsAt > utcNow).ToArray();
        if (current.Length == 0) return new SiteBillingPlan(true, null, null);
        int? limit = current.Any(e => e.LimitValue is null) ? null : current.Max(e => e.LimitValue);
        return new SiteBillingPlan(true, limit, new DateTimeOffset(DateTime.SpecifyKind(current.Max(e => e.EndsAt), DateTimeKind.Utc)));
    }

    public async Task<SiteBillingPlan> GetAsync(Guid ownerUserId, CancellationToken ct)
    {
        if (cache.TryGetValue($"site-plan:{ownerUserId:N}", out SiteBillingPlan? fresh) && fresh is not null) return fresh;
        if (string.IsNullOrWhiteSpace(serviceApiKey)) throw new InvalidOperationException("Internal service API key is not configured.");
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get,
                $"{baseUrl.TrimEnd('/')}/internal/billing/v1/entitlements?userId={ownerUserId:D}&product={BillingProductCodes.SiteManagement}");
            request.Headers.Add("X-Internal-Service-Key", serviceApiKey);
            using var response = await httpClient.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
            BillingProductAccessResponse? access = null;
            if (response.StatusCode != HttpStatusCode.NotFound)
            {
                response.EnsureSuccessStatusCode();
                access = await response.Content.ReadFromJsonAsync<BillingProductAccessResponse>(cancellationToken: ct)
                    ?? throw new HttpRequestException("The billing service returned an empty answer.");
            }
            var plan = Decide(access, clock.GetUtcNow().UtcDateTime);
            cache.Set($"site-plan:{ownerUserId:N}", plan, TimeSpan.FromMinutes(1));
            cache.Set($"site-plan-last:{ownerUserId:N}", plan, TimeSpan.FromHours(24));
            return plan;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException && !ct.IsCancellationRequested)
        {
            if (cache.TryGetValue($"site-plan-last:{ownerUserId:N}", out SiteBillingPlan? last) && last is not null)
            {
                logger.LogWarning(ex, "The billing service could not be asked; the last known site plan is used.");
                return last;
            }
            logger.LogError(ex, "The billing service could not be asked and nothing is remembered; the site is not limited.");
            return SiteBillingPlan.Open;
        }
    }
}

public enum PropertyPlanStatus
{
    Open = 0,
    Trial = 1,
    Active = 2,
    Expired = 3
}

public sealed record PropertyPlanDto(PropertyPlanStatus Status, string Source, string? PlanName, DateTimeOffset? EndsAtUtc, int? UnitLimit, int UnitCount)
{
    public bool CanWrite => Status != PropertyPlanStatus.Expired;
    public int? UnitsLeft => UnitLimit is { } limit ? Math.Max(0, limit - UnitCount) : null;
}

/// <summary>
/// Plan section 8: a site's plan. In order: a plan the system admin gave by hand, the free trial, the billing service.
/// Without the billing service a site with neither an admin plan nor a trial date is not limited (sites made before
/// plans existed). When the plan has ended the site is read-only for its management; residents keep paying and asking.
/// </summary>
public sealed class PropertyPlans(SiteManagementDbContext db, SiteBillingPlans billing, TimeProvider clock)
{
    public async Task<PropertyPlanDto> GetAsync(Guid propertyId, CancellationToken ct)
    {
        var p = await db.Properties.AsNoTracking().Where(x => x.Id == propertyId)
            .Select(x => new { x.PlanName, x.UnitCapacityLimit, x.PlanEndsAtUtc, x.TrialEndsAtUtc, x.BillingOwnerUserId }).FirstAsync(ct);
        var units = await db.Units.CountAsync(u => u.PropertyId == propertyId && u.IsActive, ct);
        var now = clock.GetUtcNow();
        if (p.PlanEndsAtUtc is { } admin && admin > now)
            return new(PropertyPlanStatus.Active, "Admin", p.PlanName, admin, p.UnitCapacityLimit, units);
        if (p.TrialEndsAtUtc is { } trial && trial > now)
            return new(PropertyPlanStatus.Trial, "Trial", "Deneme", trial, p.UnitCapacityLimit, units);
        if (billing.Enabled && p.BillingOwnerUserId is { } owner)
        {
            var plan = await billing.GetAsync(owner, ct);
            if (!plan.RequireSubscription) return new(PropertyPlanStatus.Open, "Billing", null, null, null, units);
            return plan.EndsAt is { } ends
                ? new(PropertyPlanStatus.Active, "Billing", p.PlanName, ends, plan.UnitLimit, units)
                : new(PropertyPlanStatus.Expired, "Billing", p.PlanName, p.PlanEndsAtUtc ?? p.TrialEndsAtUtc, plan.UnitLimit, units);
        }
        if (p.PlanEndsAtUtc is null && p.TrialEndsAtUtc is null) return new(PropertyPlanStatus.Open, "None", p.PlanName, null, null, units);
        return new(PropertyPlanStatus.Expired, p.PlanEndsAtUtc is null ? "Trial" : "Admin", p.PlanName,
            new[] { p.PlanEndsAtUtc, p.TrialEndsAtUtc }.Max(), p.UnitCapacityLimit, units);
    }

    /// <summary>Throws when <paramref name="adding"/> more units would pass the plan's limit or the plan has ended.</summary>
    public async Task EnsureUnitsAsync(Guid propertyId, int adding, CancellationToken ct)
    {
        var plan = await GetAsync(propertyId, ct);
        if (!plan.CanWrite) throw new FinanceRuleException("Plan.Expired", "Aboneliğinizin süresi doldu; site salt okunur. Planınızı yenileyin.");
        if (plan.UnitLimit is { } limit && plan.UnitCount + adding > limit)
            throw new FinanceRuleException("Plan.UnitLimit", $"Planınız en çok {limit} daireye izin veriyor (şu an {plan.UnitCount}). Daha büyük bir plana geçin.");
    }
}
