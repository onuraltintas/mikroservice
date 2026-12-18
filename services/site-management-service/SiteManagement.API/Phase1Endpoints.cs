using Microsoft.EntityFrameworkCore;
using SiteManagement.Application.Charges;
using SiteManagement.Infrastructure.Billing;
using System.Security.Claims;
using SiteManagement.Application;
using SiteManagement.API.Security;
using SiteManagement.Infrastructure;

namespace SiteManagement.API;

public static class Phase1Endpoints
{
    public static void MapPhase1Endpoints(this WebApplication app)
    {
        // ---- Public CMS & Inquiry ----
        var publicGroup = app.MapGroup("/api/site-management/v1/cms").AllowAnonymous();

        publicGroup.MapPost("/inquiries", async (
            CreateContactInquiryRequest request,
            ISiteManagementOperations ops,
            SiteManagementDbContext db,
            MassTransit.IPublishEndpoint publish,
            ContactCaptcha captcha,
            CancellationToken ct) =>
        {
            // A bot that filled the hidden field is told "sent" and nothing is kept or e-mailed.
            if (!string.IsNullOrWhiteSpace(request.Website))
                return Results.Created("/api/site-management/v1/cms/inquiries", new { id = Guid.Empty });
            var invalid = ContactInquiryEndpoints.Validate(request);
            if (invalid is not null)
                return Results.BadRequest(new { code = "Validation.Required", message = invalid });
            if (!await captcha.AcceptedAsync(request.CaptchaToken, ct))
                return Results.Json(new { code = "Captcha.Failed", message = "Güvenlik doğrulaması tamamlanamadı. Sayfayı yenileyip yeniden deneyin." },
                    statusCode: StatusCodes.Status403Forbidden);

            var created = await ops.CreateInquiryAsync(request, ct);
            // The e-mail to the company goes through the outbox with its own save.
            await ContactInquiryEndpoints.NotifyCompanyAsync(created, db, publish, ct);
            await db.SaveChangesAsync(ct);
            return Results.Created($"/api/site-management/v1/admin/cms/inquiries/{created.Id}", created);
        });

        // ---- SystemAdmin Endpoints (consumed by clients/admin-panel) ----
        var adminGroup = app.MapGroup("/api/site-management/v1/admin").RequireAuthorization("SiteManagementAdmin");

        // 14.12.2026: the old desktop program's history moved into an empty site once; dryRun reports without writing.
        adminGroup.MapGet("/properties/{propertyId:guid}/legacy-import", async (Guid propertyId, SiteManagement.Infrastructure.Imports.LegacyImport import, CancellationToken ct) =>
            await import.TargetAsync(propertyId, ct) is { } target ? Results.Ok(target) : Results.NotFound());
        adminGroup.MapPost("/properties/{propertyId:guid}/legacy-import", async (
            Guid propertyId, LegacyImportRequest request, ClaimsPrincipal user, SiteManagement.Infrastructure.Imports.LegacyImport import, CancellationToken ct) =>
        {
            try { return Results.Ok(await import.RunAsync(propertyId, request, GetUserId(user), ct)); }
            catch (LegacyImportException ex) { return Results.BadRequest(new { code = ex.Code, message = ex.Message, errors = ex.Errors }); }
        }).WithMetadata(new Microsoft.AspNetCore.Mvc.RequestSizeLimitAttribute(20 * 1024 * 1024));

        adminGroup.MapGet("/cms/sections", async (ISiteManagementOperations ops, CancellationToken ct) =>
            Results.Ok(await ops.GetAllCmsSectionsAsync(ct)));

        adminGroup.MapPut("/cms/sections", async (
            UpsertCmsSectionRequest request,
            ClaimsPrincipal user,
            ISiteManagementOperations ops,
            CancellationToken ct) =>
        {
            if (string.IsNullOrWhiteSpace(request.SectionKey) || string.IsNullOrWhiteSpace(request.Title))
                return Results.BadRequest(new { code = "Cms.InvalidSection", message = "Bölüm anahtarı ve başlık zorunludur." });
            // Longer values used to fail in the database with a 500 (28.11.2026).
            if (request.SectionKey.Trim().Length > 80 || request.Title.Trim().Length > 200 || (request.Subtitle?.Trim().Length ?? 0) > 400)
                return Results.BadRequest(new { code = "Cms.TooLong", message = "Bölüm anahtarı en çok 80, başlık 200, alt başlık 400 karakter olabilir." });
            if (!IsJson(request.PayloadJson))
                return Results.BadRequest(new { code = "Cms.InvalidJson", message = "Ek içerik geçerli bir JSON olmalıdır (boş bırakılırsa {})." });

            var saved = await ops.UpsertCmsSectionAsync(request, GetUserId(user), ct);
            return Results.Ok(saved);
        });

        adminGroup.MapGet("/cms/inquiries", async (ISiteManagementOperations ops, CancellationToken ct) =>
            Results.Ok(await ops.GetInquiriesAsync(ct)));

        adminGroup.MapPost("/cms/inquiries/{inquiryId:guid}/review", async (
            Guid inquiryId,
            ISiteManagementOperations ops,
            CancellationToken ct) =>
        {
            var ok = await ops.MarkInquiryReviewedAsync(inquiryId, ct);
            return ok ? Results.NoContent() : Results.NotFound();
        });

        adminGroup.MapGet("/properties", async (ISiteManagementOperations ops, CancellationToken ct) =>
            Results.Ok(await ops.GetAllPropertiesForAdminAsync(ct)));

        adminGroup.MapPut("/properties/{propertyId:guid}/plan", async (
            Guid propertyId,
            UpdateAdminPropertyPlanRequest request,
            ClaimsPrincipal user,
            ISiteManagementOperations ops,
            CancellationToken ct) =>
        {
            var invalid = ValidatePlan(request);
            if (invalid is not null) return Results.BadRequest(new { code = "Plan.Invalid", message = invalid });
            var updated = await ops.UpdateAdminPropertyPlanAsync(propertyId, request, GetUserId(user), ct);
            return updated is null ? Results.NotFound() : Results.Ok(updated);
        });

        // ---- Product Endpoints (PropertyManager / Auditor / Resident / SystemAdmin View-As) ----
        var api = app.MapGroup("/api/site-management/v1").RequireAuthorization("SiteManagement");
        var structureReaders = api.MapGroup("").RequirePropertyRoles(PropertyRoleSets.StructureReaders);
        var managers = api.MapGroup("").RequirePropertyRoles(PropertyRoleSets.Manager);

        api.MapPost("/properties/setup", async (
            PropertySetupRequest request,
            ClaimsPrincipal user,
            ISiteManagementOperations ops,
            SiteManagementDbContext db,
            IConfiguration configuration,
            TimeProvider time,
            CancellationToken ct) =>
        {
            if (string.IsNullOrWhiteSpace(request.Name))
                return Results.BadRequest(new { code = "Property.NameRequired", message = "Apartman / site adı zorunludur." });

            // Plan section 8: a new site starts a free trial, paid for later by the manager who set it up.
            var trialUnits = configuration.GetValue("SiteManagement:TrialUnitLimit", 300);
            var requested = request.Blocks.Count == 0 ? 8 : request.Blocks.Sum(b => Math.Max(1, b.FloorCount) * Math.Max(1, b.UnitsPerFloor));
            if (requested > trialUnits)
                return Results.BadRequest(new { code = "Plan.UnitLimit", message = $"Deneme sürümünde en çok {trialUnits} daire açılabilir. Daha büyük siteler için bizimle iletişime geçin." });

            var structure = await ops.SetupPropertyAsync(request, GetUserId(user), ct);
            var created = await db.Properties.FirstAsync(p => p.Id == structure.PropertyId, ct);
            created.BillingOwnerUserId = GetUserId(user);
            created.TrialEndsAtUtc = time.GetUtcNow().AddDays(configuration.GetValue("SiteManagement:TrialDays", 30));
            created.UnitCapacityLimit = trialUnits;
            created.PlanName = "Deneme";
            await db.SaveChangesAsync(ct);
            return Results.Created($"/api/site-management/v1/properties/{structure.PropertyId}/structure", structure);
        });

        api.MapGet("/properties", async (
            ClaimsPrincipal user,
            ISiteManagementOperations ops,
            CancellationToken ct) =>
        {
            var isAdmin = user.IsInRole("SystemAdmin");
            var list = await ops.GetUserPropertiesAsync(GetUserId(user), isAdmin, ct);
            return Results.Ok(list);
        });

        structureReaders.MapGet("/properties/{propertyId:guid}/structure", async (
            Guid propertyId,
            ISiteManagementOperations ops,
            CancellationToken ct) =>
        {
            var structure = await ops.GetPropertyStructureAsync(propertyId, ct);
            return structure is null ? Results.NotFound() : Results.Ok(structure);
        });

        managers.MapPost("/properties/{propertyId:guid}/blocks", async (
            Guid propertyId,
            CreateBlockRequest request,
            ClaimsPrincipal user,
            ISiteManagementOperations ops,
            CancellationToken ct) =>
        {
            if (string.IsNullOrWhiteSpace(request.Name))
                return Results.BadRequest(new { code = "Block.NameRequired", message = "Blok adı zorunludur." });

            var block = await ops.AddBlockAsync(propertyId, request, GetUserId(user), ct);
            return block is null ? Results.NotFound() : Results.Created($"/api/site-management/v1/properties/{propertyId}/structure", block);
        });

        managers.MapPost("/properties/{propertyId:guid}/units", async (
            Guid propertyId,
            CreateUnitRequest request,
            PropertyPlans plans,
            ClaimsPrincipal user,
            ISiteManagementOperations ops,
            CancellationToken ct) =>
        {
            if (string.IsNullOrWhiteSpace(request.UnitNumber))
                return Results.BadRequest(new { code = "Unit.NumberRequired", message = "Daire numarası zorunludur." });
            try { await plans.EnsureUnitsAsync(propertyId, 1, ct); }
            catch (FinanceRuleException ex) { return Results.BadRequest(new { code = ex.Code, message = ex.Message }); }

            var unit = await ops.AddUnitAsync(propertyId, request, GetUserId(user), ct);
            return unit is null ? Results.NotFound() : Results.Created($"/api/site-management/v1/properties/{propertyId}/structure", unit);
        });

        managers.MapPost("/properties/{propertyId:guid}/units/{unitId:guid}/transfer", async (
            Guid propertyId,
            Guid unitId,
            TransferOccupancyRequest request,
            ClaimsPrincipal user,
            ISiteManagementOperations ops,
            CancellationToken ct) =>
        {
            if (string.IsNullOrWhiteSpace(request.NewFullName))
                return Results.BadRequest(new { code = "Occupancy.NameRequired", message = "Yeni sakin adı zorunludur." });

            var result = await ops.TransferOccupancyAsync(propertyId, unitId, request, GetUserId(user), ct);
            if (result is null) return Results.NotFound();
            return result.Code is null ? Results.Ok(result.Occupancy)
                : Results.Conflict(new { code = result.Code, message = result.Message, openMinorUnits = result.OpenMinorUnits });
        });

        // 18.12.2026: a tenant moves out and nobody moves in.
        managers.MapPost("/properties/{propertyId:guid}/occupancies/{occupancyId:guid}/end", async (
            Guid propertyId, Guid occupancyId, EndOccupancyRequest request, ClaimsPrincipal user, ISiteManagementOperations ops, CancellationToken ct) =>
        {
            var result = await ops.EndOccupancyAsync(propertyId, occupancyId, request, GetUserId(user), ct);
            if (result is null) return Results.NotFound();
            if (result.Code is null) return Results.Ok(result.Occupancy);
            return result.Code == "Occupancy.OpenDebt"
                ? Results.Conflict(new { code = result.Code, message = result.Message, openMinorUnits = result.OpenMinorUnits })
                : Results.BadRequest(new { code = result.Code, message = result.Message });
        });

        // 14.12.2026: a resident's name, phone or e-mail corrected.
        managers.MapPut("/properties/{propertyId:guid}/occupancies/{occupancyId:guid}", async (
            Guid propertyId, Guid occupancyId, UpdateOccupancyRequest request, ClaimsPrincipal user, ISiteManagementOperations ops, CancellationToken ct) =>
        {
            var result = await ops.UpdateOccupancyAsync(propertyId, occupancyId, request, GetUserId(user), ct);
            if (result.Occupancy is not null) return Results.Ok(result.Occupancy);
            return result.Code is null ? Results.NotFound() : Results.BadRequest(new { code = result.Code, message = result.Message });
        });

        managers.MapPost("/properties/{propertyId:guid}/units/bulk-import-csv", async (
            Guid propertyId,
            BulkCsvImportPayload payload,
            PropertyPlans plans,
            ClaimsPrincipal user,
            ISiteManagementOperations ops,
            CancellationToken ct) =>
        {
            var (rows, errors) = UnitCsvImportParser.Parse(payload.CsvContent);
            if (errors.Count > 0 && rows.Count == 0)
                return Results.BadRequest(new { code = "Import.InvalidCsv", errors });
            try { await plans.EnsureUnitsAsync(propertyId, rows.Count, ct); }
            catch (FinanceRuleException ex) { return Results.BadRequest(new { code = ex.Code, message = ex.Message }); }

            var result = await ops.BulkImportUnitsAsync(propertyId, rows, GetUserId(user), ct);
            return Results.Ok(result with { Warnings = [.. result.Warnings, .. errors] });
        });

        // 07.12.2026: the list as an Excel file (or CSV), filled in from the template below.
        managers.MapPost("/properties/{propertyId:guid}/units/import", async (
            Guid propertyId,
            IFormFile file,
            PropertyPlans plans,
            ClaimsPrincipal user,
            ISiteManagementOperations ops,
            CancellationToken ct) =>
        {
            if (file.Length == 0 || file.Length > 5 * 1024 * 1024)
                return Results.BadRequest(new { code = "Import.Size", message = "Dosya 5 MB'tan küçük olmalıdır." });
            await using var ms = new MemoryStream();
            await file.CopyToAsync(ms, ct);
            var bytes = ms.ToArray();
            if (SiteManagement.Infrastructure.Imports.UnitImportFile.IsOldExcel(bytes))
                return Results.BadRequest(new { code = "Import.OldExcel", message = "Eski Excel (.xls) dosyası okunamıyor. Excel'de \"Farklı kaydet → Excel Çalışma Kitabı (.xlsx)\" ile kaydedip yükleyin ya da şablonu kullanın." });
            var (rows, errors) = SiteManagement.Infrastructure.Imports.UnitImportFile.Parse(bytes);
            if (rows.Count == 0)
                return Results.BadRequest(new { code = "Import.Empty", message = errors.FirstOrDefault() ?? "Dosyada daire satırı bulunamadı.", errors });
            try { await plans.EnsureUnitsAsync(propertyId, rows.Count, ct); }
            catch (FinanceRuleException ex) { return Results.BadRequest(new { code = ex.Code, message = ex.Message }); }

            var result = await ops.BulkImportUnitsAsync(propertyId, rows, GetUserId(user), ct);
            return Results.Ok(result with { Warnings = [.. result.Warnings, .. errors] });
        }).DisableAntiforgery();

        // 07.12.2026: a unit, a resident record or an empty block entered by mistake (an import, say) can be removed while nothing
        // refers to it yet; anything with charges, payments, an account or a membership is refused with 409.
        // 14.12.2026: a unit's details corrected (a wrong number, floor, area or land share from an import, say).
        managers.MapPut("/properties/{propertyId:guid}/units/{unitId:guid}", async (
            Guid propertyId, Guid unitId, UpdateUnitRequest request, ClaimsPrincipal user, ISiteManagementOperations ops, CancellationToken ct) =>
        {
            if (ValidateUnit(request) is { } invalid) return Results.BadRequest(new { code = "Unit.Invalid", message = invalid });
            var result = await ops.UpdateUnitAsync(propertyId, unitId, request, GetUserId(user), ct);
            return result switch
            {
                { Unit: { } unit } => Results.Ok(unit),
                { Code: null } => Results.NotFound(),
                { Code: "Unit.BlockNotFound" } => Results.BadRequest(new { code = result.Code, message = result.Message }),
                _ => Results.Conflict(new { code = result.Code, message = result.Message })
            };
        });

        managers.MapDelete("/properties/{propertyId:guid}/units/{unitId:guid}", async (Guid propertyId, Guid unitId, ClaimsPrincipal user, ISiteManagementOperations ops, CancellationToken ct) =>
            DeleteResult(await ops.DeleteUnitAsync(propertyId, unitId, GetUserId(user), ct)));
        managers.MapDelete("/properties/{propertyId:guid}/occupancies/{occupancyId:guid}", async (Guid propertyId, Guid occupancyId, ClaimsPrincipal user, ISiteManagementOperations ops, CancellationToken ct) =>
            DeleteResult(await ops.DeleteOccupancyAsync(propertyId, occupancyId, GetUserId(user), ct)));
        managers.MapDelete("/properties/{propertyId:guid}/blocks/{blockId:guid}", async (Guid propertyId, Guid blockId, ClaimsPrincipal user, ISiteManagementOperations ops, CancellationToken ct) =>
            DeleteResult(await ops.DeleteBlockAsync(propertyId, blockId, GetUserId(user), ct)));

        structureReaders.MapGet("/properties/{propertyId:guid}/units/export", async (Guid propertyId, SiteManagementDbContext db, CancellationToken ct) =>
            Results.File(await SiteManagement.Infrastructure.Imports.UnitImportFile.ExportAsync(db, propertyId, ct),
                SiteManagement.Infrastructure.Imports.UnitImportFile.XlsxContentType, "daireler-ve-sakinler.xlsx"));

        managers.MapGet("/properties/{propertyId:guid}/units/import-template", (Guid propertyId) =>
            Results.File(SiteManagement.Infrastructure.Imports.UnitImportFile.Template(),
                SiteManagement.Infrastructure.Imports.UnitImportFile.XlsxContentType,
                SiteManagement.Infrastructure.Imports.UnitImportFile.TemplateFileName));
    }

