using Coaching.API.Controllers;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.Mvc;

namespace Identity.API.IntegrationTests;

public sealed class CoachingTargetSearchApiTests
{
    [Fact]
    public void AdmissionApiRequiresSignedInCoachingUsersAndBoundsSearchTraffic()
    {
        var type = typeof(TargetAdmissionsController);
        Assert.Equal("Student,Teacher,InstitutionAdmin,InstitutionOwner", Assert.Single(type.GetCustomAttributes(typeof(AuthorizeAttribute), false).Cast<AuthorizeAttribute>()).Roles);
        Assert.Equal("api/coaching/study-planning/targets/admissions", Assert.Single(type.GetCustomAttributes(typeof(RouteAttribute), false).Cast<RouteAttribute>()).Template);
        Assert.Equal("target-catalog-search", Assert.Single(type.GetCustomAttributes(typeof(EnableRateLimitingAttribute), false).Cast<EnableRateLimitingAttribute>()).PolicyName);
    }

    // ADR-003 B3.2b: the filter rules moved with the search to the curriculum service (Curriculum.IntegrationTests/TargetAdmissionSearchTests).
}
