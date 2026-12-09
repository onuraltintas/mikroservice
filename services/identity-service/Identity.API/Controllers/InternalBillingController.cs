using EduPlatform.Shared.Contracts.Billing;
using Identity.Application.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Identity.API.Controllers;

/// <summary>What the billing service ("Abonelik ve Ödeme") asks Identity: which institutions a user may buy for.</summary>
[ApiController]
[ApiVersion(1.0)]
[Route("api/internal/billing")]
public sealed class InternalBillingController(IInstitutionRepository institutions) : ControllerBase
{
    [HttpGet("administered-institutions")]
    [AllowAnonymous]
    [InternalServiceKey]
    public async Task<IActionResult> AdministeredInstitutions([FromQuery] Guid userId, CancellationToken cancellationToken) =>
        userId == Guid.Empty
            ? BadRequest()
            : Ok(new BillingInstitutionsResponse(await institutions.GetAdministeredInstitutionsAsync(userId, cancellationToken)));

    /// <summary>The institution of a student's profile: maxöğren's study helper reads its AI setting and masks the school name.</summary>
    [HttpGet("student-institutions")]
    [AllowAnonymous]
    [InternalServiceKey]
    public async Task<IActionResult> StudentInstitutions([FromQuery] Guid userId, CancellationToken cancellationToken) =>
        userId == Guid.Empty
            ? BadRequest()
            : Ok(new BillingInstitutionsResponse(await institutions.GetStudentInstitutionsAsync(userId, cancellationToken)));

    /// <summary>ADR-004 L3.3: the institutions a teacher works in, so maxöğren gives seats from the institution's package.</summary>
    [HttpGet("teaching-institutions")]
    [AllowAnonymous]
    [InternalServiceKey]
    public async Task<IActionResult> TeachingInstitutions([FromQuery] Guid userId, CancellationToken cancellationToken) =>
        userId == Guid.Empty
            ? BadRequest()
            : Ok(new BillingInstitutionsResponse(await institutions.GetTeachingInstitutionsAsync(userId, cancellationToken)));
}
