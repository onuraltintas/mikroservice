using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;

namespace SiteManagement.IntegrationTests;

/// <summary>14.12.2026: a unit's number, floor, area or land share corrected after it was entered.</summary>
[Collection(SiteManagementCollection.Name)]
public sealed class UnitUpdateTests(SiteManagementHost host)
{
    private static string Url(Guid id, string path) => $"/api/site-management/v1/properties/{id}{path}";

    private static object Body(Guid blockId, string number, int floor = 3, decimal area = 120.5m, decimal land = 0.04m, int type = 1) =>
        new { blockId, unitNumber = number, floorNumber = floor, unitType = type, areaSquareMeters = area, landShareRatio = land };

    [Fact]
    public async Task A_manager_corrects_a_unit_and_the_change_is_logged()
    {
        var manager = Guid.NewGuid();
        var id = await host.SetupAsync(manager, $"Upd {Guid.NewGuid():N}"[..10]);
        var client = host.Client(manager);
        Guid unit, block;
        await using (var db = host.NewDb())
        {
            var first = await db.Units.OrderBy(u => u.CreatedAtUtc).FirstAsync(u => u.PropertyId == id);
            (unit, block) = (first.Id, first.BlockId);
        }

        var response = await client.PutAsJsonAsync(Url(id, $"/units/{unit}"), Body(block, " 12A "));
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, text);
        var dto = JsonDocument.Parse(text).RootElement;
        Assert.Equal("12A", dto.GetProperty("unitNumber").GetString());
        Assert.Equal(3, dto.GetProperty("floorNumber").GetInt32());

        await using (var db = host.NewDb())
        {
            var saved = await db.Units.SingleAsync(u => u.Id == unit);
            Assert.Equal(("12A", 3, 120.5m, 0.04m), (saved.UnitNumber, saved.FloorNumber, saved.AreaSquareMeters, saved.LandShareRatio));
            var entry = await db.AuditLogEntries.SingleAsync(a => a.PropertyId == id && a.Action == "UnitUpdated");
            Assert.Contains("12A", entry.DetailsJson);
        }

        // Saving the same values again writes nothing new to the log.
        Assert.True((await client.PutAsJsonAsync(Url(id, $"/units/{unit}"), Body(block, "12A"))).IsSuccessStatusCode);
        await using (var db = host.NewDb())
            Assert.Equal(1, await db.AuditLogEntries.CountAsync(a => a.PropertyId == id && a.Action == "UnitUpdated"));
    }

    [Fact]
    public async Task A_number_used_in_the_block_wrong_values_and_other_sites_are_refused()
    {
        var manager = Guid.NewGuid();
        var id = await host.SetupAsync(manager, $"Upd {Guid.NewGuid():N}"[..10]);
        var client = host.Client(manager);
        List<(Guid Id, Guid Block, string Number)> units;
        Guid foreignUnit, foreignBlock;
        await using (var db = host.NewDb())
        {
            units = (await db.Units.Where(u => u.PropertyId == id).OrderBy(u => u.CreatedAtUtc).ToListAsync())
                .Select(u => (u.Id, u.BlockId, u.UnitNumber)).ToList();
            var foreign = await db.Units.FirstAsync(u => u.PropertyId == host.OtherPropertyId);
            (foreignUnit, foreignBlock) = (foreign.Id, foreign.BlockId);
        }
        var (first, second) = (units[0], units[1]);
        Assert.Equal(first.Block, second.Block);

        var duplicate = await client.PutAsJsonAsync(Url(id, $"/units/{first.Id}"), Body(first.Block, second.Number.ToLowerInvariant()));
        Assert.Equal(HttpStatusCode.Conflict, duplicate.StatusCode);
        Assert.Equal("Unit.Duplicate", JsonDocument.Parse(await duplicate.Content.ReadAsStringAsync()).RootElement.GetProperty("code").GetString());

        Assert.Equal(HttpStatusCode.BadRequest, (await client.PutAsJsonAsync(Url(id, $"/units/{first.Id}"), Body(first.Block, ""))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PutAsJsonAsync(Url(id, $"/units/{first.Id}"), Body(first.Block, "1", area: -1))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PutAsJsonAsync(Url(id, $"/units/{first.Id}"), Body(foreignBlock, "99"))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.PutAsJsonAsync(Url(id, $"/units/{foreignUnit}"), Body(foreignBlock, "99"))).StatusCode);

        await using var check = host.NewDb();
        Assert.Equal(first.Number, (await check.Units.SingleAsync(u => u.Id == first.Id)).UnitNumber);
        Assert.NotEqual("99", (await check.Units.SingleAsync(u => u.Id == foreignUnit)).UnitNumber);
    }
}