    private static string? ValidateUnit(UpdateUnitRequest r)
    {
        var number = r.UnitNumber?.Trim() ?? "";
        if (number.Length == 0) return "Daire numarası zorunludur.";
        if (number.Length > 32) return "Daire numarası en çok 32 karakter olabilir.";
        if (r.FloorNumber is < -10 or > 200) return "Kat -10 ile 200 arasında olmalıdır.";
        if (!Enum.IsDefined(r.UnitType)) return "Daire türü geçerli değil.";
        if (r.AreaSquareMeters is < 0 or > 1_000_000) return "Metrekare 0 ile 1.000.000 arasında olmalıdır.";
        if (r.LandShareRatio is < 0 or > 9999) return "Arsa payı 0 ile 9999 arasında olmalıdır.";
        return null;
    }

    private static IResult DeleteResult(StructureDeleteResult result) => result.Outcome switch
    {
        StructureDeleteOutcome.Deleted => Results.NoContent(),
        StructureDeleteOutcome.NotFound => Results.NotFound(),
        _ => Results.Conflict(new { code = result.Code, message = result.Message })
    };

    private static bool IsJson(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return true;
        try { using var _ = System.Text.Json.JsonDocument.Parse(value); return true; }
        catch (System.Text.Json.JsonException) { return false; }
    }

    /// <summary>The admin plan form: the same late-fee range as the site's finance settings (0–10 %).</summary>
    private static string? ValidatePlan(UpdateAdminPropertyPlanRequest r)
    {
        if ((r.PlanName?.Trim().Length ?? 0) > 80) return "Paket adı en çok 80 karakter olabilir.";
        if (r.UnitCapacityLimit < 1) return "Daire kapasite limiti en az 1 olmalıdır.";
        if (r.MonthlyLateFeePercent is < 0 or > 10) return "Aylık gecikme oranı %0 ile %10 arasında olmalıdır.";
        if (!Enum.IsDefined(r.Status)) return "Durum geçerli değil.";
        if (r.SmsMonthlyLimit is < 0 or > 100_000) return "Aylık SMS hakkı 0 ile 100.000 arasında olmalıdır.";
        return null;
    }

    private static Guid GetUserId(ClaimsPrincipal user)
    {
        var raw = user.FindFirstValue("sub");
        return Guid.TryParse(raw, out var id) ? id : Guid.Empty;
    }

    public sealed record BulkCsvImportPayload(string CsvContent);
}
