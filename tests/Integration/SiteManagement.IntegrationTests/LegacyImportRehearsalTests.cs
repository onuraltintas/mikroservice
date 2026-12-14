using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using SiteManagement.Domain;

namespace SiteManagement.IntegrationTests;

/// <summary>
/// 14.12.2026: a rehearsal of the real move from the old program, run by hand on the machine that holds the package.
/// Set LEGACY_PACKAGE (aktarim-paketi.json) and LEGACY_EXPECTED (.mutabakat.json); without them the test does nothing.
/// It builds a site shaped like the real one (H and G blocks, 16 units each, a bank account), imports into it and checks every
/// total and every unit's balance against the numbers computed from the old database. No personal data is kept in the repository.
/// </summary>
[Collection(SiteManagementCollection.Name)]
public sealed class LegacyImportRehearsalTests(SiteManagementHost host)
{
    [Fact]
    public async Task The_real_package_imports_with_the_totals_of_the_old_program()
    {
        var packagePath = Environment.GetEnvironmentVariable("LEGACY_PACKAGE");
        var expectedPath = Environment.GetEnvironmentVariable("LEGACY_EXPECTED");
        if (string.IsNullOrEmpty(packagePath) || string.IsNullOrEmpty(expectedPath)) return;

        var manager = Guid.NewGuid();
        var setup = await host.Client(manager).PostAsJsonAsync("/api/site-management/v1/properties/setup", new
        {
            name = "Prova Sitesi", propertyType = 2, city = "Yozgat", monthlyLateFeePercent = 5m,
            openingAccountName = "Banka", openingAccountType = 2, bankName = "Banka", iban = "TR000000000000000000000000", openingBalanceMinorUnits = 0,
            blocks = new[]
            {
                new { name = "H Blok", floorCount = 8, unitsPerFloor = 2, unitPrefix = "H" },
                new { name = "G Blok", floorCount = 8, unitsPerFloor = 2, unitPrefix = "G" }
            }
        });
        setup.EnsureSuccessStatusCode();
        var id = (await setup.Content.ReadFromJsonAsync<JsonObject>())!["propertyId"]!.GetValue<Guid>();
        Guid account;
        await using (var db = host.NewDb()) account = (await db.FinancialAccounts.FirstAsync(a => a.PropertyId == id)).Id;

        var package = JsonNode.Parse(await File.ReadAllTextAsync(packagePath))!;
        var admin = host.Client(host.SystemAdmin, systemAdmin: true);
        var url = $"/api/site-management/v1/admin/properties/{id}/legacy-import";
        object Body(bool dryRun) => new
        {
            package,
            options = new
            {
                financialAccountId = account, paymentMethod = 2,
                blockNames = new Dictionary<string, string> { ["H"] = "H Blok", ["G"] = "G Blok" },
                newUnits = new[] { new { block = "G", number = 0, unitType = 4 } }, dryRun
            }
        };

        async Task<JsonElement> Run(bool dryRun)
        {
            var response = await admin.PostAsJsonAsync(url, Body(dryRun));
            var text = await response.Content.ReadAsStringAsync();
            Assert.True(response.IsSuccessStatusCode, text);
            await File.WriteAllTextAsync(Path.Combine(Path.GetDirectoryName(packagePath)!, dryRun ? ".prova-deneme.json" : ".prova-aktarim.json"), text);
            return JsonDocument.Parse(text).RootElement.Clone();
        }

        var dry = await Run(true);
        var real = await Run(false);
        Assert.Equal(dry.GetProperty("openMinorUnits").GetInt64(), real.GetProperty("openMinorUnits").GetInt64());

        var expected = JsonDocument.Parse(await File.ReadAllTextAsync(expectedPath)).RootElement;
        var summary = expected.GetProperty("summary");
        long Tl(string key) => (long)Math.Round(summary.GetProperty(key).GetDecimal() * 100m);
        Assert.Equal(summary.GetProperty("Borç kaydı").GetInt32(), real.GetProperty("charges").GetInt32());
        Assert.Equal(Tl("Borç (muaf hariç)"), real.GetProperty("chargedMinorUnits").GetInt64());
        Assert.Equal(summary.GetProperty("Muaf kayıt").GetInt32(), real.GetProperty("exemptCharges").GetInt32());
        Assert.Equal(Tl("Muaf tutar"), real.GetProperty("exemptMinorUnits").GetInt64());
        Assert.Equal(summary.GetProperty("Ödeme").GetInt32(), real.GetProperty("payments").GetInt32());
        Assert.Equal(Tl("Ödenen"), real.GetProperty("paidMinorUnits").GetInt64());
        Assert.Equal(Tl("Açık borç"), real.GetProperty("openMinorUnits").GetInt64());
        Assert.Equal(Tl("Avans"), real.GetProperty("creditMinorUnits").GetInt64());
        Assert.Equal(summary.GetProperty("Gider").GetInt32(), real.GetProperty("expenses").GetInt32());
        Assert.Equal(Tl("Gider tutarı"), real.GetProperty("expenseMinorUnits").GetInt64());

        var units = real.GetProperty("units").EnumerateArray().ToDictionary(u => u.GetProperty("unit").GetString()!);
        foreach (var row in expected.GetProperty("units").EnumerateArray())
        {
            var key = row[0].GetString()!;
            Assert.True(units.TryGetValue(key, out var got), $"{key} raporda yok");
            Assert.Equal((key, row[2].GetInt64(), row[3].GetInt64(), row[4].GetInt64(), row[5].GetInt64()),
                (key, got.GetProperty("chargedMinorUnits").GetInt64(), got.GetProperty("paidMinorUnits").GetInt64(),
                    got.GetProperty("openMinorUnits").GetInt64(), got.GetProperty("creditMinorUnits").GetInt64()));
        }

        // The site's own screens agree: the balance list and the account of every unit.
        var aging = await (await host.Client(manager).GetAsync($"/api/site-management/v1/properties/{id}/reports/unit-balances")).Content.ReadAsStringAsync();
        await File.WriteAllTextAsync(Path.Combine(Path.GetDirectoryName(packagePath)!, ".prova-bakiyeler.json"), aging);
        // Per person (14.12.2026): who owes what after the units that changed hands; kept on this computer only.
        await using (var db = host.NewDb())
        {
            var unitNames = await db.Units.Where(u => u.PropertyId == id).ToDictionaryAsync(u => u.Id, u => u.UnitNumber);
            var allCharges = await db.Charges.Where(c => c.PropertyId == id && c.Status != ChargeStatus.Cancelled).ToListAsync();
            var perPerson = (await db.UnitOccupancies.Where(o => o.PropertyId == id).ToListAsync()).Select(o => new
            {
                unit = unitNames[o.UnitId], o.FullName, role = o.Role.ToString(), start = o.StartDate, end = o.EndDate, o.IsActive,
                charged = allCharges.Where(c => c.UnitOccupancyId == o.Id).Sum(c => c.AmountMinorUnits),
                open = allCharges.Where(c => c.UnitOccupancyId == o.Id).Sum(c => c.AmountMinorUnits - c.PaidMinorUnits)
            }).OrderBy(r => r.unit).ThenBy(r => r.start).ToList();
            await File.WriteAllTextAsync(Path.Combine(Path.GetDirectoryName(packagePath)!, ".prova-sakinler.json"), JsonSerializer.Serialize(perPerson));
        }
    }
}
