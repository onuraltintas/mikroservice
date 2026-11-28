using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SiteManagement.Domain;

namespace SiteManagement.IntegrationTests;

/// <summary>Plan sections 8–9: trial, read-only after the plan ends (residents unaffected), unit limit, admin plan, company details.</summary>
[Collection(SiteManagementCollection.Name)]
public sealed class PlanTests(SiteManagementHost host)
{
    private static async Task<JsonElement> Json(HttpResponseMessage response)
    {
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, $"{(int)response.StatusCode}: {text}");
        return text.Length == 0 ? default : JsonDocument.Parse(text).RootElement.Clone();
    }

    private static string Url(Guid id, string path) => $"/api/site-management/v1/properties/{id}{path}";

    [Fact]
    public async Task A_site_is_read_only_for_its_management_after_the_plan_ends()
    {
        var manager = Guid.NewGuid();
        var tenant = Guid.NewGuid();
        var id = await host.SetupAsync(manager, $"Plan {Guid.NewGuid():N}"[..11]);
        var client = host.Client(manager);

        var plan = await Json(await client.GetAsync(Url(id, "/plan")));
        Assert.Contains(plan.GetProperty("status").ToString(), new[] { "1", "Trial" });
        Assert.Equal(300, plan.GetProperty("unitLimit").GetInt32());
        Assert.Equal(2, plan.GetProperty("unitCount").GetInt32());
        Assert.True(plan.GetProperty("canWrite").GetBoolean());

        Guid unit, account, block;
        await using (var db = host.NewDb())
        {
            var p = await db.Properties.FirstAsync(x => x.Id == id);
            Assert.Equal(manager, p.BillingOwnerUserId);
            p.TrialEndsAtUtc = DateTimeOffset.UtcNow.AddMinutes(-1);
            unit = await db.Units.Where(u => u.PropertyId == id).Select(u => u.Id).FirstAsync();
            block = await db.Blocks.Where(b => b.PropertyId == id).Select(b => b.Id).FirstAsync();
            var acc = await db.FinancialAccounts.FirstAsync(a => a.PropertyId == id);
            acc.ShowToResidents = true;
            account = acc.Id;
            db.PropertyMemberships.Add(new PropertyMembership { Id = Guid.NewGuid(), PropertyId = id, IdentityUserId = tenant, Role = PropertyRole.ResidentTenant, IsActive = true, CreatedAtUtc = DateTimeOffset.UtcNow });
            db.UnitOccupancies.Add(new UnitOccupancy { Id = Guid.NewGuid(), PropertyId = id, UnitId = unit, IdentityUserId = tenant, Role = OccupancyRole.Tenant,
                FullName = "Kiracı", StartDate = new DateOnly(2026, 1, 1), IsActive = true, CreatedAtUtc = DateTimeOffset.UtcNow });
            await db.SaveChangesAsync();
        }

        Assert.False((await Json(await client.GetAsync(Url(id, "/plan")))).GetProperty("canWrite").GetBoolean());
        var blocked = await client.PostAsJsonAsync(Url(id, "/broadcasts"), new { target = 1, title = "x", body = "y", push = true, email = false, alsoAnnouncement = false });
        Assert.Equal(HttpStatusCode.PaymentRequired, blocked.StatusCode);
        Assert.Equal("Plan.Expired", (await Json2(blocked)).GetProperty("code").GetString());
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync(Url(id, "/structure"))).StatusCode);

        // Residents keep paying.
        var notice = await host.Client(tenant).PostAsJsonAsync(Url(id, "/payment-notices"), new
        {
            unitId = unit, financialAccountId = account, amountMinorUnits = 10_000, transferDate = DateTime.UtcNow.ToString("yyyy-MM-dd"), senderName = "Kiracı"
        });
        Assert.Equal(HttpStatusCode.Created, notice.StatusCode);

        // The system admin gives a plan by hand: three units at most.
        var admin = host.Client(host.SystemAdmin, systemAdmin: true);
        await Json(await admin.PutAsJsonAsync($"/api/site-management/v1/admin/properties/{id}/plan", new
        {
            planName = "Apartman 3", unitCapacityLimit = 3, status = 1, monthlyLateFeePercent = 5m, planEndsAtUtc = DateTimeOffset.UtcNow.AddYears(1)
        }));
        var adminPlan = await Json(await admin.GetAsync($"/api/site-management/v1/admin/properties/{id}/plan-status"));
        Assert.Equal("Admin", adminPlan.GetProperty("source").GetString());

        await Json(await client.PostAsJsonAsync(Url(id, "/units"), new { blockId = block, unitNumber = "A-9", floorNumber = 1, unitType = 1, areaSquareMeters = 100m, landShareRatio = 0m }));
        var tooMany = await client.PostAsJsonAsync(Url(id, "/units"), new { blockId = block, unitNumber = "A-10", floorNumber = 1, unitType = 1, areaSquareMeters = 100m, landShareRatio = 0m });
        Assert.Equal(HttpStatusCode.BadRequest, tooMany.StatusCode);
        Assert.Equal("Plan.UnitLimit", (await Json2(tooMany)).GetProperty("code").GetString());
    }

    private static async Task<JsonElement> Json2(HttpResponseMessage response) => JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement.Clone();

    [Fact]
    public async Task A_trial_cannot_start_with_more_units_than_it_allows()
    {
        var response = await host.Client(Guid.NewGuid()).PostAsJsonAsync("/api/site-management/v1/properties/setup", new
        {
            name = "Dev Site", propertyType = 2, city = "Ankara", monthlyLateFeePercent = 5m, openingAccountName = "Banka", openingAccountType = 2,
            openingBalanceMinorUnits = 0, blocks = new[] { new { name = "A", floorCount = 40, unitsPerFloor = 10, unitPrefix = "A" } }
        });
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("Plan.UnitLimit", (await Json2(response)).GetProperty("code").GetString());
    }

    [Fact]
    public async Task The_company_details_are_public_and_only_the_admin_edits_them()
    {
        var anonymous = host.Factory.CreateClient();
        var company = await Json(await anonymous.GetAsync("/api/site-management/v1/public/company"));
        Assert.Equal("OnAl Site Takip", company.GetProperty("brandName").GetString());
        Assert.Equal("OnAl Yazılım Otomasyon Eğitim ve Danışmanlık Ltd. Şti.", company.GetProperty("legalName").GetString());

        var body = new Dictionary<string, object?>
        {
            ["brandName"] = "OnAl Site Takip", ["legalName"] = "OnAl Yazılım Otomasyon Eğitim ve Danışmanlık Ltd. Şti.", ["domain"] = "onalsitetakip.com",
            ["companyWebsite"] = "https://onalotomasyon.com", ["phone"] = "0505 707 20 05", ["email"] = "info@onalotomasyon.com",
            ["address"] = "Karatepe Mah. Merkez", ["city"] = "Yozgat", ["taxNumber"] = "123", ["logoUrl"] = "https://onalotomasyon.com/logo-compact-dark.svg",
            ["workingHours"] = "Hafta içi 09:00–18:00"
        };
        Assert.Equal(HttpStatusCode.Forbidden, (await host.Client(host.Manager).PutAsJsonAsync("/api/site-management/v1/admin/company", body)).StatusCode);

        var admin = host.Client(host.SystemAdmin, systemAdmin: true);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PutAsJsonAsync("/api/site-management/v1/admin/company", body)).StatusCode);
        body["taxNumber"] = "1234567890";
        body["instagram"] = "https://instagram.com/onalotomasyon";
        await Json(await admin.PutAsJsonAsync("/api/site-management/v1/admin/company", body));
        company = await Json(await anonymous.GetAsync("/api/site-management/v1/public/company"));
        Assert.Equal("1234567890", company.GetProperty("taxNumber").GetString());
        Assert.Equal("https://instagram.com/onalotomasyon", company.GetProperty("instagram").GetString());
    }

    [Fact]
    public async Task The_admin_forms_reject_invalid_values_with_a_message_instead_of_failing()
    {
        var id = await host.SetupAsync(Guid.NewGuid(), $"Val {Guid.NewGuid():N}"[..10]);
        var admin = host.Client(host.SystemAdmin, systemAdmin: true);
        var url = $"/api/site-management/v1/admin/properties/{id}/plan";

        async Task<string?> Code(HttpResponseMessage r)
        {
            Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
            var body = await Json2(r);
            Assert.False(string.IsNullOrWhiteSpace(body.GetProperty("message").GetString()));
            return body.GetProperty("code").GetString();
        }

        Assert.Equal("Plan.Invalid", await Code(await admin.PutAsJsonAsync(url, new { planName = new string('P', 81), unitCapacityLimit = 10, status = 1, monthlyLateFeePercent = 5m })));
        Assert.Equal("Plan.Invalid", await Code(await admin.PutAsJsonAsync(url, new { planName = "P", unitCapacityLimit = 10, status = 1, monthlyLateFeePercent = 25m })));
        Assert.Equal("Plan.Invalid", await Code(await admin.PutAsJsonAsync(url, new { planName = "P", unitCapacityLimit = 0, status = 1, monthlyLateFeePercent = 5m })));
        Assert.Equal("Plan.Invalid", await Code(await admin.PutAsJsonAsync(url, new { planName = "P", unitCapacityLimit = 10, status = 9, monthlyLateFeePercent = 5m })));
        var archived = await Json(await admin.PutAsJsonAsync(url, new { planName = "P", unitCapacityLimit = 10, status = 3, monthlyLateFeePercent = 10m }));
        Assert.Equal(3, archived.GetProperty("status").GetInt32());

        var cms = "/api/site-management/v1/admin/cms/sections";
        Assert.Equal("Cms.TooLong", await Code(await admin.PutAsJsonAsync(cms, new { sectionKey = "hero", title = new string('T', 201), payloadJson = "{}", isPublished = false, displayOrder = 1 })));
        Assert.Equal("Cms.InvalidJson", await Code(await admin.PutAsJsonAsync(cms, new { sectionKey = "hero", title = "Başlık", payloadJson = "{ bozuk", isPublished = false, displayOrder = 1 })));

        var company = await Json(await admin.GetAsync("/api/site-management/v1/admin/company"));
        var body = JsonSerializer.Deserialize<Dictionary<string, object?>>(company.GetRawText())!;
        body["workingHours"] = new string('S', 161);
        Assert.Equal("Company.Invalid", await Code(await admin.PutAsJsonAsync("/api/site-management/v1/admin/company", body)));
    }
}
