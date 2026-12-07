using Asp.Versioning;
using Coaching.Application.CatalogAdministration;
using Coaching.Infrastructure.Catalogs;
using EduPlatform.Shared.Contracts.Authorization;
using EduPlatform.Shared.Kernel.Exceptions;
using EduPlatform.Shared.Security.Authorization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using System.Security.Claims;

namespace Coaching.API.Controllers;

/// <summary>
/// ADR-003, step 4a: Koçluk's place in the curriculum service's change feed. Applying starts only after a matching shadow
/// run; an admin can also apply the waiting change sets at once.
/// </summary>
[ApiController]
[ApiVersion(1.0)]
[Authorize]
[HasPermission(PlatformPermissions.Coaching.ContentManage)]
[MfaCategory(MfaOperationCategories.Coaching)]
[Route("api/coaching-admin/curriculum-sync")]
public sealed class CoachingCurriculumSyncAdminController(CurriculumSyncProcessor processor) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> Status(CancellationToken ct) => Ok(new { success = true, data = await processor.StatusAsync(ct) });

    [HttpPost("start")]
    [RequestSizeLimit(1024)]
    public async Task<IActionResult> Start([FromBody] CurriculumSyncStartRequest request, CancellationToken ct)
    {
        try
        {
            var user = Guid.TryParse(User.FindFirstValue("sub") ?? User.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : (Guid?)null;
            return Ok(new { success = true, data = await processor.StartAsync(request.Sequence, user, ct) });
        }
        catch (BusinessRuleException error) { return Conflict(new { success = false, code = error.Code, message = error.Message }); }
    }

    [HttpPost("apply")]
    public async Task<IActionResult> Apply(CancellationToken ct) => Ok(new { success = true, data = await processor.ApplyPendingAsync(ct) });
}
