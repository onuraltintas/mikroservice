using System.Security.Claims;
using SiteManagement.API.Security;
using SiteManagement.Application;
using SiteManagement.Application.Charges;
using SiteManagement.Infrastructure;
using SiteManagement.Infrastructure.Payables;

namespace SiteManagement.API;

/// <summary>16.12.2026: the site's own bills (Ödenecekler) and the monthly ones.</summary>
public static class PayableEndpoints
{
    public static void MapPayableEndpoints(this WebApplication app)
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

        readers.MapGet("/payables", async (Guid propertyId, string? status, string? q, int? skip, int? take, PayableOperations ops, CancellationToken ct) =>
        {
            var page = Paging.Of(skip, take, 1000, 1000);
            return Results.Ok(await ops.GetAsync(propertyId, status, ct, q, page.Skip, page.Take));
        });
        readers.MapGet("/payables/summary", async (Guid propertyId, PayableOperations ops, CancellationToken ct) =>
            Results.Ok(await ops.GetSummaryAsync(propertyId, ct)));
        readers.MapGet("/payables/{id:guid}", async (Guid propertyId, Guid id, PayableOperations ops, CancellationToken ct) =>
            await ops.GetOneAsync(propertyId, id, ct) is { } dto ? Results.Ok(dto) : Results.NotFound());
        managers.MapPost("/payables", async (Guid propertyId, UpsertPayableRequest request, ClaimsPrincipal user, PayableOperations ops, CancellationToken ct) =>
            Results.Created($"/api/site-management/v1/properties/{propertyId}/payables", await ops.CreateAsync(propertyId, request, UserId(user), ct)));
        managers.MapPut("/payables/{id:guid}", async (Guid propertyId, Guid id, UpsertPayableRequest request, ClaimsPrincipal user, PayableOperations ops, CancellationToken ct) =>
            await ops.UpdateAsync(propertyId, id, request, UserId(user), ct) is { } dto ? Results.Ok(dto) : Results.NotFound());
        managers.MapPost("/payables/{id:guid}/cancel", async (Guid propertyId, Guid id, CancelPayableRequest request, ClaimsPrincipal user, PayableOperations ops, CancellationToken ct) =>
            await ops.CancelAsync(propertyId, id, request.Reason, UserId(user), ct) is { } dto ? Results.Ok(dto) : Results.NotFound());
        managers.MapPost("/payables/{id:guid}/pay", async (Guid propertyId, Guid id, PayPayableRequest request, ClaimsPrincipal user, HttpContext http,
            SiteManagementDbContext db, PayableOperations ops, CancellationToken ct) =>
        {
            if (!await PropertyAccessContext.Get(http).AccountBelongsAsync(db, request.FinancialAccountId, ct))
                return Results.BadRequest(new { code = "Payable.InvalidAccount", message = "Hesap bu siteye ait değil." });
            return await ops.PayAsync(propertyId, id, request, UserId(user), ct) is { } dto ? Results.Ok(dto) : Results.NotFound();
        });
        managers.MapPost("/payables/{id:guid}/link-expense", async (Guid propertyId, Guid id, LinkPayableExpenseRequest request, ClaimsPrincipal user,
            PayableOperations ops, CancellationToken ct) =>
            await ops.LinkExpenseAsync(propertyId, id, request.ExpenseId, UserId(user), ct) is { } dto ? Results.Ok(dto) : Results.NotFound());
        managers.MapGet("/payables/{id:guid}/candidates", async (Guid propertyId, Guid id, PayableOperations ops, CancellationToken ct) =>
            await ops.GetCandidatesAsync(propertyId, id, ct) is { } list ? Results.Ok(list) : Results.NotFound());

        // 16.12.2026: a bill's file: read it for the form, add it to a payable, download it.
        managers.MapPost("/payables/scan", async (Guid propertyId, IFormFile file, ClaimsPrincipal user, PayableOperations ops, CancellationToken ct) =>
            Results.Ok(await ops.ScanAsync(propertyId, file.FileName, await ReadAsync(file, ct), UserId(user), ct))).DisableAntiforgery();
        managers.MapPost("/payables/{id:guid}/files", async (Guid propertyId, Guid id, IFormFile file, ClaimsPrincipal user, PayableOperations ops, CancellationToken ct) =>
            await ops.AddFileAsync(propertyId, id, file.FileName, await ReadAsync(file, ct), UserId(user), ct) is { } dto ? Results.Ok(dto) : Results.NotFound())
            .DisableAntiforgery();
        readers.MapGet("/payables/files/{fileId:guid}", async (Guid propertyId, Guid fileId, PayableOperations ops, CancellationToken ct) =>
            await ops.GetFileAsync(propertyId, fileId, ct) is { } f ? Results.File(f.Bytes, f.ContentType, f.FileName) : Results.NotFound());

        readers.MapGet("/recurring-payables", async (Guid propertyId, PayableOperations ops, CancellationToken ct) =>
            Results.Ok(await ops.GetRecurringAsync(propertyId, ct)));
        managers.MapPost("/recurring-payables", async (Guid propertyId, UpsertRecurringPayableRequest request, ClaimsPrincipal user, PayableOperations ops, CancellationToken ct) =>
            Results.Created($"/api/site-management/v1/properties/{propertyId}/recurring-payables", await ops.UpsertRecurringAsync(propertyId, null, request, UserId(user), ct)));
        managers.MapPut("/recurring-payables/{id:guid}", async (Guid propertyId, Guid id, UpsertRecurringPayableRequest request, ClaimsPrincipal user,
            PayableOperations ops, CancellationToken ct) =>
            await ops.UpsertRecurringAsync(propertyId, id, request, UserId(user), ct) is { } dto ? Results.Ok(dto) : Results.NotFound());
    }

    private static async Task<byte[]> ReadAsync(IFormFile file, CancellationToken ct)
    {
        if (file.Length == 0 || file.Length > PayableOperations.MaxFileBytes)
            throw new FinanceRuleException("Payable.FileSize", "Dosya 1 bayt ile 10 MB arasında olmalıdır.");
        await using var ms = new MemoryStream();
        await file.CopyToAsync(ms, ct);
        return ms.ToArray();
    }

    private static Guid UserId(ClaimsPrincipal user) => Guid.TryParse(user.FindFirstValue("sub"), out var id) ? id : Guid.Empty;
}
