using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using SiteManagement.Domain;

namespace SiteManagement.IntegrationTests;

/// <summary>
/// 14.12.2026: a real heat cost list (set AMOUNT_FILE to its path; skipped otherwise) read into a site laid out like
/// Bulvar 1071 G-H (two blocks of 16 flats and the caretaker's flat G-0), then charged with each flat's own amount.
/// </summary>
[Collection(SiteManagementCollection.Name)]
public sealed class AmountFileRehearsalTests(SiteManagementHost host)
{
    [Fact]
    public async Task The_real_heat_cost_list_matches_every_flat_and_its_total()
    {
        var path = Environment.GetEnvironmentVariable("AMOUNT_FILE");
        if (string.IsNullOrEmpty(path)) return;

        var manager = Guid.NewGuid();
        var client = host.Client(manager);
        var setup = await client.PostAsJsonAsync("/api/site-management/v1/properties/setup", new
        {
            name = "Askı Provası", propertyType = 2, city = "Yozgat", monthlyLateFeePercent = 5m,
            openingAccountName = "Banka", openingAccountType = 2, bankName = "Banka", iban = "TR000000000000000000000000", openingBalanceMinorUnits = 0,
            blocks = new[]
            {
                new { name = "H Blok", floorCount = 8, unitsPerFloor = 2, unitPrefix = "H" },
                new { name = "G Blok", floorCount = 8, unitsPerFloor = 2, unitPrefix = "G" }
            }
        });
        setup.EnsureSuccessStatusCode();
        var id = (await setup.Content.ReadFromJsonAsync<JsonObject>())!["propertyId"]!.GetValue<Guid>();
        await using (var db = host.NewDb())
        {
            var g = await db.Blocks.FirstAsync(b => b.PropertyId == id && b.Name == "G Blok");
            db.Units.Add(new Unit { Id = Guid.NewGuid(), PropertyId = id, BlockId = g.Id, UnitNumber = "G-0", FloorNumber = 0, UnitType = UnitType.CommonArea, IsActive = true, CreatedAtUtc = DateTimeOffset.UtcNow });
            await db.SaveChangesAsync();
        }
        string Url(string p) => $"/api/site-management/v1/properties/{id}{p}";

        using var form = new MultipartFormDataContent();
        var file = new ByteArrayContent(await File.ReadAllBytesAsync(path));
        file.Headers.ContentType = new MediaTypeHeaderValue("application/vnd.openxmlformats-officedocument.spreadsheetml.sheet");
        form.Add(file, "file", Path.GetFileName(path));
        var response = await client.PostAsync(Url("/charges/amount-file"), form);
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, text);
        await File.WriteAllTextAsync(Path.Combine(Path.GetDirectoryName(path)!, ".prova-aski.json"), text);
        var result = JsonDocument.Parse(text).RootElement;

        var rows = result.GetProperty("rows").EnumerateArray().ToArray();
        Assert.Equal(33, rows.Length);
        Assert.All(rows, r => Assert.NotEqual(JsonValueKind.Null, r.GetProperty("unitId").ValueKind));
        Assert.Equal(rows.Length, rows.Select(r => r.GetProperty("unitId").GetGuid()).Distinct().Count());
        Assert.Equal("2026-10", result.GetProperty("period").GetString());
        Assert.Equal("2026-11-16", result.GetProperty("dueDate").GetString());
        Assert.Equal(result.GetProperty("fileTotalMinorUnits").GetInt64(), result.GetProperty("totalMinorUnits").GetInt64());
        long Of(string unit) => rows.Single(r => r.GetProperty("unitName").GetString()!.EndsWith("/ " + unit)).GetProperty("amountMinorUnits").GetInt64();
        Assert.Equal(2_171_32, Of("G-2"));
        Assert.Equal(3_073_28, Of("G-7"));
        Assert.Equal(1_506_74, Of("G-0"));
        Assert.DoesNotContain(result.GetProperty("warnings").EnumerateArray(), w => w.GetString()!.Contains("eşleşen"));

        // The charge as the screen would send it: each flat its own amount and its breakdown in the description.
        var types = await (await client.GetAsync(Url("/charge-types"))).Content.ReadFromJsonAsync<JsonArray>();
        var heating = types!.First(t => t!["code"]!.GetValue<string>() == "ISINMA")!["id"]!.GetValue<Guid>();
        var preview = await client.PostAsJsonAsync(Url("/charges/preview"), new
        {
            chargeTypeId = heating, method = 1, amountMinorUnits = 0, period = "2026-10", dueDate = "2026-11-16", description = "Ekim 2026 ısınma",
            scope = new { includeVacant = true },
            customAmounts = rows.Select(r => new { unitId = r.GetProperty("unitId").GetGuid(), amountMinorUnits = r.GetProperty("amountMinorUnits").GetInt64(),
                note = r.GetProperty("note").GetString() }),
            publish = false
        });
        var p = JsonDocument.Parse(await preview.Content.ReadAsStringAsync()).RootElement;
        Assert.True(preview.IsSuccessStatusCode, p.ToString());
        Assert.Equal(result.GetProperty("totalMinorUnits").GetInt64(), p.GetProperty("totalMinorUnits").GetInt64());
        Assert.Contains("kWh", p.GetProperty("lines")[0].GetProperty("note").GetString());

        // The caretaker's flat exempt from heating: its amount is not charged; the site pays it.
        var g0 = rows.Single(r => r.GetProperty("unitName").GetString()!.EndsWith("/ G-0")).GetProperty("unitId").GetGuid();
        var exemption = await client.PostAsJsonAsync(Url("/exemptions"), new { unitId = g0, reason = 2, note = "Görevli dairesi", chargeTypeIds = new[] { heating }, startDate = "2026-01-01" });
        Assert.True(exemption.IsSuccessStatusCode, await exemption.Content.ReadAsStringAsync());
        var again = await client.PostAsJsonAsync(Url("/charges/preview"), new
        {
            chargeTypeId = heating, method = 1, amountMinorUnits = 0, period = "2026-10", dueDate = "2026-11-16", description = "Ekim 2026 ısınma",
            scope = new { includeVacant = true },
            customAmounts = rows.Select(r => new { unitId = r.GetProperty("unitId").GetGuid(), amountMinorUnits = r.GetProperty("amountMinorUnits").GetInt64() }),
            publish = false
        });
        var q = JsonDocument.Parse(await again.Content.ReadAsStringAsync()).RootElement;
        Assert.Equal(result.GetProperty("totalMinorUnits").GetInt64() - 1_506_74, q.GetProperty("totalMinorUnits").GetInt64());
        Assert.Contains(q.GetProperty("warnings").EnumerateArray(), w => w.GetString()!.Contains("1.506,74 TL borç yazılmayacak, siteden karşılanır"));
    }
}
