using System.IO.Compression;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;
using DocumentFormat.OpenXml.Validation;
using Microsoft.EntityFrameworkCore;
using SiteManagement.Domain;

namespace SiteManagement.IntegrationTests;

/// <summary>16.12.2026: one Excel per person with open charges, all of them in a zip, and the total receivable.</summary>
[Collection(SiteManagementCollection.Name)]
public sealed class DebtorFilesTests(SiteManagementHost host)
{
    private sealed record Site(Guid Id, Guid[] Units, Guid Account, HttpClient Client)
    {
        public string Url(string path) => $"/api/site-management/v1/properties/{Id}{path}";
    }

    private async Task<Site> NewSiteAsync(int units, params (int Unit, string Name, OccupancyRole Role, string? Phone)[] people)
    {
        var manager = Guid.NewGuid();
        var id = await host.SetupAsync(manager, $"Borç {Guid.NewGuid():N}"[..14], units);
        await using var db = host.NewDb();
        var unitIds = await db.Units.Where(u => u.PropertyId == id).OrderBy(u => u.UnitNumber).Select(u => u.Id).ToArrayAsync();
        var account = await db.FinancialAccounts.Where(a => a.PropertyId == id).Select(a => a.Id).FirstAsync();
        foreach (var p in people)
            db.UnitOccupancies.Add(new UnitOccupancy
            {
                Id = Guid.NewGuid(), PropertyId = id, UnitId = unitIds[p.Unit], Role = p.Role, FullName = p.Name, PhoneNumber = p.Phone,
                StartDate = new DateOnly(2020, 1, 1), IsActive = true, CreatedAtUtc = DateTimeOffset.UtcNow
            });
        await db.SaveChangesAsync();
        return new Site(id, unitIds, account, host.Client(manager));
    }

