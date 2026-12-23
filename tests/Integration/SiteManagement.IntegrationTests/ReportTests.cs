using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;
using Microsoft.EntityFrameworkCore;
using SiteManagement.Domain;

namespace SiteManagement.IntegrationTests;

/// <summary>Plan section 6: income/expense, accounts, trial balance, budget, audit lists, Excel and the audit PDF.</summary>
[Collection(SiteManagementCollection.Name)]
public sealed class ReportTests(SiteManagementHost host)
{
    private sealed record Site(Guid Id, HttpClient Manager, HttpClient Auditor, Guid[] Units, Guid Account)
    {
        public string Url(string path) => $"/api/site-management/v1/properties/{Id}{path}";
    }

    private static async Task<JsonElement> Json(HttpResponseMessage response)
    {
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, $"{(int)response.StatusCode}: {text}");
        return text.Length == 0 ? default : JsonDocument.Parse(text).RootElement.Clone();
    }

    private static long Amount(JsonElement lines, string key) =>
        lines.EnumerateArray().Where(l => l.GetProperty("key").GetString() == key).Select(l => l.GetProperty("amountMinorUnits").GetInt64()).SingleOrDefault();

    /// <summary>January–February 2026: two aidat charges and a fixture charge, two payments, two expenses (one without a document).</summary>
    private async Task<(Site Site, Guid TransferPayment)> SeedAsync()
    {
        var manager = Guid.NewGuid();
        var auditor = Guid.NewGuid();
        var id = await host.SetupAsync(manager, $"Rapor {Guid.NewGuid():N}"[..12]);
        Guid[] units;
        Guid account;
        await using (var db = host.NewDb())
        {
            units = await db.Units.Where(u => u.PropertyId == id).OrderBy(u => u.UnitNumber).Select(u => u.Id).ToArrayAsync();
            var acc = await db.FinancialAccounts.FirstAsync(a => a.PropertyId == id);
            acc.OpeningBalanceMinorUnits = 500_000;
            account = acc.Id;
            var now = DateTimeOffset.UtcNow;
            db.PropertyMemberships.Add(new PropertyMembership { Id = Guid.NewGuid(), PropertyId = id, IdentityUserId = auditor, Role = PropertyRole.Auditor, IsActive = true, CreatedAtUtc = now });
            db.UnitOccupancies.Add(new UnitOccupancy { Id = Guid.NewGuid(), PropertyId = id, UnitId = units[0], Role = OccupancyRole.Tenant,
                FullName = "Kiracı Bir", StartDate = new DateOnly(2025, 1, 1), IsActive = true, CreatedAtUtc = now });
            db.UnitOccupancies.Add(new UnitOccupancy { Id = Guid.NewGuid(), PropertyId = id, UnitId = units[1], Role = OccupancyRole.Owner,
                FullName = "Malik İki", StartDate = new DateOnly(2020, 1, 1), IsActive = true, CreatedAtUtc = now });
            await db.SaveChangesAsync();
        }
        var site = new Site(id, host.Client(manager), host.Client(auditor), units, account);
        var types = await Json(await site.Manager.GetAsync(site.Url("/charge-types")));
        Guid Type(string code) => types.EnumerateArray().First(t => t.GetProperty("code").GetString() == code).GetProperty("id").GetGuid();

        async Task Charge(Guid type, Guid unit, long amount, string period, string due) => await Json(await site.Manager.PostAsJsonAsync(site.Url("/charges"), new
        {
            chargeTypeId = type, method = 1, amountMinorUnits = amount, period, dueDate = due, description = $"{period} borcu",
            scope = new { unitIds = new[] { unit } }, publish = true
        }));
        await Charge(Type("AIDAT"), units[0], 100_000, "2026-01", "2026-01-10");
        await Charge(Type("AIDAT"), units[1], 100_000, "2026-01", "2026-01-10");
        await Charge(Type("DEMIRBAS"), units[1], 50_000, "2026-02", "2026-02-10");

        await Json(await site.Manager.PostAsJsonAsync(site.Url("/payments"), new
        {
            unitId = units[0], financialAccountId = account, paymentMethod = 1, amountMinorUnits = 100_000, paymentDate = "2026-01-05", description = "Nakit"
        }));
        var transfer = await Json(await site.Manager.PostAsJsonAsync(site.Url("/payments"), new
        {
            unitId = units[1], financialAccountId = account, paymentMethod = 2, amountMinorUnits = 60_000, paymentDate = "2026-02-03", description = "Havale"
        }));

        await Json(await site.Manager.PostAsJsonAsync(site.Url("/expenses"), new
        {
            financialAccountId = account, category = "Temizlik", title = "Ocak temizlik", vendorName = "Pırıl Ltd.", amountMinorUnits = 30_000,
            expenseDate = "2026-01-20", hasDocument = true, noDocumentReason = (string?)null
        }));
        await Json(await site.Manager.PostAsJsonAsync(site.Url("/expenses"), new
        {
            financialAccountId = account, category = "Elektrik", title = "Ortak alan elektriği", vendorName = (string?)null, amountMinorUnits = 20_000,
            expenseDate = "2026-02-15", hasDocument = false, noDocumentReason = "Fatura bekleniyor"
        }));
        return (site, transfer.GetProperty("ledgerEntryId").GetGuid());
    }

    [Fact]
    public async Task Income_expense_accounts_and_trial_balance_add_up()
    {
        var (site, _) = await SeedAsync();
        var ie = await Json(await site.Auditor.GetAsync(site.Url("/reports/income-expense?from=2026-01-01&to=2026-03-31")));
        Assert.Equal(250_000, ie.GetProperty("totalAccruedMinorUnits").GetInt64());
        Assert.Equal(200_000, Amount(ie.GetProperty("accrued"), "AIDAT"));
        Assert.Equal(50_000, Amount(ie.GetProperty("accrued"), "DEMIRBAS"));
        Assert.Equal(160_000, ie.GetProperty("totalCollectedMinorUnits").GetInt64());
        Assert.Equal(100_000, Amount(ie.GetProperty("collected"), "ManualCash"));
        Assert.Equal(60_000, Amount(ie.GetProperty("collected"), "ManualBankTransfer"));
        Assert.Equal(50_000, ie.GetProperty("totalExpenseMinorUnits").GetInt64());
        Assert.Equal(20_000, Amount(ie.GetProperty("expenses"), "Elektrik"));
        Assert.Equal(110_000, ie.GetProperty("netCashMinorUnits").GetInt64());
        var account = ie.GetProperty("accounts").EnumerateArray().Single(a => a.GetProperty("accountId").GetGuid() == site.Account);
        Assert.Equal(500_000, account.GetProperty("openingMinorUnits").GetInt64());
        Assert.Equal(610_000, account.GetProperty("closingMinorUnits").GetInt64());

        // February only: January flows are in the opening balances.
        var feb = await Json(await site.Manager.GetAsync(site.Url("/reports/income-expense?from=2026-02-01&to=2026-02-28")));
        var febAccount = feb.GetProperty("accounts").EnumerateArray().Single(a => a.GetProperty("accountId").GetGuid() == site.Account);
        Assert.Equal(570_000, febAccount.GetProperty("openingMinorUnits").GetInt64());
        Assert.Equal(60_000, febAccount.GetProperty("inMinorUnits").GetInt64());
        Assert.Equal(20_000, febAccount.GetProperty("outMinorUnits").GetInt64());

        var tb = await Json(await site.Auditor.GetAsync(site.Url("/reports/trial-balance?from=2026-02-01&to=2026-03-31")));
        var rows = tb.GetProperty("rows").EnumerateArray().ToDictionary(r => r.GetProperty("unitId").GetGuid());
        Assert.Equal(0, rows[site.Units[0]].GetProperty("closingMinorUnits").GetInt64());
        var second = rows[site.Units[1]];
        Assert.Equal(100_000, second.GetProperty("openingMinorUnits").GetInt64());
        Assert.Equal(50_000, second.GetProperty("debitMinorUnits").GetInt64());
        Assert.Equal(60_000, second.GetProperty("creditMinorUnits").GetInt64());
        Assert.Equal(90_000, second.GetProperty("closingMinorUnits").GetInt64());
        Assert.Equal("Malik İki", second.GetProperty("residents").GetString());
        Assert.Equal(90_000, tb.GetProperty("closingMinorUnits").GetInt64());

        var bad = await site.Manager.GetAsync(site.Url("/reports/trial-balance?from=2026-03-01&to=2026-02-01"));
        Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);
    }

    // 23.12.2026: the income and expense report for the board / general assembly.
    [Fact]
    public async Task The_board_report_shows_income_by_type_and_expenses_month_by_month()
    {
        var (site, _) = await SeedAsync();
        var r = await Json(await site.Auditor.GetAsync(site.Url("/reports/board?from=2026-01-01&to=2026-03-31")));
        Assert.Equal(["2026-01", "2026-02", "2026-03"], r.GetProperty("months").EnumerateArray().Select(m => m.GetString()));

        var income = r.GetProperty("income").EnumerateArray().ToDictionary(l => l.GetProperty("key").GetString()!);
        Assert.Equal((200_000, 160_000), (income["AIDAT"].GetProperty("accruedMinorUnits").GetInt64(), income["AIDAT"].GetProperty("collectedMinorUnits").GetInt64()));
        Assert.Equal((50_000, 0), (income["DEMIRBAS"].GetProperty("accruedMinorUnits").GetInt64(), income["DEMIRBAS"].GetProperty("collectedMinorUnits").GetInt64()));
        Assert.Equal(0, r.GetProperty("unallocatedMinorUnits").GetInt64());
        Assert.Equal(250_000, r.GetProperty("totalAccruedMinorUnits").GetInt64());
        Assert.Equal(160_000, r.GetProperty("totalCollectedMinorUnits").GetInt64());

        var expenses = r.GetProperty("expenses").EnumerateArray().ToDictionary(l => l.GetProperty("category").GetString()!);
        Assert.Equal([30_000, 0, 0], expenses["Temizlik"].GetProperty("months").EnumerateArray().Select(m => m.GetInt64()));
        Assert.Equal([0, 20_000, 0], expenses["Elektrik"].GetProperty("months").EnumerateArray().Select(m => m.GetInt64()));
        Assert.Equal([30_000, 20_000, 0], r.GetProperty("expenseMonthTotals").EnumerateArray().Select(m => m.GetInt64()));
        Assert.Equal(50_000, r.GetProperty("totalExpenseMinorUnits").GetInt64());
        Assert.Equal(110_000, r.GetProperty("netCashMinorUnits").GetInt64());

        // Money paid in advance, not yet owed, is shown apart.
        await Json(await site.Manager.PostAsJsonAsync(site.Url("/payments"), new
        {
            unitId = site.Units[0], financialAccountId = site.Account, paymentMethod = 1, amountMinorUnits = 25_000, paymentDate = "2026-03-02", description = "Avans"
        }));
        var after = await Json(await site.Auditor.GetAsync(site.Url("/reports/board?from=2026-01-01&to=2026-03-31")));
        Assert.Equal(25_000, after.GetProperty("unallocatedMinorUnits").GetInt64());
        Assert.Equal(185_000, after.GetProperty("totalCollectedMinorUnits").GetInt64());

        var pdf = await site.Auditor.GetAsync(site.Url("/reports/board/pdf?from=2026-01-01&to=2026-03-31"));
        Assert.Equal(HttpStatusCode.OK, pdf.StatusCode);
        Assert.Equal("%PDF", System.Text.Encoding.ASCII.GetString(await pdf.Content.ReadAsByteArrayAsync(), 0, 4));
        var excel = await site.Auditor.GetAsync(site.Url("/reports/kurul/xlsx?from=2026-01-01&to=2026-03-31"));
        Assert.Equal(HttpStatusCode.OK, excel.StatusCode);
        using var stream = new MemoryStream(await excel.Content.ReadAsByteArrayAsync());
        using var doc = SpreadsheetDocument.Open(stream, false);
        Assert.Equal(["Gelir", "Gider (aylık)", "Hesaplar"], doc.WorkbookPart!.Workbook.Descendants<Sheet>().Select(s => s.Name!.Value));
    }

    [Fact]
    public async Task The_budget_is_compared_with_actuals()
    {
        var (site, _) = await SeedAsync();
        var lines = new object[]
        {
            new { kind = (int)BudgetLineKind.Income, category = "AIDAT", plannedMinorUnits = 2_400_000 },
            new { kind = (int)BudgetLineKind.Expense, category = "Temizlik", plannedMinorUnits = 360_000 }
        };
        var saved = await Json(await site.Manager.PutAsJsonAsync(site.Url("/budgets/2026"), new { lines }));
        Assert.Equal(2, saved.GetProperty("lines").GetArrayLength());
        Assert.Equal(HttpStatusCode.NotFound, (await site.Auditor.PutAsJsonAsync(site.Url("/budgets/2026"), new { lines })).StatusCode);

        var duplicate = await site.Manager.PutAsJsonAsync(site.Url("/budgets/2026"), new
        {
            lines = new object[] { new { kind = 2, category = "Temizlik", plannedMinorUnits = 1 }, new { kind = 2, category = "temizlik", plannedMinorUnits = 2 } }
        });
        Assert.Equal(HttpStatusCode.BadRequest, duplicate.StatusCode);

        var report = await Json(await site.Auditor.GetAsync(site.Url("/reports/budget-actual?year=2026")));
        var byCategory = report.GetProperty("lines").EnumerateArray().ToDictionary(l => l.GetProperty("category").GetString()!);
        Assert.Equal(200_000, byCategory["AIDAT"].GetProperty("actualMinorUnits").GetInt64());
        Assert.Equal(8.3m, byCategory["AIDAT"].GetProperty("realizedPercent").GetDecimal());
        Assert.Equal(0, byCategory["DEMIRBAS"].GetProperty("plannedMinorUnits").GetInt64());
        Assert.Equal(50_000, byCategory["DEMIRBAS"].GetProperty("varianceMinorUnits").GetInt64());
        Assert.Equal(JsonValueKind.Null, byCategory["Elektrik"].GetProperty("realizedPercent").ValueKind);
        Assert.Equal(-330_000, byCategory["Temizlik"].GetProperty("varianceMinorUnits").GetInt64());
    }

    [Fact]
    public async Task Audit_lists_excel_and_pdf_are_available_to_the_auditor()
    {
        var (site, transfer) = await SeedAsync();
        var undocumented = await Json(await site.Auditor.GetAsync(site.Url("/reports/expenses?from=2026-01-01&to=2026-12-31&hasDocument=false")));
        Assert.Equal("Fatura bekleniyor", Assert.Single(undocumented.EnumerateArray()).GetProperty("noDocumentReason").GetString());

        await Json(await site.Manager.PostAsJsonAsync(site.Url($"/payments/{transfer}/reverse"), new { reason = "Yanlış daire" }));
        var reversals = await Json(await site.Auditor.GetAsync(site.Url("/reports/reversals?from=2026-01-01")));
        var reversal = Assert.Single(reversals.EnumerateArray());
        Assert.Equal("Tahsilat iptali", reversal.GetProperty("kind").GetString());
        Assert.Equal(60_000, reversal.GetProperty("amountMinorUnits").GetInt64());

        var excel = await site.Auditor.GetAsync(site.Url("/reports/mizan/xlsx?from=2026-01-01&to=2026-03-31"));
        Assert.Equal(HttpStatusCode.OK, excel.StatusCode);
        Assert.Equal("application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", excel.Content.Headers.ContentType!.MediaType);
        using (var stream = new MemoryStream(await excel.Content.ReadAsByteArrayAsync()))
        using (var doc = SpreadsheetDocument.Open(stream, false))
        {
            var sheet = doc.WorkbookPart!.Workbook.Descendants<Sheet>().Single();
            Assert.Equal("Mizan", sheet.Name!.Value);
            var data = ((WorksheetPart)doc.WorkbookPart.GetPartById(sheet.Id!)).Worksheet.Descendants<Row>().ToList();
            var total = data.Last().Elements<Cell>().ToList();
            Assert.Equal("Toplam", total[0].InnerText);
            Assert.Equal("900", total[^1].CellValue!.Text); // 900 TL: the reversal (dated today) is after the range
        }
        foreach (var kind in new[] { "gelir-gider", "butce", "yaslandirma", "giderler" })
            Assert.Equal(HttpStatusCode.OK, (await site.Manager.GetAsync(site.Url($"/reports/{kind}/xlsx?from=2026-01-01&to=2026-03-31"))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await site.Manager.GetAsync(site.Url("/reports/baska/xlsx"))).StatusCode);

        var pdf = await site.Auditor.GetAsync(site.Url("/reports/audit/pdf?from=2026-01-01&to=2026-03-31"));
        Assert.Equal(HttpStatusCode.OK, pdf.StatusCode);
        var bytes = await pdf.Content.ReadAsByteArrayAsync();
        Assert.True(bytes.Length > 2000);
        Assert.Equal("%PDF", System.Text.Encoding.ASCII.GetString(bytes, 0, 4));
        Assert.Equal(HttpStatusCode.OK, (await site.Auditor.GetAsync(site.Url("/reports/finance-summary/pdf"))).StatusCode);
    }
}
