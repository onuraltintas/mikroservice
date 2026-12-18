using System.Net.Http.Json;
using System.Text.Json;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;
using Microsoft.EntityFrameworkCore;
using SiteManagement.Domain;

namespace SiteManagement.IntegrationTests;

/// <summary>18.12.2026: lists load page by page and search every row; the payments Excel no longer stops at 500 rows.</summary>
[Collection(SiteManagementCollection.Name)]
public sealed class ListPagingTests(SiteManagementHost host)
{
    private sealed record Site(Guid Id, Guid[] Units, string[] Labels, Guid Account, HttpClient Client)
    {
        public string Url(string path) => $"/api/site-management/v1/properties/{Id}{path}";
    }

    private async Task<Site> NewSiteAsync(int units)
    {
        var manager = Guid.NewGuid();
        var id = await host.SetupAsync(manager, $"Liste {Guid.NewGuid():N}"[..14], units);
        await using var db = host.NewDb();
        var rows = await db.Units.Where(u => u.PropertyId == id).OrderBy(u => u.UnitNumber).Select(u => new { u.Id, u.UnitNumber }).ToArrayAsync();
        var account = await db.FinancialAccounts.Where(a => a.PropertyId == id).Select(a => a.Id).FirstAsync();
        return new Site(id, rows.Select(r => r.Id).ToArray(), rows.Select(r => r.UnitNumber).ToArray(), account, host.Client(manager));
    }

