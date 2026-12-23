using Coaching.Application.Finance;
using Coaching.Domain.Entities;
using Coaching.Infrastructure.Finance;
using EduPlatform.Shared.Security.Authorization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.RateLimiting;

namespace Coaching.API.Controllers;

[ApiController, ApiVersion(1.0), Route("api/coaching/finance/expenses"), Authorize(Roles = "Teacher,InstitutionAdmin,InstitutionOwner")]
public sealed class CoachingExpensesController(CoachingExpenseService expenses) : CoachingFinanceControllerBase
{
    protected override string InvalidMessage => "Gider türü, açıklama, tutar, tarih ve ay sayısı alanlarını kontrol edin.";
    protected override string ChangedMessage => "Gider kaydı değişti. Güncel bilgileri yükleyin.";

    [HttpGet]
    public Task<IActionResult> List([FromQuery, BindRequired] DateOnly fromDate, [FromQuery, BindRequired] DateOnly toDate, CoachingExpenseCategory? category = null,
        int pageNumber = 1, int pageSize = 25, CancellationToken ct = default) => Respond(async () =>
        Ok(new { success = true, data = await expenses.GetAsync(fromDate, toDate, category, pageNumber, pageSize, ct) }));
    [HttpGet("net")]
    public Task<IActionResult> Net(CancellationToken ct) => Respond(async () =>
        Ok(new { success = true, data = await expenses.GetNetAsync(ct) }));
    [HttpPost, MfaCategory(MfaOperationCategories.Coaching), RequestSizeLimit(4096), EnableRateLimiting("study-planning-write")]
    public Task<IActionResult> Create(CoachingExpenseCreate request, CancellationToken ct) => Respond(async () =>
        Ok(new { success = true, data = await expenses.CreateAsync(request, ct) }));
    [HttpPost("{expenseId:guid}/cancel"), MfaCategory(MfaOperationCategories.Coaching), RequestSizeLimit(4096), EnableRateLimiting("study-planning-write")]
    public Task<IActionResult> Cancel(Guid expenseId, CoachingExpenseCancel request, CancellationToken ct) => Respond(async () =>
        Ok(new { success = true, data = new { cancelled = await expenses.CancelAsync(expenseId, request, ct) } }));
}
