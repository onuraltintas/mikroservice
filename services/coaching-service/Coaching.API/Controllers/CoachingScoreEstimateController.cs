using System.Text;
using Asp.Versioning;
using Coaching.Infrastructure.Management;
using EduPlatform.Shared.Contracts.Authorization;
using EduPlatform.Shared.Kernel.Exceptions;
using EduPlatform.Shared.Security.Authorization;
using EduPlatform.Shared.Security.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Coaching.API.Controllers;

/// <summary>Roadmap O5: LGS and YKS score and rank estimates for a student, their parents and their teachers.</summary>
[ApiController]
[ApiVersion(1.0)]
[Authorize(Roles = "Student,Parent,Teacher,InstitutionAdmin,InstitutionOwner,SystemAdmin")]
[Route("api/coaching/students")]
public sealed class CoachingScoreEstimateController(CoachingScoreEstimateService estimates, ICurrentUserService actor) : ControllerBase
{
    [HttpGet("me/score-estimate"), Authorize(Roles = "Student")]
    public async Task<IActionResult> Mine([FromQuery] decimal? diplomaGrade, CancellationToken ct) =>
        Ok(await estimates.EstimateAsync(UserId, UserId, diplomaGrade, ct));

    [HttpGet("{studentId:guid}/score-estimate")]
    public async Task<IActionResult> ForStudent(Guid studentId, [FromQuery] decimal? diplomaGrade, CancellationToken ct) =>
        Ok(await estimates.EstimateAsync(UserId, studentId, diplomaGrade, ct));

    private Guid UserId => actor.UserId ?? throw new BusinessRuleException("Authorization.Forbidden", "Oturum açın.");
}

// ADR-003 B3.2: the yearly score models are managed in the curriculum service ("Müfredat > Hedefler ve puan modelleri").
