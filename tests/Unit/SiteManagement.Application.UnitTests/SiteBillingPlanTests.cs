using EduPlatform.Shared.Contracts.Billing;
using SiteManagement.Infrastructure.Billing;
using Xunit;

namespace SiteManagement.Application.UnitTests;

/// <summary>Plan section 8: what billing's answer means for a site.</summary>
public sealed class SiteBillingPlanTests
{
    private static readonly DateTime Now = new(2026, 11, 28, 12, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void No_subscription_needed_means_open()
    {
        Assert.False(SiteBillingPlans.Decide(null, Now).RequireSubscription);
        Assert.False(SiteBillingPlans.Decide(new BillingProductAccessResponse("site-management", false, null), Now).RequireSubscription);
    }

    [Fact]
    public void Ended_or_other_entitlements_leave_the_site_without_a_plan()
    {
        var plan = SiteBillingPlans.Decide(new BillingProductAccessResponse("site-management", true,
        [
            new BillingGrantedEntitlement(SiteBillingPlans.PropertyEntitlement, 50, Now.AddDays(-1)),
            new BillingGrantedEntitlement("course-management.workspace", 50, Now.AddDays(30))
        ]), Now);
        Assert.True(plan.RequireSubscription);
        Assert.Null(plan.EndsAt);
    }

    [Fact]
    public void Several_plans_give_the_widest_limit_and_the_latest_end()
    {
        var plan = SiteBillingPlans.Decide(new BillingProductAccessResponse("site-management", true,
        [
            new BillingGrantedEntitlement(SiteBillingPlans.PropertyEntitlement, 50, Now.AddDays(10)),
            new BillingGrantedEntitlement(SiteBillingPlans.PropertyEntitlement, 150, Now.AddDays(5))
        ]), Now);
        Assert.Equal(150, plan.UnitLimit);
        Assert.Equal(Now.AddDays(10), plan.EndsAt!.Value.UtcDateTime);

        var unlimited = SiteBillingPlans.Decide(new BillingProductAccessResponse("site-management", true,
            [new BillingGrantedEntitlement(SiteBillingPlans.PropertyEntitlement, null, Now.AddDays(10))]), Now);
        Assert.Null(unlimited.UnitLimit);
    }
}
