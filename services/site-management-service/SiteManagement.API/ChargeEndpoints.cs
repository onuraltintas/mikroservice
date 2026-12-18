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
        managers.MapDelete("/charge-types/{typeId:guid}", async (Guid propertyId, Guid typeId, ClaimsPrincipal user, ChargeOperations ops, CancellationToken ct) =>
            await ops.DeleteChargeTypeAsync(propertyId, typeId, UserId(user), ct) ? Results.NoContent() : Results.NotFound());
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
        // 15.12.2026: open=true asks for open and partly paid debts on the server; a site with years of history has more than the list's limit.
        // 18.12.2026: the debts list page by page with a search over every debt; /charges stays for older apps.
        readers.MapGet("/charges/page", async (Guid propertyId, Guid? unitId, ChargeStatus? status, string? period, bool? open, string? q,
            int? skip, int? take, ChargeOperations ops, CancellationToken ct) =>
        {
            var page = Paging.Of(skip, take, 100, 500);
            return Results.Ok(await ops.GetChargePageAsync(propertyId, unitId, status, period, open == true, q, page.Skip, page.Take, ct));
        });
        readers.MapGet("/charges", async (Guid propertyId, Guid? unitId, ChargeStatus? status, string? period, bool? open, ChargeOperations ops, CancellationToken ct) =>
            Results.Ok(await ops.GetChargesAsync(propertyId, null, unitId, status, period, null, ct, open == true)));
        managers.MapPost("/charges/{chargeId:guid}/cancel", async (Guid propertyId, Guid chargeId, ReasonPayload payload, ClaimsPrincipal user, ChargeOperations ops, CancellationToken ct) =>
        {
            await ops.CancelChargeAsync(propertyId, chargeId, payload.Reason ?? "", UserId(user), ct);
            return Results.NoContent();
        });
        readers.MapGet("/charge-batches", async (Guid propertyId, int? skip, int? take, ChargeOperations ops, CancellationToken ct) =>
        {
            var page = Paging.Of(skip, take, 200, 500);
            return Results.Ok(await ops.GetBatchesAsync(propertyId, ct, page.Skip, page.Take));
        });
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

        // ---- Unit balances, advances and re-allocation (16.12.2026) ----
        readers.MapGet("/balances", async (Guid propertyId, ChargeOperations ops, CancellationToken ct) =>
            Results.Ok(await ops.GetBalancesAsync(propertyId, ct)));
        readers.MapGet("/balances/xlsx", async (Guid propertyId, ChargeOperations ops, SiteManagementDbContext db, TimeProvider time, CancellationToken ct) =>
        {
            var rows = await ops.GetBalancesAsync(propertyId, ct);
            var site = await db.Properties.AsNoTracking().Where(p => p.Id == propertyId).Select(p => p.Name).FirstAsync(ct);
            var bytes = SiteManagement.Infrastructure.Reports.XlsxWriter.Write([
                new SiteManagement.Infrastructure.Reports.XlsxSheet("Bakiyeler", $"{site} — daire bakiyeleri ({Today(time):dd.MM.yyyy})",
                    ["Blok", "Daire", "Sakin", "Açık borç", "Gecikmiş", "Açık kalem", "En eski vade", "Avans", "Net bakiye"],
                    rows.Select(r => (IReadOnlyList<object?>)[r.BlockName, r.UnitNumber, r.ResidentName, r.OpenMinorUnits, r.OverdueMinorUnits,
                        r.OpenChargeCount, r.OldestDueDate?.ToString("dd.MM.yyyy"), r.CreditMinorUnits, r.NetMinorUnits]).ToList(),
                    [null, null, "Toplam", rows.Sum(r => r.OpenMinorUnits), rows.Sum(r => r.OverdueMinorUnits), rows.Sum(r => r.OpenChargeCount), null,
                        rows.Sum(r => r.CreditMinorUnits), rows.Sum(r => r.NetMinorUnits)])
            ]);
            return Results.File(bytes, "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", "daire-bakiyeleri.xlsx");
        });
        // ---- Debt files (16.12.2026): one Excel per person with open charges, or all of them in a zip ----
        readers.MapGet("/debtors", async (Guid propertyId, ChargeOperations ops, CancellationToken ct) =>
            Results.Ok((await ops.GetDebtorStatementsAsync(propertyId, ct)).Select(d =>
                new DebtorDto(d.Key, d.Name, d.Units, d.UnitIds, d.Lines.Count, d.OpenMinorUnits, d.CreditMinorUnits, d.FileName))));
        readers.MapGet("/debtors/{key:guid}/xlsx", async (Guid propertyId, Guid key, ChargeOperations ops, SiteManagementDbContext db, TimeProvider time, CancellationToken ct) =>
        {
            if ((await ops.GetDebtorStatementsAsync(propertyId, ct)).FirstOrDefault(d => d.Keys.Contains(key)) is not { } debtor)
                return Results.NotFound(new { code = "Debtor.NoDebt", message = "Bu kişinin açık borcu yok." });
            var site = await db.Properties.AsNoTracking().Where(p => p.Id == propertyId).Select(p => p.Name).FirstAsync(ct);
            return Results.File(DebtorFile.Write(site, debtor, Today(time)), "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", debtor.FileName);
        });
        readers.MapGet("/debtors/zip", async (Guid propertyId, ChargeOperations ops, SiteManagementDbContext db, TimeProvider time, CancellationToken ct) =>
        {
            var debtors = await ops.GetDebtorStatementsAsync(propertyId, ct);
            if (debtors.Count == 0) return Results.NotFound(new { code = "Debtor.NoDebt", message = "Açık borcu olan kişi yok." });
            var site = await db.Properties.AsNoTracking().Where(p => p.Id == propertyId).Select(p => p.Name).FirstAsync(ct);
            return Results.File(DebtorFile.Zip(site, debtors, Today(time)), "application/zip", $"borclular-{Today(time):yyyy-MM-dd}.zip");
        });
        readers.MapGet("/units/{unitId:guid}/payments", async (Guid propertyId, Guid unitId, ChargeOperations ops, CancellationToken ct) =>
            await ops.GetUnitPaymentsAsync(propertyId, unitId, ct) is { } list ? Results.Ok(list) : Results.NotFound());
        managers.MapPost("/units/{unitId:guid}/credit/apply", async (Guid propertyId, Guid unitId, ClaimsPrincipal user, HttpContext http,
            SiteManagementDbContext db, ChargeOperations ops, CancellationToken ct) =>
        {
            if (!await PropertyAccessContext.Get(http).CanActOnUnitAsync(db, unitId, ct)) return Results.NotFound();
            return Results.Ok(await ops.ApplyUnitCreditAsync(propertyId, unitId, UserId(user), ct));
        });
        managers.MapPost("/units/{unitId:guid}/credit/refund", async (Guid propertyId, Guid unitId, RefundCreditRequest request, ClaimsPrincipal user,
            HttpContext http, SiteManagementDbContext db, ChargeOperations ops, ISiteManagementFinanceOperations finance, CancellationToken ct) =>
        {
            var access = PropertyAccessContext.Get(http);
            if (!await access.CanActOnUnitAsync(db, unitId, ct)) return Results.NotFound();
            if (!await access.AccountBelongsAsync(db, request.FinancialAccountId, ct))
                return Results.BadRequest(new { code = "Credit.InvalidAccount", message = "Hesap bu siteye ait değil." });
            var unit = await db.Units.AsNoTracking().Where(u => u.Id == unitId).Select(u => new { u.UnitNumber, Block = u.Block!.Name }).FirstAsync(ct);
            var resident = await db.UnitOccupancies.AsNoTracking().Where(o => o.UnitId == unitId && o.IsActive)
                .OrderByDescending(o => o.Role == OccupancyRole.Tenant).Select(o => o.FullName).FirstOrDefaultAsync(ct);
            // The charge that uses up the credit and the expense for the money leaving the bank are written together.
            await using var tx = db.Database.IsRelational() ? await db.Database.BeginTransactionAsync(ct) : null;
            var chargeId = await ops.CreateCreditRefundChargeAsync(propertyId, unitId, request.AmountMinorUnits, request.Date, request.Description, UserId(user), ct);
            var label = unit.UnitNumber.Contains('-') ? unit.UnitNumber : $"{unit.Block} {unit.UnitNumber}";
            var expense = await finance.RecordExpenseAsync(propertyId, new SiteManagement.Application.RecordExpenseRequest(request.FinancialAccountId, "Avans iadesi",
                $"Avans iadesi — {label}", resident, request.AmountMinorUnits, request.Date, false, "Avans iadesi"), UserId(user), ct);
            if (tx is not null) await tx.CommitAsync(ct);
            return Results.Ok(new RefundCreditResultDto(chargeId, expense.Id));
        });
        managers.MapPost("/payments/{entryId:guid}/reallocate", async (Guid propertyId, Guid entryId, ReallocatePaymentRequest request, ClaimsPrincipal user,
            ChargeOperations ops, CancellationToken ct) =>
            Results.Ok(await ops.ReallocatePaymentAsync(propertyId, entryId, request, UserId(user), ct)));

        // ---- Late fees ----
        managers.MapPost("/late-fees/run", async (Guid propertyId, ClaimsPrincipal user, ChargeOperations ops, TimeProvider time, CancellationToken ct) =>
            Results.Ok(await ops.RunLateFeesAsync(propertyId, Today(time), UserId(user), ct)));

        // ---- Accounts ----
        readers.MapGet("/units/{unitId:guid}/messages", async (Guid propertyId, Guid unitId, int? skip, int? take, ChargeOperations ops, CancellationToken ct) =>
        {
            var page = Paging.Of(skip, take, 100, 200);
            return await ops.GetUnitMessagesAsync(propertyId, unitId, ct, page.Skip, page.Take) is { } list ? Results.Ok(list) : Results.NotFound();
        });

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
            var visible = await VisibleAsync(db, propertyId, PropertyAccessContext.Get(http).UserId, ct);
            var result = new List<UnitAccountDto>();
            foreach (var (unitId, occupancyIds) in visible) result.Add(await ops.GetUnitAccountAsync(propertyId, unitId, occupancyIds, ct));
            return Results.Ok(result);
        });

        // 15.12.2026 (mobile): what a resident paid, with what each payment covered; the same people as for the charges.
        members.MapGet("/me/payments", async (Guid propertyId, HttpContext http, SiteManagementDbContext db, CancellationToken ct) =>
            Results.Ok(await MyPaymentsAsync(db, propertyId, PropertyAccessContext.Get(http).UserId, null, ct)));
        members.MapGet("/me/payments/{entryId:guid}/receipt/pdf", async (Guid propertyId, Guid entryId, HttpContext http, SiteManagementDbContext db,
            ISitePdfReportService pdf, CancellationToken ct) =>
        {
            var mine = await MyPaymentsAsync(db, propertyId, PropertyAccessContext.Get(http).UserId, entryId, ct);
            if (mine.Count == 0) return Results.NotFound();
            var bytes = await pdf.GeneratePaymentReceiptPdfAsync(propertyId, entryId, ct);
            return bytes is null ? Results.NotFound() : Results.File(bytes, "application/pdf", $"makbuz-{mine[0].ReceiptNumber ?? entryId.ToString("N")}.pdf");
        });
        // 15.12.2026: the bank receipt (dekont) of a payment the resident may see.
        members.MapGet("/me/payments/{entryId:guid}/receipt-file", async (Guid propertyId, Guid entryId, HttpContext http, SiteManagementDbContext db,
            SiteManagement.Infrastructure.Files.SiteFileOperations files, CancellationToken ct) =>
        {
            if ((await MyPaymentsAsync(db, propertyId, PropertyAccessContext.Get(http).UserId, entryId, ct)).Count == 0) return Results.NotFound();
            return await files.PaymentReceiptAsync(propertyId, entryId, ct) is { } f ? Results.File(f.Bytes, f.ContentType, f.FileName) : Results.NotFound();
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

    /// <summary>The units a user lives in or owns and, for each, whose records they may see (an owner also the tenant's when the site allows it).</summary>
    private static async Task<List<(Guid UnitId, HashSet<Guid> Occupancies)>> VisibleAsync(SiteManagementDbContext db, Guid propertyId, Guid userId, CancellationToken ct)
    {
        var mine = await db.UnitOccupancies.AsNoTracking()
            .Where(o => o.PropertyId == propertyId && o.IdentityUserId == userId).ToListAsync(ct);
        var ownerSees = await db.Properties.AsNoTracking().Where(p => p.Id == propertyId).Select(p => p.OwnerSeesTenantBalance).FirstAsync(ct);
        var result = new List<(Guid, HashSet<Guid>)>();
        foreach (var unitId in mine.Select(o => o.UnitId).Distinct())
        {
            var occupancyIds = mine.Where(o => o.UnitId == unitId).Select(o => o.Id).ToHashSet();
            if (ownerSees && mine.Any(o => o.UnitId == unitId && o.Role == OccupancyRole.Owner && o.IsActive))
            {
                var tenants = await db.UnitOccupancies.AsNoTracking()
                    .Where(o => o.UnitId == unitId && o.Role == OccupancyRole.Tenant).Select(o => o.Id).ToListAsync(ct);
                occupancyIds.UnionWith(tenants);
            }
            result.Add((unitId, occupancyIds));
        }
        return result;
    }

    /// <summary>
    /// 15.12.2026: payments on the user's units made by someone they may see, or that paid a charge of someone they may
    /// see; a payment taken back is marked, not hidden.
    /// </summary>
    private static async Task<List<MyPaymentDto>> MyPaymentsAsync(SiteManagementDbContext db, Guid propertyId, Guid userId, Guid? onlyEntry, CancellationToken ct)
    {
        var visible = await VisibleAsync(db, propertyId, userId, ct);
        if (visible.Count == 0) return [];
        var units = visible.Select(v => v.UnitId).ToList();
        var occupancies = visible.SelectMany(v => v.Occupancies).ToList();
        var payments = await db.LedgerEntries.AsNoTracking()
            .Where(e => e.PropertyId == propertyId && e.EntryType == LedgerEntryType.PaymentCredit && e.UnitId != null && units.Contains(e.UnitId.Value)
                && (onlyEntry == null || e.Id == onlyEntry))
            .ToListAsync(ct);
        var ids = payments.Select(p => p.Id).ToList();
        var lines = await (from a in db.PaymentAllocations.AsNoTracking()
                           join c in db.Charges.AsNoTracking() on a.ChargeId equals c.Id
                           where ids.Contains(a.PaymentLedgerEntryId)
                           select new { a.PaymentLedgerEntryId, c.UnitOccupancyId, c.Description, c.Period, a.AmountMinorUnits, a.IsReleased }).ToListAsync(ct);
        var reversed = await db.LedgerEntries.AsNoTracking()
            .Where(e => e.ReversalOfEntryId != null && ids.Contains(e.ReversalOfEntryId.Value)).Select(e => e.ReversalOfEntryId!.Value).ToListAsync(ct);
        var unitNames = await (from u in db.Units.AsNoTracking()
                               join b in db.Blocks.AsNoTracking() on u.BlockId equals b.Id
                               where units.Contains(u.Id)
                               select new { u.Id, Name = b.Name + " / " + u.UnitNumber }).ToDictionaryAsync(x => x.Id, x => x.Name, ct);
        var own = await db.PaymentReceiptFiles.AsNoTracking().Where(f => ids.Contains(f.LedgerEntryId)).Select(f => f.LedgerEntryId).ToListAsync(ct);
        var fromNotices = await db.PaymentNotices.AsNoTracking()
            .Where(n => n.PaymentLedgerEntryId != null && ids.Contains(n.PaymentLedgerEntryId.Value) && n.ReceiptPath != null).Select(n => n.PaymentLedgerEntryId!.Value).ToListAsync(ct);
        var withFile = own.Concat(fromNotices).ToHashSet();
        return payments
            .Where(p => p.UnitOccupancyId is { } who && occupancies.Contains(who)
                || lines.Any(l => l.PaymentLedgerEntryId == p.Id && l.UnitOccupancyId is { } debtor && occupancies.Contains(debtor)))
            .OrderByDescending(p => p.EntryDate).ThenByDescending(p => p.CreatedAtUtc)
            .Select(p => new MyPaymentDto(p.Id, p.UnitId!.Value, unitNames.GetValueOrDefault(p.UnitId.Value) ?? "", p.EntryDate, p.AmountMinorUnits,
                p.PaymentMethod, p.ReceiptNumber, p.Description, reversed.Contains(p.Id),
                lines.Where(l => l.PaymentLedgerEntryId == p.Id && !l.IsReleased && (l.UnitOccupancyId is null || occupancies.Contains(l.UnitOccupancyId.Value))).Select(l => new MyPaymentLine(l.Description, l.Period, l.AmountMinorUnits)).ToList(),
                withFile.Contains(p.Id)))
            .ToList();
    }

    private static Guid UserId(ClaimsPrincipal user) => Guid.TryParse(user.FindFirstValue("sub"), out var id) ? id : Guid.Empty;

    private static DateOnly Today(TimeProvider time) =>
        DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(time.GetUtcNow(), TimeZoneInfo.FindSystemTimeZoneById("Europe/Istanbul")).DateTime);

    public sealed record ReasonPayload(string? Reason);
    public sealed record PeriodPayload(string? Period);
}

/// <summary>15.12.2026: one of a resident's payments, with the charges it paid.</summary>
public sealed record MyPaymentDto(Guid Id, Guid UnitId, string Unit, DateOnly Date, long AmountMinorUnits, PaymentMethod? Method, string? ReceiptNumber,
    string Description, bool Reversed, IReadOnlyList<MyPaymentLine> Lines, bool HasReceiptFile = false);

public sealed record MyPaymentLine(string Description, string Period, long AmountMinorUnits);
