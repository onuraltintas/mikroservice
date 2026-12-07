using Asp.Versioning;
using Coaching.Application.StudyPlanning;
using EduPlatform.Shared.Curriculum;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Coaching.API.Controllers;

/// <summary>
/// The target search of students and coaches. ADR-003 B3.2b: the catalog and its search (filters, facets, Turkish folding)
/// belong to the curriculum service; Koçluk keeps the route, the roles and the rate limit, and the answer's shape.
/// </summary>
[ApiController,ApiVersion(1.0)]
[Authorize(Roles="Student,Teacher,InstitutionAdmin,InstitutionOwner")]
[EnableRateLimiting("target-catalog-search")]
[Route("api/coaching/study-planning/targets/admissions")]
public sealed class TargetAdmissionsController(ICurriculumClient curriculum):ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> Search([FromQuery] CurriculumAdmissionFilter filter, CancellationToken ct)
    {
        try
        {
            var page = await curriculum.SearchAdmissionsAsync(filter, ct);
            return Ok(new { success = true, data = new TargetSearchPage<CurriculumAdmission>(page.Items, page.Total, page.Page, page.PageSize) });
        }
        catch (CurriculumRejectedException) { return BadRequest(new { success = false, message = "Hedef katalog filtrelerini kontrol edin." }); }
    }

    [HttpGet("filters")]
    public async Task<IActionResult> Filters([FromQuery] CurriculumAdmissionFilter filter, CancellationToken ct = default)
    {
        try { return Ok(new { success = true, data = await curriculum.AdmissionFacetsAsync(filter, ct) }); }
        catch (CurriculumRejectedException) { return BadRequest(new { success = false, message = "Sınav ve veri yılını kontrol edin." }); }
    }
}
