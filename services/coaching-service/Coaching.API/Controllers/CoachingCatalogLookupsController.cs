using Asp.Versioning;
using EduPlatform.Shared.Curriculum;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Coaching.API.Controllers;

[ApiController, ApiVersion(1.0), Authorize]
[Route("api/coaching/catalog/exams")]
public sealed class CoachingCatalogLookupsController(ICurriculumClient curriculum) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> Exams(CancellationToken ct)
    {
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, Coaching.Domain.CoachingTime.Turkey));
        // ADR-003 B3.3: the exams and their sessions are the curriculum service's.
        var sessions = await curriculum.ListExamSessionsAsync(ct);
        return Ok(new { success=true, data=(await curriculum.ListExamsAsync(ct))
            .OrderBy(x => x.DisplayOrder).ThenBy(x => x.Name).Select(x =>
            {
                var own = sessions.Where(s => s.ExamId == x.Id).OrderBy(s => s.Date).ToArray();
                return new { x.Id,x.Code,x.Name,x.IsActive,
                    // KM1: ExamDate is now the next upcoming session (else the latest one); Sessions lists them all.
                    ExamDate = own.Where(s => s.Date > today).Select(s => (DateOnly?)s.Date).Min() ?? own.Select(s => (DateOnly?)s.Date).Max(),
                    Sessions = own.Select(s => new { s.Id, s.Date, s.Label, s.ApplicationStart, s.ApplicationEnd }).ToArray() };
            }).ToArray() });
    }
}
