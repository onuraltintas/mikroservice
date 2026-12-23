using System.Security.Claims;
using SiteManagement.API.Security;
using SiteManagement.Application.Charges;
using SiteManagement.Infrastructure.Reports;

namespace SiteManagement.API;

/// <summary>Plan section 6: reports for the manager, board and auditors; the budget is set by the manager.</summary>
public static class ReportEndpoints
{
    public sealed record SetBudgetRequest(IReadOnlyList<BudgetLineDto> Lines);

    public static void MapReportEndpoints(this WebApplication app)
    {
        var api = app.MapGroup("/api/site-management/v1/properties/{propertyId:guid}")
            .RequireAuthorization("SiteManagement")
            .AddEndpointFilter(async (context, next) =>
            {
                try { return await next(context); }
                catch (FinanceRuleException ex) { return Results.BadRequest(new { code = ex.Code, message = ex.Message }); }
            });
        var readers = api.MapGroup("").RequirePropertyRoles(PropertyRoleSets.Oversight);
        var managers = api.MapGroup("").RequirePropertyRoles(PropertyRoleSets.Manager);

        readers.MapGet("/reports/income-expense", async (Guid propertyId, DateOnly? from, DateOnly? to, TimeProvider time, ReportOperations ops, CancellationToken ct) =>
        {
            var (f, t) = Range(from, to, time);
            return Results.Ok(await ops.IncomeExpenseAsync(propertyId, f, t, ct));
        });
        readers.MapGet("/reports/trial-balance", async (Guid propertyId, DateOnly? from, DateOnly? to, TimeProvider time, ReportOperations ops, CancellationToken ct) =>
        {
            var (f, t) = Range(from, to, time);
            return Results.Ok(await ops.TrialBalanceAsync(propertyId, f, t, ct));
        });
        readers.MapGet("/reports/budget-actual", async (Guid propertyId, int? year, TimeProvider time, ReportOperations ops, CancellationToken ct) =>
        {
            var today = Today(time);
            return Results.Ok(await ops.BudgetActualAsync(propertyId, year ?? today.Year, today, ct));
        });
        readers.MapGet("/reports/expenses", async (Guid propertyId, DateOnly? from, DateOnly? to, bool? hasDocument, TimeProvider time, ReportOperations ops, CancellationToken ct) =>
        {
            var (f, t) = Range(from, to, time);
            return Results.Ok(await ops.ExpensesAsync(propertyId, f, t, hasDocument, ct));
        });
        readers.MapGet("/reports/reversals", async (Guid propertyId, DateOnly? from, DateOnly? to, TimeProvider time, ReportOperations ops, CancellationToken ct) =>
        {
            var (f, t) = Range(from, to, time);
            return Results.Ok(await ops.ReversalsAsync(propertyId, f, t, ct));
        });
        readers.MapGet("/reports/{kind}/xlsx", async (Guid propertyId, string kind, DateOnly? from, DateOnly? to, TimeProvider time, ReportOperations ops, CancellationToken ct) =>
        {
            var (f, t) = Range(from, to, time);
            var (bytes, name) = await ops.ExcelAsync(propertyId, kind, f, t, ct);
            return Results.File(bytes, "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", name);
        });
        // 23.12.2026: the income and expense report for the board and the general assembly.
        readers.MapGet("/reports/board", async (Guid propertyId, DateOnly? from, DateOnly? to, TimeProvider time, ReportOperations ops, CancellationToken ct) =>
        {
            var (f, t) = Range(from, to, time);
            return Results.Ok(await ops.BoardReportAsync(propertyId, f, t, ct));
        });
        readers.MapGet("/reports/board/pdf", async (Guid propertyId, DateOnly? from, DateOnly? to, TimeProvider time, ReportOperations ops, CancellationToken ct) =>
        {
            var (f, t) = Range(from, to, time);
            var bytes = BoardReportPdf.Build(await ops.BoardReportAsync(propertyId, f, t, ct));
            return Results.File(bytes, "application/pdf", $"gelir-gider-raporu-{f:yyyyMMdd}-{t:yyyyMMdd}.pdf");
        });
        readers.MapGet("/reports/audit/pdf", async (Guid propertyId, DateOnly? from, DateOnly? to, TimeProvider time, ReportOperations ops, CancellationToken ct) =>
        {
            var (f, t) = Range(from, to, time);
            var bytes = AuditReportPdf.Build(await ops.AuditPackAsync(propertyId, f, t, ct));
            return Results.File(bytes, "application/pdf", $"denetim-raporu-{f:yyyyMMdd}-{t:yyyyMMdd}.pdf");
        });

        readers.MapGet("/budgets/{year:int}", async (Guid propertyId, int year, ReportOperations ops, CancellationToken ct) =>
            Results.Ok(await ops.GetBudgetAsync(propertyId, year, ct)));
        managers.MapPut("/budgets/{year:int}", async (Guid propertyId, int year, SetBudgetRequest request, ClaimsPrincipal user, TimeProvider time,
            ReportOperations ops, CancellationToken ct) =>
            Results.Ok(await ops.SetBudgetAsync(propertyId, year, request.Lines ?? [], UserId(user), time.GetUtcNow(), ct)));
    }

    private static DateOnly Today(TimeProvider time) =>
        DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(time.GetUtcNow(), TimeZoneInfo.FindSystemTimeZoneById("Europe/Istanbul")).DateTime);

    /// <summary>Default: from 1 January of this year to today.</summary>
    private static (DateOnly From, DateOnly To) Range(DateOnly? from, DateOnly? to, TimeProvider time)
    {
        var today = Today(time);
        var t = to ?? today;
        return (from ?? new DateOnly(t.Year, 1, 1), t);
    }

    private static Guid UserId(ClaimsPrincipal user) => Guid.TryParse(user.FindFirstValue("sub"), out var id) ? id : Guid.Empty;
}
