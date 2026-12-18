using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SiteManagement.Domain;

namespace SiteManagement.IntegrationTests;

/// <summary>
/// 14.12.2026: a resident's details are corrected in place, past residents stay visible with what they owe, and a resident
/// change while the person leaving still owes needs the manager to acknowledge that the debt stays with them.
/// </summary>
[Collection(SiteManagementCollection.Name)]
public sealed class ResidentHistoryTests(SiteManagementHost host)
{
    private static async Task<JsonElement> Json(HttpResponseMessage response)
    {
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, $"{(int)response.StatusCode}: {text}");
        return text.Length == 0 ? default : JsonDocument.Parse(text).RootElement.Clone();
    }

    [Fact]
    public async Task Past_residents_keep_their_debt_and_a_change_with_open_debt_is_acknowledged()
    {
        var manager = Guid.NewGuid();
        var id = await host.SetupAsync(manager, $"Sakin {Guid.NewGuid():N}"[..12], 2);
        Guid unit;
        await using (var db = host.NewDb()) unit = (await db.Units.Where(u => u.PropertyId == id).OrderBy(u => u.UnitNumber).FirstAsync()).Id;
        var client = host.Client(manager);
        string Url(string path) => $"/api/site-management/v1/properties/{id}{path}";
        object Transfer(string name, string date, bool ack = false) => new
        {
            role = 2, newFullName = name, phoneNumber = "0532 000 00 00", email = (string?)null, effectiveDate = date,
            closePreviousActiveOfSameRole = true, acknowledgeOpenDebt = ack
        };

        // A tenant with no debt leaves without a question.
        await Json(await client.PostAsJsonAsync(Url($"/units/{unit}/transfer"), Transfer("Ilk Kiraci", "2026-01-01")));
        var first = await Json(await client.PostAsJsonAsync(Url($"/units/{unit}/transfer"), Transfer("Mehmet Yilmz", "2026-02-01")));
        var tenant = first.GetProperty("id").GetGuid();

        var types = await Json(await client.GetAsync(Url("/charge-types")));
        var aidat = types.EnumerateArray().First(t => t.GetProperty("code").GetString() == "AIDAT").GetProperty("id").GetGuid();
        await Json(await client.PostAsJsonAsync(Url("/charges"), new
        {
            chargeTypeId = aidat, method = 1, amountMinorUnits = 1_500_00, period = "2026-11", dueDate = "2026-11-10", description = "Kasım",
            scope = new { unitIds = new[] { unit } }, publish = true
        }));

        // The typo in the name is corrected; the charge shows the corrected name, its amount is untouched.
        var fixedPerson = await Json(await client.PutAsJsonAsync(Url($"/occupancies/{tenant}"), new { fullName = " Mehmet Yılmaz ", phoneNumber = "0533 111 22 33", email = "m@ornek.com" }));
        Assert.Equal("Mehmet Yılmaz", fixedPerson.GetProperty("fullName").GetString());
        var blank = await client.PutAsJsonAsync(Url($"/occupancies/{tenant}"), new { fullName = "  ", phoneNumber = (string?)null, email = (string?)null });
        Assert.Equal(HttpStatusCode.BadRequest, blank.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.PutAsJsonAsync(Url($"/occupancies/{Guid.NewGuid()}"), new { fullName = "X" })).StatusCode);
        await using (var db = host.NewDb())
        {
            var charge = await db.Charges.SingleAsync(c => c.PropertyId == id && c.UnitOccupancyId == tenant);
            Assert.Equal(("Mehmet Yılmaz", 1_500_00L), (charge.DebtorName, charge.AmountMinorUnits));
            Assert.Equal(1, await db.AuditLogEntries.CountAsync(a => a.PropertyId == id && a.Action == "OccupancyUpdated"));
        }

        // He leaves owing 1,500: the change is refused until the manager acknowledges it, and nothing is written meanwhile.
        var refused = await client.PostAsJsonAsync(Url($"/units/{unit}/transfer"), Transfer("Yeni Kiraci", "2026-12-01"));
        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        var body = JsonDocument.Parse(await refused.Content.ReadAsStringAsync()).RootElement;
        Assert.Equal("Occupancy.OpenDebt", body.GetProperty("code").GetString());
        Assert.Equal(1_500_00, body.GetProperty("openMinorUnits").GetInt64());
        Assert.Contains("Mehmet Yılmaz", body.GetProperty("message").GetString());
        await using (var db = host.NewDb())
            Assert.True((await db.UnitOccupancies.SingleAsync(o => o.Id == tenant)).IsActive);

        await Json(await client.PostAsJsonAsync(Url($"/units/{unit}/transfer"), Transfer("Yeni Kiraci", "2026-12-01", ack: true)));
        await using (var db = host.NewDb())
        {
            var audit = await db.AuditLogEntries.Where(a => a.PropertyId == id && a.Action == "UnitOccupancyTransferred" && a.DetailsJson != null).SingleAsync();
            Assert.Contains("150000", audit.DetailsJson);
        }

        // Everyone who lived there, current first; the debt stays with the person who left.
        var residents = (await Json(await client.GetAsync(Url($"/units/{unit}/residents")))).EnumerateArray().ToArray();
        Assert.Equal(3, residents.Length);
        Assert.Equal("Yeni Kiraci", residents[0].GetProperty("fullName").GetString());
        Assert.True(residents[0].GetProperty("isActive").GetBoolean());
        Assert.Equal(0, residents[0].GetProperty("openMinorUnits").GetInt64());
        var left = residents.Single(r => r.GetProperty("id").GetGuid() == tenant);
        Assert.False(left.GetProperty("isActive").GetBoolean());
        // The person leaving lived there until the day before the new tenant arrived.
        Assert.Equal("2026-11-30", left.GetProperty("endDate").GetString());
        Assert.Equal((1_500_00L, 0L, 1_500_00L), (left.GetProperty("chargedMinorUnits").GetInt64(), left.GetProperty("paidMinorUnits").GetInt64(), left.GetProperty("openMinorUnits").GetInt64()));
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(Url($"/units/{Guid.NewGuid()}/residents"))).StatusCode);
    }

    [Fact]
    public async Task A_tenant_moves_out_without_a_successor_and_the_owner_pays_from_then_on()
    {
        var manager = Guid.NewGuid();
        var id = await host.SetupAsync(manager, $"Cikis {Guid.NewGuid():N}"[..12], 2);
        Guid unit;
        await using (var db = host.NewDb()) unit = (await db.Units.Where(u => u.PropertyId == id).OrderBy(u => u.UnitNumber).FirstAsync()).Id;
        var client = host.Client(manager);
        string Url(string path) => $"/api/site-management/v1/properties/{id}{path}";
        var owner = (await Json(await client.PostAsJsonAsync(Url($"/units/{unit}/transfer"),
            new { role = 1, newFullName = "Fatma Malik", effectiveDate = "2024-01-01", closePreviousActiveOfSameRole = true }))).GetProperty("id").GetGuid();
        var tenant = (await Json(await client.PostAsJsonAsync(Url($"/units/{unit}/transfer"),
            new { role = 2, newFullName = "Burak Kiraci", effectiveDate = "2024-02-01", closePreviousActiveOfSameRole = true }))).GetProperty("id").GetGuid();

        var types = await Json(await client.GetAsync(Url("/charge-types")));
        var aidat = types.EnumerateArray().First(t => t.GetProperty("code").GetString() == "AIDAT").GetProperty("id").GetGuid();
        async Task Charge(string period) => await Json(await client.PostAsJsonAsync(Url("/charges"), new
        {
            chargeTypeId = aidat, method = 1, amountMinorUnits = 1_500_00, period, dueDate = $"{period}-10", description = period,
            scope = new { unitIds = new[] { unit } }, publish = true
        }));
        await Charge("2026-08");

        // An owner is never closed alone, and a date before the tenant arrived is refused.
        var ownerEnd = await client.PostAsJsonAsync(Url($"/occupancies/{owner}/end"), new { lastDay = "2026-08-31" });
        Assert.Equal(HttpStatusCode.BadRequest, ownerEnd.StatusCode);
        Assert.Contains("Occupancy.OwnerNeedsSuccessor", await ownerEnd.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync(Url($"/occupancies/{tenant}/end"), new { lastDay = "2024-01-15" })).StatusCode);

        // He leaves owing August: refused until acknowledged, then the debt stays with him.
        var refused = await client.PostAsJsonAsync(Url($"/occupancies/{tenant}/end"), new { lastDay = "2026-08-31" });
        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        Assert.Equal(1_500_00, JsonDocument.Parse(await refused.Content.ReadAsStringAsync()).RootElement.GetProperty("openMinorUnits").GetInt64());
        var ended = await Json(await client.PostAsJsonAsync(Url($"/occupancies/{tenant}/end"), new { lastDay = "2026-08-31", acknowledgeOpenDebt = true }));
        Assert.False(ended.GetProperty("isActive").GetBoolean());
        Assert.Equal("2026-08-31", ended.GetProperty("endDate").GetString());
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync(Url($"/occupancies/{tenant}/end"), new { lastDay = "2026-08-31" })).StatusCode);

        // September goes to the owner; August stays with the tenant who left.
        await Charge("2026-09");
        await using var check = host.NewDb();
        var charges = await check.Charges.Where(c => c.UnitId == unit).OrderBy(c => c.Period).ToListAsync();
        Assert.Equal([(tenant, "2026-08"), (owner, "2026-09")], charges.Select(c => (c.UnitOccupancyId!.Value, c.Period)));
        Assert.True(await check.AuditLogEntries.AnyAsync(a => a.PropertyId == id && a.Action == "UnitOccupancyEnded"));
    }
}
