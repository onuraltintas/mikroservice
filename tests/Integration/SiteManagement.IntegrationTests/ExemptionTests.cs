using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;

namespace SiteManagement.IntegrationTests;

/// <summary>14.12.2026: the manager's or the caretaker's flat pays none of the chosen charge types; the manager's flat can move.</summary>
[Collection(SiteManagementCollection.Name)]
public sealed class ExemptionTests(SiteManagementHost host)
{
    private sealed record Site(Guid Id, Guid[] Units, HttpClient Client)
    {
        public string Url(string path) => $"/api/site-management/v1/properties/{Id}{path}";
    }

    private async Task<Site> NewSiteAsync(int units)
    {
        var manager = Guid.NewGuid();
        var id = await host.SetupAsync(manager, $"Muaf {Guid.NewGuid():N}"[..12], units);
        await using var db = host.NewDb();
        var unitIds = (await db.Units.Where(u => u.PropertyId == id).ToListAsync())
            .OrderBy(u => u.UnitNumber, SiteManagement.Application.NaturalComparer.Instance).Select(u => u.Id).ToArray();
        return new Site(id, unitIds, host.Client(manager));
    }

    private static async Task<JsonElement> Json(HttpResponseMessage response)
    {
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, $"{(int)response.StatusCode}: {text}");
        return text.Length == 0 ? default : JsonDocument.Parse(text).RootElement.Clone();
    }

    private static async Task<string?> CodeOf(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        return JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement.GetProperty("code").GetString();
    }

    private static async Task<Guid> TypeAsync(Site site, string code)
    {
        var types = await Json(await site.Client.GetAsync(site.Url("/charge-types")));
        return types.EnumerateArray().First(t => t.GetProperty("code").GetString() == code).GetProperty("id").GetGuid();
    }

    private static async Task<JsonElement> PreviewAsync(Site site, Guid type, string period, int method = 1, long amount = 1_000_00) =>
        await Json(await site.Client.PostAsJsonAsync(site.Url("/charges/preview"), new
        {
            chargeTypeId = type, method, amountMinorUnits = amount, period, dueDate = $"{period}-10", description = "Deneme",
            scope = new { includeVacant = true }, publish = false
        }));

    private static Guid[] UnitsOf(JsonElement preview) =>
        preview.GetProperty("lines").EnumerateArray().Select(l => l.GetProperty("unitId").GetGuid()).Distinct().ToArray();

    [Fact]
    public async Task The_manager_flat_pays_no_aidat_but_its_other_charges_and_its_share_goes_to_the_others()
    {
        var site = await NewSiteAsync(units: 4);
        var aidat = await TypeAsync(site, "AIDAT");
        var types = await Json(await site.Client.GetAsync(site.Url("/charge-types")));
        var other = types.EnumerateArray().Select(t => (Id: t.GetProperty("id").GetGuid(), Code: t.GetProperty("code").GetString()))
            .First(t => t.Code is not "AIDAT" and not "GECIKME").Id;

        var exemption = await Json(await site.Client.PostAsJsonAsync(site.Url("/exemptions"), new
        {
            unitId = site.Units[1], reason = 1, note = "Yönetici", chargeTypeIds = new[] { aidat }, startDate = "2026-01-01"
        }));
        Assert.True(exemption.GetProperty("isActive").GetBoolean());

        // Same amount per unit: the manager's flat gets no line, the others the full amount.
        var fixedPreview = await PreviewAsync(site, aidat, "2026-11");
        Assert.DoesNotContain(site.Units[1], UnitsOf(fixedPreview));
        Assert.Equal(3 * 1_000_00, fixedPreview.GetProperty("totalMinorUnits").GetInt64());
        Assert.Contains(fixedPreview.GetProperty("warnings").EnumerateArray(), w => w.GetString()!.Contains("muaf (Yönetici)"));

        // A total split equally: the share of the exempt flat goes to the other three.
        var split = await PreviewAsync(site, aidat, "2026-11", method: 2, amount: 900_00);
        Assert.Equal(900_00, split.GetProperty("totalMinorUnits").GetInt64());
        Assert.Equal(3, UnitsOf(split).Length);

        // Another charge type is not covered; before the start date nothing is exempt either.
        Assert.Contains(site.Units[1], UnitsOf(await PreviewAsync(site, other, "2026-11")));
        Assert.Contains(site.Units[1], UnitsOf(await PreviewAsync(site, aidat, "2025-12")));
    }

    [Fact]
    public async Task The_manager_flat_moves_to_another_unit_one_manager_at_a_time_and_can_end()
    {
        var site = await NewSiteAsync(units: 4);
        var aidat = await TypeAsync(site, "AIDAT");
        var first = await Json(await site.Client.PostAsJsonAsync(site.Url("/exemptions"), new
        {
            unitId = site.Units[0], reason = 1, chargeTypeIds = new[] { aidat }, startDate = "2026-01-01"
        }));

        // A second manager flat is refused; the caretaker's flat is a separate exemption.
        Assert.Equal("Exemption.ManagerExists", await CodeOf(await site.Client.PostAsJsonAsync(site.Url("/exemptions"), new
        {
            unitId = site.Units[2], reason = 1, chargeTypeIds = new[] { aidat }, startDate = "2026-01-01"
        })));
        Assert.Equal("Exemption.Types", await CodeOf(await site.Client.PostAsJsonAsync(site.Url("/exemptions"), new
        {
            unitId = site.Units[3], reason = 2, chargeTypeIds = Array.Empty<Guid>(), startDate = "2026-01-01"
        })));
        await Json(await site.Client.PostAsJsonAsync(site.Url("/exemptions"), new
        {
            unitId = site.Units[3], reason = 2, chargeTypeIds = new[] { aidat }, startDate = "2026-01-01"
        }));

        // The manager changes on 1 June: May still exempts the old flat, June the new one.
        var moved = await Json(await site.Client.PostAsJsonAsync(site.Url($"/exemptions/{first.GetProperty("id").GetGuid()}/move"), new
        {
            unitId = site.Units[1], date = "2026-06-01"
        }));
        Assert.Equal(site.Units[1], moved.GetProperty("unitId").GetGuid());
        var may = UnitsOf(await PreviewAsync(site, aidat, "2026-05"));
        Assert.DoesNotContain(site.Units[0], may);
        Assert.Contains(site.Units[1], may);
        var june = UnitsOf(await PreviewAsync(site, aidat, "2026-06"));
        Assert.Contains(site.Units[0], june);
        Assert.DoesNotContain(site.Units[1], june);
        Assert.DoesNotContain(site.Units[3], june);

        // No manager flat at all from 1 September.
        await Json(await site.Client.PostAsJsonAsync(site.Url($"/exemptions/{moved.GetProperty("id").GetGuid()}/end"), new { endDate = "2026-08-31" }));
        Assert.Contains(site.Units[1], UnitsOf(await PreviewAsync(site, aidat, "2026-09")));

        var list = (await Json(await site.Client.GetAsync(site.Url("/exemptions")))).EnumerateArray().ToArray();
        Assert.Equal(3, list.Length);
        await using var db = host.NewDb();
        var actions = await db.AuditLogEntries.Where(a => a.PropertyId == site.Id && a.Action.StartsWith("Exemption")).Select(a => a.Action).ToListAsync();
        Assert.Equal(["ExemptionCreated", "ExemptionCreated", "ExemptionEnded", "ExemptionMoved"], actions.Order());
    }
}
