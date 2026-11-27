using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using SiteManagement.Application;
using SiteManagement.API.Security;
using SiteManagement.Infrastructure;

namespace SiteManagement.API;

public static class Phase2FinanceEndpoints
{
    public static void MapPhase2FinanceEndpoints(this WebApplication app)
    {
        var api = app.MapGroup("/api/site-management/v1/properties/{propertyId:guid}")
            .RequireAuthorization("SiteManagement");
        var readers = api.MapGroup("").RequirePropertyRoles(PropertyRoleSets.Oversight);
        var managers = api.MapGroup("").RequirePropertyRoles(PropertyRoleSets.Manager);

        readers.MapGet("/finance/summary", async (
            Guid propertyId,
            ISiteManagementFinanceOperations finance,
            CancellationToken ct) =>
            Results.Ok(await finance.GetFinanceSummaryAsync(propertyId, ct)));

        managers.MapPost("/assessments/preview", async (
            Guid propertyId,
            AssessmentPreviewRequest request,
            ISiteManagementFinanceOperations finance,
            CancellationToken ct) =>
            Results.Ok(await finance.PreviewAssessmentAsync(propertyId, request, ct)));

        managers.MapPost("/assessments/commit", async (
            Guid propertyId,
            AssessmentPreviewRequest request,
            ClaimsPrincipal user,
            ISiteManagementFinanceOperations finance,
            CancellationToken ct) =>
        {
            if (request.TotalOrPerUnitAmountMinorUnits <= 0 || string.IsNullOrWhiteSpace(request.Description))
                return Results.BadRequest(new { code = "Assessment.Invalid", message = "Tutar ve açıklama zorunludur." });

            var result = await finance.CommitAssessmentAsync(propertyId, request, GetUserId(user), ct);
            return Results.Ok(result);
        });

        managers.MapPost("/payments/manual", async (
            Guid propertyId,
            RecordManualPaymentRequest request,
            ClaimsPrincipal user,
            HttpContext http,
            SiteManagementDbContext db,
            ISiteManagementFinanceOperations finance,
            CancellationToken ct) =>
        {
            if (request.AmountMinorUnits <= 0)
                return Results.BadRequest(new { code = "Payment.InvalidAmount", message = "Tahsilat tutarı sıfırdan büyük olmalıdır." });
            var access = PropertyAccessContext.Get(http);
            if (!await access.CanActOnUnitAsync(db, request.UnitId, ct) || !await access.AccountBelongsAsync(db, request.FinancialAccountId, ct))
                return Results.BadRequest(new { code = "Payment.InvalidTarget", message = "Daire ya da hesap bu siteye ait değil." });

            var entryId = await finance.RecordManualPaymentAsync(propertyId, request, GetUserId(user), ct);
            return Results.Created($"/api/site-management/v1/properties/{propertyId}/finance/summary", new { ledgerEntryId = entryId });
        });

        managers.MapPost("/ledger/{entryId:guid}/reverse", async (
            Guid propertyId,
            Guid entryId,
            ReverseLedgerPayload payload,
            ClaimsPrincipal user,
            ISiteManagementFinanceOperations finance,
            CancellationToken ct) =>
        {
            var reversalId = await finance.ReverseLedgerEntryAsync(propertyId, entryId, payload.Reason ?? "Düzeltme", GetUserId(user), ct);
            return reversalId is null ? Results.NotFound() : Results.Ok(new { reversalEntryId = reversalId });
        });

        managers.MapPost("/expenses", async (
            Guid propertyId,
            RecordExpenseRequest request,
            ClaimsPrincipal user,
            HttpContext http,
            SiteManagementDbContext db,
            ISiteManagementFinanceOperations finance,
            CancellationToken ct) =>
        {
            if (request.AmountMinorUnits <= 0 || string.IsNullOrWhiteSpace(request.Title) || string.IsNullOrWhiteSpace(request.Category))
                return Results.BadRequest(new { code = "Expense.Invalid", message = "Kategori, başlık ve tutar zorunludur." });
            if (!await PropertyAccessContext.Get(http).AccountBelongsAsync(db, request.FinancialAccountId, ct))
                return Results.BadRequest(new { code = "Expense.InvalidAccount", message = "Hesap bu siteye ait değil." });

            var created = await finance.RecordExpenseAsync(propertyId, request, GetUserId(user), ct);
            return Results.Created($"/api/site-management/v1/properties/{propertyId}/expenses", created);
        });

        readers.MapGet("/expenses", async (
            Guid propertyId,
            bool? hasDocument,
            string? category,
            DateOnly? from,
            DateOnly? to,
            ISiteManagementFinanceOperations finance,
            CancellationToken ct) =>
            Results.Ok(await finance.GetExpensesAsync(propertyId, hasDocument, category, from, to, ct)));

        managers.MapPost("/expenses/{expenseId:guid}/attach-document", async (
            Guid propertyId,
            Guid expenseId,
            ClaimsPrincipal user,
            ISiteManagementFinanceOperations finance,
            CancellationToken ct) =>
        {
            var ok = await finance.AttachExpenseDocumentFlagAsync(propertyId, expenseId, GetUserId(user), ct);
            return ok ? Results.NoContent() : Results.NotFound();
        });

        managers.MapPost("/bank-statements/import", async (
            Guid propertyId,
            ImportBankStatementRequest request,
            ClaimsPrincipal user,
            HttpContext http,
            SiteManagementDbContext db,
            ISiteManagementFinanceOperations finance,
            CancellationToken ct) =>
        {
            if (string.IsNullOrWhiteSpace(request.CsvContent))
                return Results.BadRequest(new { code = "BankStatement.Empty", message = "Ekstre içeriği boş olamaz." });
            if (!await PropertyAccessContext.Get(http).AccountBelongsAsync(db, request.FinancialAccountId, ct))
                return Results.BadRequest(new { code = "BankStatement.InvalidAccount", message = "Hesap bu siteye ait değil." });

            var result = await finance.ImportBankStatementAsync(propertyId, request, GetUserId(user), ct);
            return Results.Ok(result);
        });

        managers.MapPost("/bank-statements/{importId:guid}/apply", async (
            Guid propertyId,
            Guid importId,
            ApplyBankStatementRequest request,
            ClaimsPrincipal user,
            SiteManagementDbContext db,
            ISiteManagementFinanceOperations finance,
            CancellationToken ct) =>
        {
            var targetUnits = request.Selections.Where(s => s.TargetUnitId.HasValue).Select(s => s.TargetUnitId!.Value).Distinct().ToList();
            var known = await db.Units.AsNoTracking().CountAsync(u => targetUnits.Contains(u.Id) && u.PropertyId == propertyId, ct);
            if (known != targetUnits.Count)
                return Results.BadRequest(new { code = "BankStatement.InvalidUnit", message = "Seçilen daire bu siteye ait değil." });
            return Results.Ok(await finance.ApplyBankStatementAsync(propertyId, importId, request, GetUserId(user), ct));
        });
    }

    private static Guid GetUserId(ClaimsPrincipal user)
    {
        var raw = user.FindFirstValue("sub");
        return Guid.TryParse(raw, out var id) ? id : Guid.Empty;
    }

    public sealed record ReverseLedgerPayload(string? Reason);
}
