using Coaching.Infrastructure.StudyPlanning;
using EduPlatform.Shared.Kernel.Exceptions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Coaching.API.Controllers;

public sealed record CoachingCurriculumUsageRequest(IReadOnlyList<Guid>? Ids);

/// <summary>
/// ADR-003 A4 (09.12.2026): the panel's Müfredat section asks how many students' plans use a curriculum record before it
/// deactivates or moves it. Read only; the curriculum itself is managed in the curriculum service.
/// </summary>
[ApiController, ApiVersion(1.0), Authorize(Roles = "SystemAdmin"), Route("api/coaching-admin/curriculum-usage")]
public sealed class CoachingCurriculumUsageController(CoachingCurriculumUsageReader reader) : ControllerBase
{
    [HttpPost]
    public async Task<IActionResult> Usage([FromBody] CoachingCurriculumUsageRequest request, CancellationToken ct)
    {
        try { return Ok(new { success = true, data = await reader.ReadAsync(request?.Ids, ct) }); }
        catch (BusinessRuleException e) { return BadRequest(new { success = false, code = e.Code, message = e.Message }); }
    }
}
