using System.Globalization;
using System.Security.Claims;
using System.Text;
using SiteManagement.API.Security;
using SiteManagement.Application;
using SiteManagement.Application.Charges;
using SiteManagement.Application.Payments;
using SiteManagement.Domain;
using SiteManagement.Infrastructure;
using SiteManagement.Infrastructure.Payments;

namespace SiteManagement.API;

/// <summary>Plan 2.6: accounts, transfer notices with receipts, statement upload and apply.</summary>
public static class PaymentChannelEndpoints
{
    public static void MapPaymentChannelEndpoints(this WebApplication app)
    {
        var api = app.MapGroup("/api/site-management/v1/properties/{propertyId:guid}")
            .RequireAuthorization("SiteManagement")
            .AddEndpointFilter(async (context, next) =>
            {
                try { return await next(context); }
                catch (FinanceRuleException ex) { return Results.BadRequest(new { code = ex.Code, message = ex.Message }); }
            });
        var managers = api.MapGroup("").RequirePropertyRoles(PropertyRoleSets.Manager);
        var readers = api.MapGroup("").RequirePropertyRoles(PropertyRoleSets.Oversight);
        var members = api.MapGroup("").RequirePropertyRoles(PropertyRoleSets.AnyMember);

        // ---- Accounts (IBAN, shown to residents) ----
        readers.MapGet("/accounts", async (Guid propertyId, PaymentChannelOperations ops, CancellationToken ct) =>
            Results.Ok(await ops.GetAccountsAsync(propertyId, ct)));
        managers.MapPost("/accounts", async (Guid propertyId, UpsertAccountRequest request, ClaimsPrincipal user, PaymentChannelOperations ops, CancellationToken ct) =>
            Results.Ok(await ops.UpsertAccountAsync(propertyId, null, request, UserId(user), ct)));
        managers.MapPut("/accounts/{accountId:guid}", async (Guid propertyId, Guid accountId, UpsertAccountRequest request, ClaimsPrincipal user, PaymentChannelOperations ops, CancellationToken ct) =>
            Results.Ok(await ops.UpsertAccountAsync(propertyId, accountId, request, UserId(user), ct)));

        // ---- What a resident needs to pay: accounts, unit reference codes, whether card payment is open ----
        members.MapGet("/payment-info", async (Guid propertyId, HttpContext http, CardPaymentOperations cards,
            PaymentChannelOperations ops, CancellationToken ct) =>
            Results.Ok(await ops.GetResidentPaymentInfoAsync(propertyId, PropertyAccessContext.Get(http).UserId,
                await cards.IsEnabledAsync(propertyId, ct), ct)));

        // 21.12.2026: a flat's bank details and reference code, for the manager to share with its residents.
        managers.MapGet("/units/{unitId:guid}/payment-info", async (Guid propertyId, Guid unitId, CardPaymentOperations cards,
            PaymentChannelOperations ops, CancellationToken ct) =>
            await ops.GetUnitPaymentInfoAsync(propertyId, unitId, await cards.IsEnabledAsync(propertyId, ct), ct) is { } info ? Results.Ok(info) : Results.NotFound());

        // ---- Transfer notices ----
        members.MapPost("/payment-notices", async (Guid propertyId, CreatePaymentNoticeRequest request, HttpContext http, SiteManagementDbContext db,
            PaymentChannelOperations ops, CancellationToken ct) =>
        {
            var access = PropertyAccessContext.Get(http);
            if (!await access.CanActOnUnitAsync(db, request.UnitId, ct))
                return Results.BadRequest(new { code = "Notice.Unit", message = "Bu daire için bildirim gönderemezsiniz." });
            return Results.Created($"/api/site-management/v1/properties/{propertyId}/payment-notices",
                await ops.CreateNoticeAsync(propertyId, access.UserId, request, ct));
        });
        members.MapPost("/payment-notices/{noticeId:guid}/receipt", async (Guid propertyId, Guid noticeId, IFormFile file, HttpContext http,
            PaymentChannelOperations ops, CancellationToken ct) =>
        {
            await using var ms = new MemoryStream();
            await file.CopyToAsync(ms, ct);
            var (ok, error) = await ops.AttachReceiptAsync(propertyId, noticeId, PropertyAccessContext.Get(http).UserId, file.FileName, ms.ToArray(), ct);
            return ok ? Results.NoContent() : Results.BadRequest(new { code = "Notice.Receipt", message = error });
        }).DisableAntiforgery();
        members.MapGet("/payment-notices", async (Guid propertyId, PaymentNoticeStatus? status, int? skip, int? take, HttpContext http, PaymentChannelOperations ops, CancellationToken ct) =>
        {
            var access = PropertyAccessContext.Get(http);
            var seesAll = access.Has(PropertyRole.PropertyManager, PropertyRole.BoardMember, PropertyRole.Auditor);
            var page = Paging.Of(skip, take, 500, 500);
            return Results.Ok(await ops.GetNoticesAsync(propertyId, seesAll ? null : access.UserId, status, null, ct, page.Skip, page.Take));
        });
        members.MapGet("/payment-notices/{noticeId:guid}/receipt", async (Guid propertyId, Guid noticeId, HttpContext http, PaymentChannelOperations ops, CancellationToken ct) =>
        {
            var access = PropertyAccessContext.Get(http);
            var seesAll = access.Has(PropertyRole.PropertyManager, PropertyRole.BoardMember, PropertyRole.Auditor);
            var file = await ops.GetReceiptAsync(propertyId, noticeId, seesAll ? null : access.UserId, ct);
            return file is { } f ? Results.File(f.Bytes, f.ContentType, f.FileName) : Results.NotFound();
        });
        managers.MapPost("/payment-notices/{noticeId:guid}/approve", async (Guid propertyId, Guid noticeId, ClaimsPrincipal user, PaymentChannelOperations ops, CancellationToken ct) =>
            Results.Ok(await ops.ApproveNoticeAsync(propertyId, noticeId, UserId(user), ct)));
        managers.MapPost("/payment-notices/{noticeId:guid}/reject", async (Guid propertyId, Guid noticeId, ChargeEndpoints.ReasonPayload payload, ClaimsPrincipal user,
            PaymentChannelOperations ops, CancellationToken ct) =>
            Results.Ok(await ops.RejectNoticeAsync(propertyId, noticeId, payload.Reason ?? "", UserId(user), ct)));

        // ---- Statements (Excel, CSV, MT940) ----
        managers.MapPost("/bank-statements/upload", async (Guid propertyId, IFormFile file, [Microsoft.AspNetCore.Mvc.FromForm] Guid financialAccountId,
            [Microsoft.AspNetCore.Mvc.FromForm] string? notBefore, ClaimsPrincipal user, PaymentChannelOperations ops, CancellationToken ct) =>
        {
            if (file.Length == 0 || file.Length > 10 * 1024 * 1024)
                return Results.BadRequest(new { code = "Statement.Size", message = "Ekstre 10 MB'tan küçük olmalıdır." });
            DateOnly? since = null;
            if (!string.IsNullOrWhiteSpace(notBefore))
            {
                if (!DateOnly.TryParseExact(notBefore, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day))
                    return Results.BadRequest(new { code = "Statement.NotBefore", message = "Başlangıç tarihi okunamadı." });
                since = day;
            }
            await using var ms = new MemoryStream();
            await file.CopyToAsync(ms, ct);
            return Results.Ok(await ops.ImportStatementAsync(propertyId, financialAccountId, file.FileName, ms.ToArray(), UserId(user), ct, since));
        }).DisableAntiforgery();
        managers.MapPut("/expenses/{expenseId:guid}/category", async (Guid propertyId, Guid expenseId, CategoryPayload payload, ClaimsPrincipal user,
            PaymentChannelOperations ops, CancellationToken ct) =>
            await ops.ChangeExpenseCategoryAsync(propertyId, expenseId, payload.Category ?? "", UserId(user), ct) ? Results.NoContent() : Results.NotFound());
        readers.MapGet("/bank-statements", async (Guid propertyId, int? skip, int? take, PaymentChannelOperations ops, CancellationToken ct) =>
        {
            var page = Paging.Of(skip, take, 100, 200);
            return Results.Ok(await ops.GetImportsAsync(propertyId, ct, page.Skip, page.Take));
        });
        managers.MapPost("/bank-statements/{importId:guid}/recheck", async (Guid propertyId, Guid importId, PaymentChannelOperations ops, CancellationToken ct) =>
            Results.Ok(await ops.RecheckImportAsync(propertyId, importId, ct)));
        readers.MapGet("/expense-categories", async (Guid propertyId, PaymentChannelOperations ops, CancellationToken ct) =>
            Results.Ok(await ops.GetExpenseCategoriesAsync(propertyId, ct)));
        managers.MapPost("/expense-categories", async (Guid propertyId, ExpenseCategoryPayload payload, ClaimsPrincipal user, PaymentChannelOperations ops, CancellationToken ct) =>
            Results.Ok(await ops.AddExpenseCategoryAsync(propertyId, payload.Name, UserId(user), ct)));
        managers.MapPut("/expense-categories", async (Guid propertyId, ExpenseCategoryPayload payload, ClaimsPrincipal user, PaymentChannelOperations ops, CancellationToken ct) =>
            await ops.UpdateExpenseCategoryAsync(propertyId, payload.Name, payload.NewName, payload.IsHidden, UserId(user), ct) ? Results.NoContent() : Results.NotFound());
        managers.MapDelete("/expense-categories", async (Guid propertyId, string name, ClaimsPrincipal user, PaymentChannelOperations ops, CancellationToken ct) =>
            await ops.DeleteExpenseCategoryAsync(propertyId, name, UserId(user), ct) ? Results.NoContent() : Results.NotFound());
        readers.MapGet("/bank-statements/status", async (Guid propertyId, Guid financialAccountId, PaymentChannelOperations ops, CancellationToken ct) =>
            Results.Ok(await ops.GetStatementStatusAsync(propertyId, financialAccountId, ct)));
        managers.MapPost("/bank-statements/import", async (Guid propertyId, TextStatementPayload payload, ClaimsPrincipal user, PaymentChannelOperations ops, CancellationToken ct) =>
            Results.Ok(await ops.ImportStatementAsync(propertyId, payload.FinancialAccountId, payload.SourceFileName ?? "ekstre.csv",
                Encoding.UTF8.GetBytes(payload.Content ?? ""), UserId(user), ct, payload.NotBefore)));
        readers.MapGet("/bank-statements/{importId:guid}/lines", async (Guid propertyId, Guid importId, PaymentChannelOperations ops, CancellationToken ct) =>
            Results.Ok(await ops.GetLinesAsync(propertyId, importId, ct)));
        managers.MapPost("/bank-statements/{importId:guid}/apply", async (Guid propertyId, Guid importId, ApplyPayload payload, ClaimsPrincipal user,
            PaymentChannelOperations ops, SiteManagement.Infrastructure.Payables.PayableOperations payables, TimeProvider time, CancellationToken ct) =>
        {
            var since = time.GetUtcNow();
            var result = await ops.ApplyAsync(propertyId, importId, payload.Decisions ?? [], UserId(user), ct);
            // 16.12.2026: a statement expense closes the open bill with the same payee and amount.
            await payables.AutoLinkAsync(propertyId, since, ct);
            return Results.Ok(result);
        });
    }

    private static Guid UserId(ClaimsPrincipal user) => Guid.TryParse(user.FindFirstValue("sub"), out var id) ? id : Guid.Empty;

    public sealed record TextStatementPayload(Guid FinancialAccountId, string? SourceFileName, string? Content, DateOnly? NotBefore = null);
    public sealed record ApplyPayload(IReadOnlyList<StatementLineDecision>? Decisions);
    public sealed record CategoryPayload(string? Category);
    public sealed record ExpenseCategoryPayload(string? Name, string? NewName = null, bool? IsHidden = null);
}
