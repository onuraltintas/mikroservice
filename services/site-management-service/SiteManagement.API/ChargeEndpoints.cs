using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using SiteManagement.API.Security;
using SiteManagement.Application.Charges;
using SiteManagement.Domain;
using SiteManagement.Infrastructure;
using SiteManagement.Infrastructure.Charges;

namespace SiteManagement.API;

/// <summary>Plan section 2: the manager's finance settings, charges, recurring plans, payments and periods.</summary>
public static class ChargeEndpoints
{
    public static void MapChargeEndpoints(this WebApplication app)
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

        // ---- Settings (late fee on/off and rate, allocation order, move rule, owner sees tenant) ----
        readers.MapGet("/finance/settings", async (Guid propertyId, ChargeOperations ops, CancellationToken ct) =>
            Results.Ok(await ops.GetSettingsAsync(propertyId, ct)));
        managers.MapPut("/finance/settings", async (Guid propertyId, FinanceSettingsDto request, ClaimsPrincipal user, ChargeOperations ops, CancellationToken ct) =>
            Results.Ok(await ops.UpdateSettingsAsync(propertyId, request, UserId(user), ct)));

        // ---- Charge types (who pays: tenant first / owner / percent split) and unit coefficients ----
        members.MapGet("/charge-types", async (Guid propertyId, ChargeOperations ops, CancellationToken ct) =>
            Results.Ok(await ops.GetChargeTypesAsync(propertyId, ct)));
        managers.MapPost("/charge-types", async (Guid propertyId, UpsertChargeTypeRequest request, ClaimsPrincipal user, ChargeOperations ops, CancellationToken ct) =>
            Results.Ok(await ops.UpsertChargeTypeAsync(propertyId, null, request, UserId(user), ct)));
        managers.MapPut("/charge-types/{typeId:guid}", async (Guid propertyId, Guid typeId, UpsertChargeTypeRequest request, ClaimsPrincipal user, ChargeOperations ops, CancellationToken ct) =>
            Results.Ok(await ops.UpsertChargeTypeAsync(propertyId, typeId, request, UserId(user), ct)));
        // ---- Exemptions (14.12.2026): the manager's or the caretaker's flat pays none of the chosen charge types ----
        readers.MapGet("/exemptions", async (Guid propertyId, ChargeOperations ops, CancellationToken ct) =>
            Results.Ok(await ops.GetExemptionsAsync(propertyId, ct)));
        managers.MapPost("/exemptions", async (Guid propertyId, UpsertExemptionRequest request, ClaimsPrincipal user, ChargeOperations ops, CancellationToken ct) =>
            Results.Ok(await ops.CreateExemptionAsync(propertyId, request, UserId(user), ct)));
        managers.MapPut("/exemptions/{exemptionId:guid}", async (Guid propertyId, Guid exemptionId, UpsertExemptionRequest request, ClaimsPrincipal user, ChargeOperations ops, CancellationToken ct) =>
            await ops.UpdateExemptionAsync(propertyId, exemptionId, request, UserId(user), ct) is { } dto ? Results.Ok(dto) : Results.NotFound());
        managers.MapPost("/exemptions/{exemptionId:guid}/end", async (Guid propertyId, Guid exemptionId, EndExemptionRequest request, ClaimsPrincipal user, ChargeOperations ops, CancellationToken ct) =>
            await ops.EndExemptionAsync(propertyId, exemptionId, request.EndDate, UserId(user), ct) is { } dto ? Results.Ok(dto) : Results.NotFound());
        managers.MapPost("/exemptions/{exemptionId:guid}/move", async (Guid propertyId, Guid exemptionId, MoveExemptionRequest request, ClaimsPrincipal user, ChargeOperations ops, CancellationToken ct) =>
            await ops.MoveExemptionAsync(propertyId, exemptionId, request, UserId(user), ct) is { } dto ? Results.Ok(dto) : Results.NotFound());

        readers.MapGet("/coefficients", async (Guid propertyId, ChargeOperations ops, CancellationToken ct) =>
            Results.Ok(await ops.GetCoefficientsAsync(propertyId, ct)));
        managers.MapPut("/coefficients", async (Guid propertyId, SetCoefficientsRequest request, ClaimsPrincipal user, ChargeOperations ops, CancellationToken ct) =>
        {
            await ops.SetCoefficientsAsync(propertyId, request, UserId(user), ct);
            return Results.NoContent();
        });

