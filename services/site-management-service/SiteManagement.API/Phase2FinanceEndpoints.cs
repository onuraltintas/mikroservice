using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using SiteManagement.Application;
using SiteManagement.API.Security;
using SiteManagement.Infrastructure;
using SiteManagement.Infrastructure.Charges;
using SiteManagement.Application.Charges;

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

        // Plan 2: single and bulk charges moved to ChargeEndpoints (/charges, /charges/preview).

        managers.MapPost("/payments/manual", async (
            Guid propertyId,
            RecordManualPaymentRequest request,
            ClaimsPrincipal user,
            HttpContext http,
            SiteManagementDbContext db,
            ChargeOperations charges,
            CancellationToken ct) =>
        {
            if (request.AmountMinorUnits <= 0)
                return Results.BadRequest(new { code = "Payment.InvalidAmount", message = "Tahsilat tutarı sıfırdan büyük olmalıdır." });
            var access = PropertyAccessContext.Get(http);
            if (!await access.CanActOnUnitAsync(db, request.UnitId, ct) || !await access.AccountBelongsAsync(db, request.FinancialAccountId, ct))
                return Results.BadRequest(new { code = "Payment.InvalidTarget", message = "Daire ya da hesap bu siteye ait değil." });

            // Plan 2.4: a payment is allocated to the unit's charges and gets a receipt number.
            try
            {
                var result = await charges.RecordPaymentAsync(propertyId, new RecordPaymentRequest(request.UnitId, request.FinancialAccountId,
                    request.PaymentMethod, request.AmountMinorUnits, request.PaymentDate, request.Description), GetUserId(user), ct);
                return Results.Created($"/api/site-management/v1/properties/{propertyId}/finance/summary", new { ledgerEntryId = result.LedgerEntryId, result.ReceiptNumber, result.Allocations, result.CreditMinorUnits });
            }
            catch (FinanceRuleException ex) { return Results.BadRequest(new { code = ex.Code, message = ex.Message }); }
        });

        managers.MapPost("/ledger/{entryId:guid}/reverse", async (
            Guid propertyId,
            Guid entryId,
            ReverseLedgerPayload payload,
            ClaimsPrincipal user,
            SiteManagementDbContext db,
            ChargeOperations charges,
            ISiteManagementFinanceOperations finance,
            CancellationToken ct) =>
        {
            // Payments and charges are reversed by their own rules (allocations are released, charges cancelled).
            var entry = await db.LedgerEntries.AsNoTracking().FirstOrDefaultAsync(e => e.Id == entryId && e.PropertyId == propertyId, ct);
            if (entry is null) return Results.NotFound();
            try
            {
                if (entry.EntryType == SiteManagement.Domain.LedgerEntryType.PaymentCredit)
                {
                    await charges.ReversePaymentAsync(propertyId, entryId, payload.Reason ?? "Düzeltme", GetUserId(user), ct);
                    return Results.NoContent();
                }
                var chargeId = await db.Charges.Where(c => c.LedgerEntryId == entryId).Select(c => (Guid?)c.Id).FirstOrDefaultAsync(ct);
                if (chargeId is { } id)
                {
                    await charges.CancelChargeAsync(propertyId, id, payload.Reason ?? "Düzeltme", GetUserId(user), ct);
                    return Results.NoContent();
                }
            }
            catch (FinanceRuleException ex) { return Results.BadRequest(new { code = ex.Code, message = ex.Message }); }
            var reversalId = await finance.ReverseLedgerEntryAsync(propertyId, entryId, payload.Reason ?? "Düzeltme", GetUserId(user), ct);
            return reversalId is null ? Results.NotFound() : Results.Ok(new { reversalEntryId = reversalId });
        });

        managers.MapPost("/expenses", async (
            Guid propertyId,
            RecordExpenseRequest request,
            ClaimsPrincipal user,
            HttpContext http,
            SiteManagementDbContext db,
            ChargeOperations charges,
            ISiteManagementFinanceOperations finance,
            CancellationToken ct) =>
        {
            if (request.AmountMinorUnits <= 0 || string.IsNullOrWhiteSpace(request.Title) || string.IsNullOrWhiteSpace(request.Category))
                return Results.BadRequest(new { code = "Expense.Invalid", message = "Kategori, başlık ve tutar zorunludur." });
            if (!await PropertyAccessContext.Get(http).AccountBelongsAsync(db, request.FinancialAccountId, ct))
                return Results.BadRequest(new { code = "Expense.InvalidAccount", message = "Hesap bu siteye ait değil." });
            try { await charges.EnsurePeriodOpenAsync(propertyId, request.ExpenseDate, ct); }
            catch (FinanceRuleException ex) { return Results.BadRequest(new { code = ex.Code, message = ex.Message }); }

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
            ChargeOperations charges,
            ISiteManagementFinanceOperations finance,
            CancellationToken ct) =>
        {
            var targetUnits = request.Selections.Where(s => s.TargetUnitId.HasValue).Select(s => s.TargetUnitId!.Value).Distinct().ToList();
            var known = await db.Units.AsNoTracking().CountAsync(u => targetUnits.Contains(u.Id) && u.PropertyId == propertyId, ct);
            if (known != targetUnits.Count)
                return Results.BadRequest(new { code = "BankStatement.InvalidUnit", message = "Seçilen daire bu siteye ait değil." });
            var applied = await finance.ApplyBankStatementAsync(propertyId, importId, request, GetUserId(user), ct);
            // Incoming payments from the statement are allocated to the units' charges.
            foreach (var unitId in targetUnits)
                await charges.ApplyCreditAsync(propertyId, unitId, GetUserId(user), ct);
            return Results.Ok(applied);
        });
    }

    private static Guid GetUserId(ClaimsPrincipal user)
    {
        var raw = user.FindFirstValue("sub");
        return Guid.TryParse(raw, out var id) ? id : Guid.Empty;
    }

    public sealed record ReverseLedgerPayload(string? Reason);
}