    private static async Task<JsonElement> Json(HttpResponseMessage response)
    {
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, $"{(int)response.StatusCode}: {text}");
        return text.Length == 0 ? default : JsonDocument.Parse(text).RootElement.Clone();
    }

    private static async Task ChargeAsync(Site site, int unit, long amount, string period, string due, string description)
    {
        var type = (await Json(await site.Client.GetAsync(site.Url("/charge-types")))).EnumerateArray()
            .First(t => t.GetProperty("code").GetString() == "AIDAT").GetProperty("id").GetGuid();
        await Json(await site.Client.PostAsJsonAsync(site.Url("/charges"), new
        {
            chargeTypeId = type, method = 1, amountMinorUnits = amount, period, dueDate = due, description,
            scope = new { unitIds = new[] { site.Units[unit] }, includeVacant = true }, publish = true
        }));
    }

    private static async Task PayAsync(Site site, int unit, long amount, string date) =>
        await Json(await site.Client.PostAsJsonAsync(site.Url("/payments"), new
        {
            unitId = site.Units[unit], financialAccountId = site.Account, paymentMethod = 2, amountMinorUnits = amount, paymentDate = date, description = "Havale"
        }));

    private static async Task<JsonElement[]> DebtorsAsync(Site site) =>
        (await Json(await site.Client.GetAsync(site.Url("/debtors")))).EnumerateArray().ToArray();

    /// <summary>The sheet's rows as text; the file must also be a valid Excel file.</summary>
    private static List<string[]> Read(byte[] bytes)
    {
        using var doc = SpreadsheetDocument.Open(new MemoryStream(bytes), false);
        Assert.Empty(new OpenXmlValidator().Validate(doc).Select(e => $"{e.Path?.XPath}: {e.Description}"));
        return doc.WorkbookPart!.WorksheetParts.Single().Worksheet!.Descendants<Row>()
            .Select(r => r.Elements<Cell>().Select(c => c.InlineString?.InnerText ?? c.CellValue?.Text ?? "").ToArray()).ToList();
    }

    [Fact]
    public async Task A_persons_file_lists_every_open_charge_with_the_total_and_leaves_paid_ones_out()
    {
        var site = await NewSiteAsync(1, (0, "Ayşe Yılmaz", OccupancyRole.Owner, null));
        await ChargeAsync(site, 0, 1000_00, "2026-09", "2026-09-10", "Aidat Eylül");
        await PayAsync(site, 0, 1000_00, "2026-09-05");
        await ChargeAsync(site, 0, 1500_00, "2026-10", "2026-10-10", "Aidat Ekim");
        await PayAsync(site, 0, 500_00, "2026-10-05");
        await ChargeAsync(site, 0, 1500_00, "2099-01", "2099-01-10", "Aidat 2099");

        var debtor = Assert.Single(await DebtorsAsync(site));
        Assert.Equal("Ayşe Yılmaz", debtor.GetProperty("name").GetString());
        Assert.Equal("Ayşe Yılmaz.xlsx", debtor.GetProperty("fileName").GetString());
        Assert.Equal(2500_00, debtor.GetProperty("openMinorUnits").GetInt64());
        Assert.Equal(2, debtor.GetProperty("chargeCount").GetInt32());

        var response = await site.Client.GetAsync(site.Url($"/debtors/{debtor.GetProperty("key").GetGuid()}/xlsx"));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var rows = Read(await response.Content.ReadAsByteArrayAsync());
        Assert.Contains(rows, r => r.Contains("Ayşe Yılmaz"));
        Assert.Contains(rows, r => r.Contains("TOPLAM BORÇ") && r.Contains("2500"));
        Assert.Contains(rows, r => r.Contains("Aidat Ekim") && r[5] == "1500" && r[6] == "500" && r[7] == "1000");
        Assert.Contains(rows, r => r.Contains("Aidat 2099") && r[7] == "1500");
        Assert.DoesNotContain(rows, r => r.Contains("Aidat Eylül"));
        Assert.DoesNotContain(rows, r => r.Any(c => c.StartsWith("Avans", StringComparison.Ordinal)));

        var summary = await Json(await site.Client.GetAsync(site.Url("/finance/summary")));
        Assert.Equal(2500_00, summary.GetProperty("totalOpenMinorUnits").GetInt64());
        Assert.Equal(1000_00, summary.GetProperty("totalOverdueMinorUnits").GetInt64());
    }

    [Fact]
    public async Task An_advance_is_in_the_file_with_what_is_left_to_pay()
    {
        var site = await NewSiteAsync(1, (0, "Ali Kaya", OccupancyRole.Owner, null));
        await ChargeAsync(site, 0, 1500_00, "2026-10", "2026-10-10", "Aidat Ekim");
        await using (var db = host.NewDb())
        {
            // Money that closed nothing (a new charge would use an advance by itself).
            db.LedgerEntries.Add(new LedgerEntry
            {
                Id = Guid.NewGuid(), PropertyId = site.Id, UnitId = site.Units[0], FinancialAccountId = site.Account, EntryType = LedgerEntryType.PaymentCredit,
                AmountMinorUnits = 400_00, EntryDate = new DateOnly(2026, 10, 2), Description = "Avans", CreatedByUserId = Guid.NewGuid(), CreatedAtUtc = DateTimeOffset.UtcNow
            });
            await db.SaveChangesAsync();
        }

        var balance = (await Json(await site.Client.GetAsync(site.Url("/balances")))).EnumerateArray().Single();
        var debtor = Assert.Single(await DebtorsAsync(site));
        Assert.Equal(1500_00, debtor.GetProperty("openMinorUnits").GetInt64());
        Assert.Equal(400_00, debtor.GetProperty("creditMinorUnits").GetInt64());
        Assert.Equal(balance.GetProperty("creditMinorUnits").GetInt64(), debtor.GetProperty("creditMinorUnits").GetInt64());

        var bytes = await site.Client.GetByteArrayAsync(site.Url($"/debtors/{debtor.GetProperty("key").GetGuid()}/xlsx"));
        var rows = Read(bytes);
        Assert.Contains(rows, r => r.Contains("Avans (fazla ödeme)") && r.Contains("400"));
        Assert.Contains(rows, r => r.Contains("NET ÖDENECEK") && r.Contains("1100"));
    }

    [Fact]
    public async Task One_person_gets_one_file_and_people_with_the_same_name_get_their_flat_in_the_name()
    {
        var site = await NewSiteAsync(4,
            (0, "Mehmet Demir", OccupancyRole.Owner, "0532 111 22 33"), (1, "MEHMET DEMİR", OccupancyRole.Owner, "+90 532 111 22 33"),
            (2, "Mehmet Demir", OccupancyRole.Owner, "0533 999 88 77"), (3, "Can/Su: Öz", OccupancyRole.Owner, null));
        for (var i = 0; i < 4; i++) await ChargeAsync(site, i, 100_00, "2026-10", "2026-10-10", $"Aidat {i}");

        var debtors = await DebtorsAsync(site);
        Assert.Equal(3, debtors.Length);
        Assert.Single(debtors, d => d.GetProperty("units").GetArrayLength() == 2 && d.GetProperty("openMinorUnits").GetInt64() == 200_00);
        var names = debtors.Select(d => d.GetProperty("fileName").GetString()!).ToArray();
        Assert.Equal(3, names.Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.Contains("Can Su Öz.xlsx", names);
        Assert.Equal(2, names.Count(n => n.StartsWith("Mehmet Demir (", StringComparison.OrdinalIgnoreCase)));

        var response = await site.Client.GetAsync(site.Url("/debtors/zip"));
        Assert.Equal("application/zip", response.Content.Headers.ContentType!.MediaType);
        using var zip = new ZipArchive(await response.Content.ReadAsStreamAsync());
        Assert.Equal(names.Order(), zip.Entries.Select(e => e.FullName).Order());
        foreach (var entry in zip.Entries)
        {
            using var copy = new MemoryStream();
            await using (var s = entry.Open()) await s.CopyToAsync(copy);
            Assert.Contains(Read(copy.ToArray()), r => r.Contains("TOPLAM BORÇ"));
        }
    }

    [Fact]
    public async Task A_person_written_two_ways_always_gets_the_spelling_of_the_first_flat()
    {
        // The flat order decides, not the order in which the charges were entered or the database returns them.
        for (var i = 0; i < 6; i++)
        {
            var (first, second) = i % 2 == 0 ? ("AYŞE DEMİR", "Ayşe Demir") : ("Ayşe Demir", "AYŞE DEMİR");
            var site = await NewSiteAsync(2, (0, first, OccupancyRole.Owner, "0532 111 22 33"), (1, second, OccupancyRole.Owner, "0532 111 22 33"));
            foreach (var unit in i < 3 ? new[] { 1, 0 } : [0, 1]) await ChargeAsync(site, unit, 100_00, "2026-10", "2026-10-10", "Aidat");

            var debtor = Assert.Single(await DebtorsAsync(site));
            Assert.Equal($"{first}.xlsx", debtor.GetProperty("fileName").GetString());
        }
    }

    [Fact]
    public async Task An_owner_and_a_tenant_have_separate_files_and_the_tenants_advance_is_not_in_the_owners()
    {
        var site = await NewSiteAsync(1, (0, "Malik Bey", OccupancyRole.Owner, null), (0, "Kiracı Hanım", OccupancyRole.Tenant, null));
        await ChargeAsync(site, 0, 300_00, "2026-10", "2026-10-10", "Aidat Ekim");
        await using (var db = host.NewDb())
        {
            // The same flat also has a charge on its owner, and money recorded on the tenant that closed nothing.
            var tenantCharge = await db.Charges.SingleAsync(c => c.PropertyId == site.Id);
            var owner = await db.UnitOccupancies.SingleAsync(o => o.PropertyId == site.Id && o.Role == OccupancyRole.Owner);
            db.Charges.Add(new Charge
            {
                Id = Guid.NewGuid(), PropertyId = site.Id, BatchId = tenantCharge.BatchId, UnitId = site.Units[0], UnitOccupancyId = owner.Id,
                DebtorRole = OccupancyRole.Owner, DebtorName = owner.FullName, ChargeTypeId = tenantCharge.ChargeTypeId, Period = "2026-10",
                Description = "Çatı onarımı", AmountMinorUnits = 900_00, EntryDate = new DateOnly(2026, 10, 1), DueDate = new DateOnly(2026, 10, 20),
                CreatedByUserId = Guid.NewGuid(), CreatedAtUtc = DateTimeOffset.UtcNow
            });
            db.LedgerEntries.Add(new LedgerEntry
            {
                Id = Guid.NewGuid(), PropertyId = site.Id, UnitId = site.Units[0], UnitOccupancyId = tenantCharge.UnitOccupancyId, FinancialAccountId = site.Account,
                EntryType = LedgerEntryType.PaymentCredit, AmountMinorUnits = 50_00, EntryDate = new DateOnly(2026, 10, 2),
                Description = "Avans", CreatedByUserId = Guid.NewGuid(), CreatedAtUtc = DateTimeOffset.UtcNow
            });
            await db.SaveChangesAsync();
        }

        var debtors = await DebtorsAsync(site);
        var ownerRow = debtors.Single(d => d.GetProperty("name").GetString() == "Malik Bey");
        var tenantRow = debtors.Single(d => d.GetProperty("name").GetString() == "Kiracı Hanım");
        Assert.Equal((900_00L, 0L), (ownerRow.GetProperty("openMinorUnits").GetInt64(), ownerRow.GetProperty("creditMinorUnits").GetInt64()));
        Assert.Equal((300_00L, 50_00L), (tenantRow.GetProperty("openMinorUnits").GetInt64(), tenantRow.GetProperty("creditMinorUnits").GetInt64()));
        var rows = Read(await site.Client.GetByteArrayAsync(site.Url($"/debtors/{tenantRow.GetProperty("key").GetGuid()}/xlsx")));
        Assert.DoesNotContain(rows, r => r.Contains("Çatı onarımı"));
    }

    [Fact]
    public async Task Nobody_in_debt_gives_an_empty_list_and_a_clear_message()
    {
        var site = await NewSiteAsync(1, (0, "Borçsuz Kişi", OccupancyRole.Owner, null));
        Assert.Empty(await DebtorsAsync(site));
        foreach (var path in new[] { "/debtors/zip", $"/debtors/{Guid.NewGuid()}/xlsx" })
        {
            var response = await site.Client.GetAsync(site.Url(path));
            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
            Assert.Contains("Debtor.NoDebt", await response.Content.ReadAsStringAsync());
        }
    }
}
