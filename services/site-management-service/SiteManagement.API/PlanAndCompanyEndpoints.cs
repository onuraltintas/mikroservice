using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using SiteManagement.API.Security;
using SiteManagement.Domain;
using SiteManagement.Infrastructure;
using SiteManagement.Infrastructure.Billing;

namespace SiteManagement.API;

/// <summary>Plan sections 8–9: a site's plan, and the company details the system admin keeps.</summary>
public static class PlanAndCompanyEndpoints
{
    public sealed record CompanyProfileDto(
        string BrandName, string LegalName, string Domain, string? CompanyWebsite, string? Phone, string? SecondaryPhone, string? WhatsApp,
        string? Email, string? SupportEmail, string? Address, string? City, string? TaxOffice, string? TaxNumber, string? MersisNumber,
        string? KepAddress, string? LogoUrl, string? LogoDarkUrl, string? FaviconUrl, string? Instagram, string? LinkedIn, string? X,
        string? YouTube, string? Facebook, string? WorkingHours, DateTimeOffset UpdatedAtUtc);

    public static void MapPlanAndCompanyEndpoints(this WebApplication app)
    {
        var readers = app.MapGroup("/api/site-management/v1/properties/{propertyId:guid}")
            .RequireAuthorization("SiteManagement").RequirePropertyRoles(PropertyRoleSets.Oversight);
        readers.MapGet("/plan", async (Guid propertyId, PropertyPlans plans, CancellationToken ct) => Results.Ok(await plans.GetAsync(propertyId, ct)));

        var admin = app.MapGroup("/api/site-management/v1/admin").RequireAuthorization("SiteManagementAdmin");
        admin.MapGet("/properties/{propertyId:guid}/plan-status", async (Guid propertyId, SiteManagementDbContext db, PropertyPlans plans, CancellationToken ct) =>
            await db.Properties.AnyAsync(p => p.Id == propertyId, ct) ? Results.Ok(await plans.GetAsync(propertyId, ct)) : Results.NotFound());
        admin.MapGet("/company", async (SiteManagementDbContext db, CancellationToken ct) => Results.Ok(ToDto(await LoadAsync(db, ct))));
        admin.MapPut("/company", async (CompanyProfileDto request, ClaimsPrincipal user, SiteManagementDbContext db, TimeProvider time, CancellationToken ct) =>
        {
            var errors = Validate(request);
            if (errors.Count > 0) return Results.BadRequest(new { code = "Company.Invalid", message = string.Join(" ", errors) });
            var c = await LoadAsync(db, ct);
            c.BrandName = request.BrandName.Trim();
            c.LegalName = request.LegalName.Trim();
            c.Domain = request.Domain.Trim().ToLowerInvariant();
            c.CompanyWebsite = Clean(request.CompanyWebsite);
            c.Phone = Clean(request.Phone);
            c.SecondaryPhone = Clean(request.SecondaryPhone);
            c.WhatsApp = Clean(request.WhatsApp);
            c.Email = Clean(request.Email);
            c.SupportEmail = Clean(request.SupportEmail);
            c.Address = Clean(request.Address);
            c.City = Clean(request.City);
            c.TaxOffice = Clean(request.TaxOffice);
            c.TaxNumber = Clean(request.TaxNumber);
            c.MersisNumber = Clean(request.MersisNumber);
            c.KepAddress = Clean(request.KepAddress);
            c.LogoUrl = Clean(request.LogoUrl);
            c.LogoDarkUrl = Clean(request.LogoDarkUrl);
            c.FaviconUrl = Clean(request.FaviconUrl);
            c.Instagram = Clean(request.Instagram);
            c.LinkedIn = Clean(request.LinkedIn);
            c.X = Clean(request.X);
            c.YouTube = Clean(request.YouTube);
            c.Facebook = Clean(request.Facebook);
            c.WorkingHours = Clean(request.WorkingHours);
            c.UpdatedByUserId = Guid.TryParse(user.FindFirstValue("sub"), out var id) ? id : null;
            c.UpdatedAtUtc = time.GetUtcNow();
            await db.SaveChangesAsync(ct);
            return Results.Ok(ToDto(c));
        });

        app.MapGet("/api/site-management/v1/public/company", async (SiteManagementDbContext db, HttpContext http, CancellationToken ct) =>
        {
            http.Response.Headers.CacheControl = "public, max-age=300";
            return Results.Ok(ToDto(await LoadAsync(db, ct)));
        }).AllowAnonymous();
    }

