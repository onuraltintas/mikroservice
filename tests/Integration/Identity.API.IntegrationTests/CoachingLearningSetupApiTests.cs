using Coaching.API.Controllers;
using Coaching.Application.Authorization;
using Coaching.Application.StudyPlanning;
using Coaching.Domain.Entities;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Identity.API.IntegrationTests;

public sealed class CoachingLearningSetupApiTests
{
    [Fact]
    public async Task OwnSetupEndpoints_DoNotAcceptStudentId_AndMapValidationAndConflict()
    {
        await using var f = await CoachingLearningSetupTests.Fixture.Create();
        await f.Grade(8);
        var controller = new LearningSetupController(f.Service);
        Assert.Equal("Student", typeof(LearningSetupController).GetCustomAttributes(typeof(AuthorizeAttribute), true).Cast<AuthorizeAttribute>().Single().Roles);
        Assert.IsType<OkObjectResult>(await controller.Get(default));
        Assert.IsType<BadRequestObjectResult>(await controller.Save(new(null, 2026, LearningPurpose.Yks, null, null, null, [], [], false), default));
        Assert.IsType<OkObjectResult>(await controller.Save(new(null, 2026, LearningPurpose.Lgs, 2027, null, null, [], [], false), default));
        Assert.IsType<ConflictObjectResult>(await controller.Save(new(null, 2026, LearningPurpose.Lgs, 2027, null, null, [], [], false), default));
        f.Actor.Roles = ["Teacher"];
        Assert.Equal(403, Assert.IsType<ObjectResult>(await controller.Get(default)).StatusCode);
    }
    // ADR-003 B4a: curriculum versions are managed in the curriculum service (its own tests); Koçluk's endpoints are removed.
}