        // ---- Single and bulk charges ----
        managers.MapPost("/charges/preview", async (Guid propertyId, ChargeRequest request, ChargeOperations ops, CancellationToken ct) =>
            Results.Ok(await ops.PreviewAsync(propertyId, request, ct)));
        managers.MapPost("/charges", async (Guid propertyId, ChargeRequest request, ClaimsPrincipal user, ChargeOperations ops, CancellationToken ct) =>
        {
            var kind = request.Scope?.UnitIds is { Count: 1 } || request.CustomAmounts is { Count: 1 } ? ChargeBatchKind.Single : ChargeBatchKind.Bulk;
            return Results.Created($"/api/site-management/v1/properties/{propertyId}/charge-batches",
                await ops.CreateAsync(propertyId, request, kind, UserId(user), ct));
        });
        readers.MapGet("/charges", async (Guid propertyId, Guid? unitId, ChargeStatus? status, string? period, ChargeOperations ops, CancellationToken ct) =>
            Results.Ok(await ops.GetChargesAsync(propertyId, null, unitId, status, period, null, ct)));
        managers.MapPost("/charges/{chargeId:guid}/cancel", async (Guid propertyId, Guid chargeId, ReasonPayload payload, ClaimsPrincipal user, ChargeOperations ops, CancellationToken ct) =>
        {
            await ops.CancelChargeAsync(propertyId, chargeId, payload.Reason ?? "", UserId(user), ct);
            return Results.NoContent();
        });
        readers.MapGet("/charge-batches", async (Guid propertyId, ChargeOperations ops, CancellationToken ct) =>
            Results.Ok(await ops.GetBatchesAsync(propertyId, ct)));
        readers.MapGet("/charge-batches/{batchId:guid}/charges", async (Guid propertyId, Guid batchId, ChargeOperations ops, CancellationToken ct) =>
            Results.Ok(await ops.GetChargesAsync(propertyId, batchId, null, null, null, null, ct)));
        managers.MapPost("/charge-batches/{batchId:guid}/publish", async (Guid propertyId, Guid batchId, ClaimsPrincipal user, ChargeOperations ops, CancellationToken ct) =>
            Results.Ok(await ops.PublishAsync(propertyId, batchId, UserId(user), ct)));
        managers.MapPost("/charge-batches/{batchId:guid}/cancel", async (Guid propertyId, Guid batchId, ReasonPayload payload, ClaimsPrincipal user, ChargeOperations ops, CancellationToken ct) =>
            Results.Ok(await ops.CancelBatchAsync(propertyId, batchId, payload.Reason ?? "", UserId(user), ct)));

        // ---- Recurring (automatic) charges ----
        readers.MapGet("/recurring-plans", async (Guid propertyId, ChargeOperations ops, CancellationToken ct) =>
            Results.Ok(await ops.GetPlansAsync(propertyId, ct)));
        managers.MapPost("/recurring-plans", async (Guid propertyId, UpsertRecurringPlanRequest request, ClaimsPrincipal user, ChargeOperations ops, CancellationToken ct) =>
            Results.Ok(await ops.UpsertPlanAsync(propertyId, null, request, UserId(user), ct)));
        managers.MapPut("/recurring-plans/{planId:guid}", async (Guid propertyId, Guid planId, UpsertRecurringPlanRequest request, ClaimsPrincipal user, ChargeOperations ops, CancellationToken ct) =>
            Results.Ok(await ops.UpsertPlanAsync(propertyId, planId, request, UserId(user), ct)));
        managers.MapPost("/recurring-plans/run", async (Guid propertyId, ChargeOperations ops, TimeProvider time, CancellationToken ct) =>
            Results.Ok(await ops.RunRecurringAsync(propertyId, Today(time), ct)));

        // ---- Payments (allocation to charges, receipt number) ----
        managers.MapPost("/payments", async (Guid propertyId, RecordPaymentRequest request, ClaimsPrincipal user, HttpContext http,
            SiteManagementDbContext db, ChargeOperations ops, CancellationToken ct) =>
        {
            var access = PropertyAccessContext.Get(http);
            if (!await access.CanActOnUnitAsync(db, request.UnitId, ct) || !await access.AccountBelongsAsync(db, request.FinancialAccountId, ct))
                return Results.BadRequest(new { code = "Payment.InvalidTarget", message = "Daire ya da hesap bu siteye ait değil." });
            return Results.Ok(await ops.RecordPaymentAsync(propertyId, request, UserId(user), ct));
        });
        managers.MapPost("/payments/{entryId:guid}/reverse", async (Guid propertyId, Guid entryId, ReasonPayload payload, ClaimsPrincipal user, ChargeOperations ops, CancellationToken ct) =>
        {
            await ops.ReversePaymentAsync(propertyId, entryId, payload.Reason ?? "", UserId(user), ct);
            return Results.NoContent();
        });

        // ---- Late fees ----
        managers.MapPost("/late-fees/run", async (Guid propertyId, ClaimsPrincipal user, ChargeOperations ops, TimeProvider time, CancellationToken ct) =>
            Results.Ok(await ops.RunLateFeesAsync(propertyId, Today(time), UserId(user), ct)));

        // ---- Accounts ----
        readers.MapGet("/units/{unitId:guid}/messages", async (Guid propertyId, Guid unitId, ChargeOperations ops, CancellationToken ct) =>
            await ops.GetUnitMessagesAsync(propertyId, unitId, ct) is { } list ? Results.Ok(list) : Results.NotFound());

