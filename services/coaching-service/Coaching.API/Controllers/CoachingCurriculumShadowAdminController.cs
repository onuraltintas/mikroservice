using Asp.Versioning;
using Coaching.Infrastructure.Catalogs;
using EduPlatform.Shared.Contracts.Authorization;
using EduPlatform.Shared.Security.Authorization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Coaching.API.Controllers;

/// <summary>
/// ADR-003, step 3 (shadow mode): the results of comparing Koçluk's catalog with the curriculum service, and a run on demand.
/// The comparison only reads; it never changes the catalog.
/// </summary>
[ApiController]
[ApiVersion(1.0)]
[Authorize]
[HasPermission(PlatformPermissions.Coaching.ContentManage)]
[MfaCategory(MfaOperationCategories.Coaching)]
[Route("api/coaching-admin/curriculum-shadow")]
public sealed class CoachingCurriculumShadowAdminController(CurriculumShadowProcessor processor) : ControllerBase
{
    [HttpGet("runs")]
    public async Task<IActionResult> List([FromQuery] int? limit, CancellationToken ct) =>
        Ok(new { success = true, data = await processor.ListAsync(limit ?? 50, ct) });

    [HttpPost("runs")]
    public async Task<IActionResult> Run(CancellationToken ct) =>
        Ok(new { success = true, data = await processor.RunAsync(ct) });
}