    private static async Task<CompanyProfile> LoadAsync(SiteManagementDbContext db, CancellationToken ct) =>
        await db.CompanyProfiles.FirstOrDefaultAsync(c => c.Id == CompanyProfile.SingletonId, ct)
        ?? db.CompanyProfiles.Add(new CompanyProfile { Id = CompanyProfile.SingletonId, LegalName = "OnAl Yazılım Otomasyon Eğitim ve Danışmanlık Ltd. Şti." }).Entity;

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static List<string> Validate(CompanyProfileDto r)
    {
        var errors = new List<string>();
        if (string.IsNullOrWhiteSpace(r.BrandName) || r.BrandName.Length > 80) errors.Add("Marka adı zorunludur (en çok 80 karakter).");
        if (string.IsNullOrWhiteSpace(r.LegalName) || r.LegalName.Length > 200) errors.Add("Ticari unvan zorunludur (en çok 200 karakter).");
        if (string.IsNullOrWhiteSpace(r.Domain) || r.Domain.Contains('/') || !r.Domain.Contains('.')) errors.Add("Alan adı \"onalsitetakip.com\" biçiminde olmalıdır.");
        foreach (var (label, value) in new[] { ("E-posta", r.Email), ("Destek e-postası", r.SupportEmail), ("KEP adresi", r.KepAddress) })
            if (!string.IsNullOrWhiteSpace(value) && (!value.Contains('@') || value.Length > 160)) errors.Add($"{label} geçerli değil.");
        foreach (var (label, value) in new[] { ("Şirket sitesi", r.CompanyWebsite), ("Logo", r.LogoUrl), ("Koyu logo", r.LogoDarkUrl), ("Favicon", r.FaviconUrl),
                     ("Instagram", r.Instagram), ("LinkedIn", r.LinkedIn), ("X", r.X), ("YouTube", r.YouTube), ("Facebook", r.Facebook) })
            if (!string.IsNullOrWhiteSpace(value) && (!Uri.TryCreate(value.Trim(), UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps || value.Length > 400))
                errors.Add($"{label} adresi https:// ile başlamalıdır.");
        foreach (var (label, value) in new[] { ("Telefon", r.Phone), ("İkinci telefon", r.SecondaryPhone), ("WhatsApp", r.WhatsApp) })
            if (!string.IsNullOrWhiteSpace(value) && (value.Length > 40 || value.Count(char.IsDigit) < 10)) errors.Add($"{label} geçerli değil.");
        if (!string.IsNullOrWhiteSpace(r.TaxNumber) && (r.TaxNumber.Trim().Length is not (10 or 11) || !r.TaxNumber.Trim().All(char.IsDigit)))
            errors.Add("Vergi numarası 10 (VKN) ya da 11 (TCKN) haneli olmalıdır.");
        if (!string.IsNullOrWhiteSpace(r.MersisNumber) && (r.MersisNumber.Trim().Length != 16 || !r.MersisNumber.Trim().All(char.IsDigit)))
            errors.Add("MERSİS numarası 16 haneli olmalıdır.");
        if ((r.Address?.Length ?? 0) > 400) errors.Add("Adres en çok 400 karakter olabilir.");
        foreach (var (label, value) in new[] { ("İl", r.City), ("Vergi dairesi", r.TaxOffice), ("Çalışma saatleri", r.WorkingHours) })
            if ((value?.Trim().Length ?? 0) > 160) errors.Add($"{label} en çok 160 karakter olabilir.");
        if ((r.Domain?.Trim().Length ?? 0) > 120) errors.Add("Alan adı en çok 120 karakter olabilir.");
        return errors;
    }

    private static CompanyProfileDto ToDto(CompanyProfile c) => new(c.BrandName, c.LegalName, c.Domain, c.CompanyWebsite, c.Phone, c.SecondaryPhone, c.WhatsApp,
        c.Email, c.SupportEmail, c.Address, c.City, c.TaxOffice, c.TaxNumber, c.MersisNumber, c.KepAddress, c.LogoUrl, c.LogoDarkUrl, c.FaviconUrl,
        c.Instagram, c.LinkedIn, c.X, c.YouTube, c.Facebook, c.WorkingHours, c.UpdatedAtUtc);
}