        // 14.12.2026: per-unit amounts from an Excel list (a heat cost company's, say), for a charge where every unit owes a different amount.
        managers.MapPost("/charges/amount-file", async (Guid propertyId, IFormFile file, SiteManagementDbContext db, CancellationToken ct) =>
        {
            if (file.Length == 0 || file.Length > 5 * 1024 * 1024)
                return Results.BadRequest(new { code = "AmountFile.Size", message = "Dosya 5 MB'tan küçük olmalıdır." });
            await using var ms = new MemoryStream();
            await file.CopyToAsync(ms, ct);
            var bytes = ms.ToArray();
            if (SiteManagement.Infrastructure.Imports.UnitImportFile.IsOldExcel(bytes))
                return Results.BadRequest(new { code = "AmountFile.OldExcel", message = "Eski Excel (.xls) dosyası okunamıyor. Excel'de .xlsx olarak kaydedip yükleyin." });
            return Results.Ok(await SiteManagement.Infrastructure.Imports.ChargeAmountFile.ReadAsync(db, propertyId, bytes, ct));
        }).DisableAntiforgery();
        readers.MapGet("/units/{unitId:guid}/residents", async (Guid propertyId, Guid unitId, ChargeOperations ops, CancellationToken ct) =>
            await ops.GetResidentsAsync(propertyId, unitId, ct) is { } list ? Results.Ok(list) : Results.NotFound());
        readers.MapGet("/units/{unitId:guid}/account", async (Guid propertyId, Guid unitId, ChargeOperations ops, CancellationToken ct) =>
            Results.Ok(await ops.GetUnitAccountAsync(propertyId, unitId, null, ct)));

        // A resident's own charges: a tenant only theirs; an owner theirs, plus the tenant's when the site allows it.
        members.MapGet("/me/charges", async (Guid propertyId, HttpContext http, SiteManagementDbContext db, ChargeOperations ops, CancellationToken ct) =>
        {
            var access = PropertyAccessContext.Get(http);
            var mine = await db.UnitOccupancies.AsNoTracking()
                .Where(o => o.PropertyId == propertyId && o.IdentityUserId == access.UserId).ToListAsync(ct);
            var ownerSees = await db.Properties.AsNoTracking().Where(p => p.Id == propertyId).Select(p => p.OwnerSeesTenantBalance).FirstAsync(ct);
            var result = new List<UnitAccountDto>();
            foreach (var unitId in mine.Select(o => o.UnitId).Distinct())
            {
                var occupancyIds = mine.Where(o => o.UnitId == unitId).Select(o => o.Id).ToHashSet();
                if (ownerSees && mine.Any(o => o.UnitId == unitId && o.Role == OccupancyRole.Owner && o.IsActive))
                {
                    var tenants = await db.UnitOccupancies.AsNoTracking()
                        .Where(o => o.UnitId == unitId && o.Role == OccupancyRole.Tenant).Select(o => o.Id).ToListAsync(ct);
                    occupancyIds.UnionWith(tenants);
                }
                result.Add(await ops.GetUnitAccountAsync(propertyId, unitId, occupancyIds, ct));
            }
            return Results.Ok(result);
        });

        // ---- Period closing (the lock is lifted only by SystemAdmin) ----
        readers.MapGet("/period-locks", async (Guid propertyId, ChargeOperations ops, CancellationToken ct) =>
            Results.Ok(await ops.GetLocksAsync(propertyId, ct)));
        managers.MapPost("/period-locks", async (Guid propertyId, PeriodPayload payload, ClaimsPrincipal user, ChargeOperations ops, CancellationToken ct) =>
        {
            await ops.LockAsync(propertyId, payload.Period ?? "", UserId(user), ct);
            return Results.NoContent();
        });
        managers.MapPost("/period-locks/{period}/unlock", async (Guid propertyId, string period, ReasonPayload payload, HttpContext http,
            ClaimsPrincipal user, ChargeOperations ops, CancellationToken ct) =>
        {
            if (!PropertyAccessContext.Get(http).IsSystemAdmin)
                return Results.Json(new { code = "Period.AdminOnly", message = "Kapalı dönemi yalnız sistem yöneticisi açabilir." }, statusCode: StatusCodes.Status403Forbidden);
            await ops.UnlockAsync(propertyId, period, payload.Reason ?? "", UserId(user), ct);
            return Results.NoContent();
        });
    }

    private static Guid UserId(ClaimsPrincipal user) => Guid.TryParse(user.FindFirstValue("sub"), out var id) ? id : Guid.Empty;

    private static DateOnly Today(TimeProvider time) =>
        DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(time.GetUtcNow(), TimeZoneInfo.FindSystemTimeZoneById("Europe/Istanbul")).DateTime);

    public sealed record ReasonPayload(string? Reason);
    public sealed record PeriodPayload(string? Period);
}