    private static async Task<JsonElement> Json(HttpResponseMessage response)
    {
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, $"{(int)response.StatusCode}: {text}");
        return text.Length == 0 ? default : JsonDocument.Parse(text).RootElement.Clone();
    }

    private static async Task PayAsync(Site site, int unit, long amount, string date, string description) =>
        await Json(await site.Client.PostAsJsonAsync(site.Url("/payments"), new
        {
            unitId = site.Units[unit], financialAccountId = site.Account, paymentMethod = 2, amountMinorUnits = amount, paymentDate = date, description
        }));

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

    [Fact]
    public async Task Payments_page_counts_and_totals_every_match_and_loads_the_rest_on_demand()
    {
        var site = await NewSiteAsync(2);
        for (var i = 1; i <= 7; i++) await PayAsync(site, 0, 100_00, $"2026-11-{i:00}", "Havale");
        await PayAsync(site, 1, 250_00, "2026-12-01", "Işık bedeli");

        var first = await Json(await site.Client.GetAsync(site.Url("/reports/ledger/page?entryType=3&take=5")));
        Assert.Equal(8, first.GetProperty("totalCount").GetInt32());
        Assert.Equal(950_00, first.GetProperty("totalMinorUnits").GetInt64());
        Assert.Equal(5, first.GetProperty("items").GetArrayLength());
        Assert.Equal("Işık bedeli", first.GetProperty("items")[0].GetProperty("description").GetString());

        var rest = await Json(await site.Client.GetAsync(site.Url("/reports/ledger/page?entryType=3&take=5&skip=5")));
        Assert.Equal(3, rest.GetProperty("items").GetArrayLength());

        // A month, a flat and Turkish case each narrow the count and the total.
        var november = await Json(await site.Client.GetAsync(site.Url("/reports/ledger/page?entryType=3&from=2026-11-01&to=2026-11-30")));
        Assert.Equal(7, november.GetProperty("totalCount").GetInt32());
        Assert.Equal(700_00, november.GetProperty("totalMinorUnits").GetInt64());
        var flat = await Json(await site.Client.GetAsync(site.Url($"/reports/ledger/page?entryType=3&unitId={site.Units[1]}")));
        Assert.Equal(1, flat.GetProperty("totalCount").GetInt32());
        var text = await Json(await site.Client.GetAsync(site.Url("/reports/ledger/page?entryType=3&q=" + Uri.EscapeDataString("ışık"))));
        Assert.Equal(1, text.GetProperty("totalCount").GetInt32());
        var byFlat = await Json(await site.Client.GetAsync(site.Url("/reports/ledger/page?entryType=3&q=" + Uri.EscapeDataString(site.Labels[1].ToLowerInvariant()))));
        Assert.Equal(1, byFlat.GetProperty("totalCount").GetInt32());

        // The receipt number is searchable too.
        var receipt = first.GetProperty("items")[0].GetProperty("receiptNumber").GetString()!;
        var byReceipt = await Json(await site.Client.GetAsync(site.Url("/reports/ledger/page?entryType=3&q=" + Uri.EscapeDataString(receipt))));
        Assert.Equal(1, byReceipt.GetProperty("totalCount").GetInt32());
    }

    [Fact]
    public async Task The_payments_excel_and_search_cover_rows_beyond_the_old_500_limit()
    {
        var site = await NewSiteAsync(1);
        await PayAsync(site, 0, 10_00, "2024-01-02", "En eski ödeme");
        await using (var db = host.NewDb())
        {
            var template = await db.LedgerEntries.AsNoTracking().FirstAsync(e => e.PropertyId == site.Id && e.EntryType == LedgerEntryType.PaymentCredit);
            for (var i = 0; i < 520; i++)
                db.LedgerEntries.Add(new LedgerEntry
                {
                    Id = Guid.NewGuid(), PropertyId = site.Id, UnitId = template.UnitId, FinancialAccountId = template.FinancialAccountId,
                    EntryType = LedgerEntryType.PaymentCredit, PaymentMethod = PaymentMethod.ManualBankTransfer, AmountMinorUnits = 1_00,
                    EntryDate = new DateOnly(2026, 6, 1).AddDays(i % 150), Description = "Toplu ödeme", CreatedByUserId = template.CreatedByUserId,
                    CreatedAtUtc = DateTimeOffset.UtcNow
                });
            await db.SaveChangesAsync();
        }

        var oldest = await Json(await site.Client.GetAsync(site.Url("/reports/ledger?entryType=3&q=" + Uri.EscapeDataString("en eski"))));
        Assert.Equal(1, oldest.GetArrayLength());

        var bytes = await (await site.Client.GetAsync(site.Url("/reports/ledger/xlsx?entryType=3"))).Content.ReadAsByteArrayAsync();
        using var doc = SpreadsheetDocument.Open(new MemoryStream(bytes), false);
        var text = string.Join("\n", doc.WorkbookPart!.WorksheetParts.Single().Worksheet!.Descendants<Row>()
            .Select(r => string.Join("|", r.Elements<Cell>().Select(c => c.InlineString?.InnerText ?? c.CellValue?.Text ?? ""))));
        Assert.Contains("En eski ödeme", text);
        Assert.Equal(520, text.Split('\n').Count(l => l.Contains("Toplu ödeme")));

        // The old list endpoint keeps its limit for older apps unless a page is asked for.
        Assert.Equal(500, (await Json(await site.Client.GetAsync(site.Url("/reports/ledger?entryType=3")))).GetArrayLength());
        Assert.Equal(21, (await Json(await site.Client.GetAsync(site.Url("/reports/ledger?entryType=3&skip=500&take=100")))).GetArrayLength());
    }

    [Fact]
    public async Task Debts_page_searches_every_debt_and_totals_the_unpaid_part()
    {
        var site = await NewSiteAsync(2);
        await ChargeAsync(site, 0, 1000_00, "2026-10", "2026-10-10", "Aidat Ekim");
        await ChargeAsync(site, 0, 1000_00, "2026-11", "2026-11-10", "Aidat Kasım");
        await ChargeAsync(site, 1, 500_00, "2026-11", "2026-11-10", "Yakıt Kasım");
        await PayAsync(site, 0, 400_00, "2026-11-20", "Havale");

        var all = await Json(await site.Client.GetAsync(site.Url("/charges/page?open=true&take=2")));
        Assert.Equal(3, all.GetProperty("totalCount").GetInt32());
        Assert.Equal(2100_00, all.GetProperty("remainingMinorUnits").GetInt64());
        Assert.Equal(2, all.GetProperty("items").GetArrayLength());
        Assert.Single((await Json(await site.Client.GetAsync(site.Url("/charges/page?open=true&take=2&skip=2")))).GetProperty("items").EnumerateArray());

        var fuel = await Json(await site.Client.GetAsync(site.Url("/charges/page?q=" + Uri.EscapeDataString("YAKIT"))));
        Assert.Equal(1, fuel.GetProperty("totalCount").GetInt32());
        var unit = await Json(await site.Client.GetAsync(site.Url($"/charges/page?unitId={site.Units[0]}")));
        Assert.Equal(2, unit.GetProperty("totalCount").GetInt32());
        var november = await Json(await site.Client.GetAsync(site.Url("/charges/page?period=2026-11")));
        Assert.Equal(2, november.GetProperty("totalCount").GetInt32());
    }

    [Fact]
    public async Task Other_lists_take_a_page()
    {
        var site = await NewSiteAsync(3);
        for (var i = 0; i < 3; i++) await ChargeAsync(site, i, 100_00, "2026-11", "2026-11-10", $"Aidat {i}");
        var batches = await Json(await site.Client.GetAsync(site.Url("/charge-batches?take=2")));
        Assert.Equal(2, batches.GetArrayLength());
        var next = await Json(await site.Client.GetAsync(site.Url("/charge-batches?take=2&skip=2")));
        Assert.Equal(1, next.GetArrayLength());
        Assert.NotEqual(batches[0].GetProperty("id").GetGuid(), next[0].GetProperty("id").GetGuid());
    }
}
