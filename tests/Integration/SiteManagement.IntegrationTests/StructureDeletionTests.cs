using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;

namespace SiteManagement.IntegrationTests;

/// <summary>07.12.2026: a unit, a resident record or an empty block entered by mistake is removed while nothing refers to it.</summary>
[Collection(SiteManagementCollection.Name)]
public sealed class StructureDeletionTests(SiteManagementHost host)
{
    private static string Url(Guid id, string path) => $"/api/site-management/v1/properties/{id}{path}";

    private static async Task<Guid> IdOf(HttpResponseMessage response)
    {
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, text);
        return JsonDocument.Parse(text).RootElement.GetProperty("id").GetGuid();
    }

    private static async Task<string?> CodeOf(HttpResponseMessage response) =>
        JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement.GetProperty("code").GetString();

    [Fact]
    public async Task A_new_block_with_its_units_and_residents_is_removed_step_by_step_and_logged()
    {
        var manager = Guid.NewGuid();
        var id = await host.SetupAsync(manager, $"Del {Guid.NewGuid():N}"[..10]);
        var client = host.Client(manager);

        var block = await IdOf(await client.PostAsJsonAsync(Url(id, "/blocks"), new { name = "TEST", floorCount = 1 }));
        var unit = await IdOf(await client.PostAsJsonAsync(Url(id, "/units"), new { blockId = block, unitNumber = "T-1", floorNumber = 1, unitType = 1, areaSquareMeters = 0, landShareRatio = 0 }));
        var owner = await IdOf(await client.PostAsJsonAsync(Url(id, $"/units/{unit}/transfer"), new { role = 1, newFullName = "Deneme Malik", effectiveDate = "2026-12-07", closePreviousActiveOfSameRole = true }));
        await IdOf(await client.PostAsJsonAsync(Url(id, $"/units/{unit}/transfer"), new { role = 2, newFullName = "Deneme Kiracı", effectiveDate = "2026-12-07", closePreviousActiveOfSameRole = true }));

        var blockWithUnit = await client.DeleteAsync(Url(id, $"/blocks/{block}"));
        Assert.Equal(HttpStatusCode.Conflict, blockWithUnit.StatusCode);
        Assert.Equal("Block.HasUnits", await CodeOf(blockWithUnit));

        Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync(Url(id, $"/occupancies/{owner}"))).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync(Url(id, $"/units/{unit}"))).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync(Url(id, $"/blocks/{block}"))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.DeleteAsync(Url(id, $"/units/{unit}"))).StatusCode);

        await using var db = host.NewDb();
        Assert.False(await db.Units.AnyAsync(u => u.Id == unit));
        Assert.False(await db.UnitOccupancies.AnyAsync(o => o.UnitId == unit));
        Assert.False(await db.Blocks.AnyAsync(b => b.Id == block));
        var actions = await db.AuditLogEntries.Where(a => a.PropertyId == id && a.Action.EndsWith("Deleted")).Select(a => a.Action).ToListAsync();
        Assert.Equal(["BlockDeleted", "UnitDeleted", "UnitOccupancyDeleted"], actions.Order());
    }

    [Fact]
    public async Task A_unit_with_a_payment_stays_and_other_sites_are_not_reached()
    {
        var manager = Guid.NewGuid();
        var id = await host.SetupAsync(manager, $"Del {Guid.NewGuid():N}"[..10]);
        var client = host.Client(manager);
        Guid unit, account, block, foreignUnit;
        await using (var db = host.NewDb())
        {
            var first = await db.Units.FirstAsync(u => u.PropertyId == id);
            (unit, block) = (first.Id, first.BlockId);
            account = (await db.FinancialAccounts.FirstAsync(a => a.PropertyId == id)).Id;
            foreignUnit = (await db.Units.FirstAsync(u => u.PropertyId == host.OtherPropertyId)).Id;
        }

        var paid = await client.PostAsJsonAsync(Url(id, "/payments/manual"), new
        {
            unitId = unit, financialAccountId = account, paymentMethod = 1, amountMinorUnits = 1000, paymentDate = "2026-12-07", description = "deneme"
        });
        Assert.True(paid.IsSuccessStatusCode, await paid.Content.ReadAsStringAsync());

        var inUse = await client.DeleteAsync(Url(id, $"/units/{unit}"));
        Assert.Equal(HttpStatusCode.Conflict, inUse.StatusCode);
        Assert.Equal("Unit.InUse", await CodeOf(inUse));

        Assert.Equal(HttpStatusCode.NotFound, (await client.DeleteAsync(Url(id, $"/units/{foreignUnit}"))).StatusCode);

        await using (var db = host.NewDb())
        {
            Assert.True(await db.Units.AnyAsync(u => u.Id == unit));
            Assert.True(await db.Units.AnyAsync(u => u.Id == foreignUnit));
        }
        Assert.NotEqual(Guid.Empty, block);
    }

    [Fact]
    public async Task The_last_block_of_a_site_is_kept_even_when_empty()
    {
        var manager = Guid.NewGuid();
        var id = await host.SetupAsync(manager, $"Del {Guid.NewGuid():N}"[..10]);
        var client = host.Client(manager);
        List<Guid> units; Guid block;
        await using (var db = host.NewDb())
        {
            units = await db.Units.Where(u => u.PropertyId == id).Select(u => u.Id).ToListAsync();
            block = (await db.Blocks.SingleAsync(b => b.PropertyId == id)).Id;
        }
        foreach (var unit in units)
            Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync(Url(id, $"/units/{unit}"))).StatusCode);

        var last = await client.DeleteAsync(Url(id, $"/blocks/{block}"));
        Assert.Equal(HttpStatusCode.Conflict, last.StatusCode);
        Assert.Equal("Block.Last", await CodeOf(last));
    }
}
