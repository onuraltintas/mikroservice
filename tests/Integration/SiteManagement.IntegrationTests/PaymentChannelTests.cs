using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Numerics;
using System.Text;
using System.Text.Json;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;
using Microsoft.EntityFrameworkCore;
using SiteManagement.Domain;

namespace SiteManagement.IntegrationTests;

/// <summary>Plan 2.6: accounts, transfer notices, statements (Excel/CSV) with automatic matching.</summary>
[Collection(SiteManagementCollection.Name)]
public sealed class PaymentChannelTests(SiteManagementHost host)
{
    private static string Iban(string bban22)
    {
        var check = 98 - (int)(BigInteger.Parse(bban22 + "292700") % 97);
        return $"TR{check:D2}{bban22}";
    }

    private sealed record Site(Guid Id, HttpClient Manager, HttpClient Tenant, Guid TenantId, Guid[] Units, Guid BankAccount)
    {
        public string Url(string path) => $"/api/site-management/v1/properties/{Id}{path}";
    }

    private static async Task<JsonElement> Json(HttpResponseMessage response)
    {
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, $"{(int)response.StatusCode}: {text}");
        return text.Length == 0 ? default : JsonDocument.Parse(text).RootElement.Clone();
    }

    private async Task<Site> NewSiteAsync()
    {
        var manager = Guid.NewGuid();
        var id = await host.SetupAsync(manager, $"Ödeme {Guid.NewGuid():N}"[..13]);
        Guid tenant = Guid.NewGuid();
        Guid[] units;
        await using (var db = host.NewDb())
        {
            units = await db.Units.Where(u => u.PropertyId == id).OrderBy(u => u.UnitNumber).Select(u => u.Id).ToArrayAsync();
            var now = DateTimeOffset.UtcNow;
            db.PropertyMemberships.Add(new PropertyMembership { Id = Guid.NewGuid(), PropertyId = id, IdentityUserId = tenant, Role = PropertyRole.ResidentTenant, IsActive = true, CreatedAtUtc = now });
            db.UnitOccupancies.Add(new UnitOccupancy { Id = Guid.NewGuid(), PropertyId = id, UnitId = units[0], IdentityUserId = tenant, Role = OccupancyRole.Tenant,
                FullName = "Ayşe Yılmaz", StartDate = new DateOnly(2026, 1, 1), IsActive = true, CreatedAtUtc = now });
            db.UnitOccupancies.Add(new UnitOccupancy { Id = Guid.NewGuid(), PropertyId = id, UnitId = units[1], Role = OccupancyRole.Owner,
                FullName = "Mehmet Demir", StartDate = new DateOnly(2020, 1, 1), IsActive = true, CreatedAtUtc = now });
            await db.SaveChangesAsync();
        }
        var managerClient = host.Client(manager);
        var account = await Json(await managerClient.PostAsJsonAsync($"/api/site-management/v1/properties/{id}/accounts", new
        {
            name = "Site hesabı", accountType = 2, bankName = (string?)null, iban = Iban("0006400000112345678901"), accountHolderName = "Çınar Site Yönetimi",
            openingBalanceMinorUnits = 0, showToResidents = true, isActive = true
        }));
        Assert.Equal("İş Bankası", account.GetProperty("bankName").GetString());
        var site = new Site(id, managerClient, host.Client(tenant), tenant, units, account.GetProperty("id").GetGuid());

        var types = await Json(await managerClient.GetAsync(site.Url("/charge-types")));
        var aidat = types.EnumerateArray().First(t => t.GetProperty("code").GetString() == "AIDAT").GetProperty("id").GetGuid();
        await Json(await managerClient.PostAsJsonAsync(site.Url("/charges"), new
        {
            chargeTypeId = aidat, method = 1, amountMinorUnits = 150_000, period = "2026-11", dueDate = "2026-11-10", description = "Kasım aidatı",
            scope = new { includeVacant = true }, publish = true
        }));
        return site;
    }

    [Fact]
    public async Task An_invalid_iban_is_refused()
    {
        var site = await NewSiteAsync();
        var bad = await site.Manager.PostAsJsonAsync(site.Url("/accounts"), new
        {
            name = "Hatalı", accountType = 2, iban = "TR000006400000112345678901", openingBalanceMinorUnits = 0, showToResidents = true, isActive = true
        });
        Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);
        Assert.Contains("Account.Iban", await bad.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task A_tenant_sends_a_transfer_notice_with_a_receipt_and_the_managers_approval_pays_the_charge()
    {
        var site = await NewSiteAsync();
        var info = await Json(await site.Tenant.GetAsync(site.Url("/payment-info")));
        // The bank account given at setup and the one added in the test are both shown to residents.
        Assert.Equal(2, info.GetProperty("accounts").GetArrayLength());
        var reference = info.GetProperty("units")[0].GetProperty("paymentReference").GetString();
        Assert.Matches("^OST-[A-HJ-NP-Z2-9]{6}$", reference);

        var notice = await Json(await site.Tenant.PostAsJsonAsync(site.Url("/payment-notices"), new
        {
            unitId = site.Units[0], financialAccountId = site.BankAccount, amountMinorUnits = 150_000,
            transferDate = DateOnly.FromDateTime(DateTime.UtcNow).ToString("yyyy-MM-dd"), senderName = "Ayşe Yılmaz", note = "Kasım"
        }));
        var noticeId = notice.GetProperty("id").GetGuid();

        var pdf = new ByteArrayContent(Encoding.ASCII.GetBytes("%PDF-1.4\n1 0 obj<<>>endobj\ntrailer<<>>\n%%EOF"));
        pdf.Headers.ContentType = new MediaTypeHeaderValue("application/pdf");
        var form = new MultipartFormDataContent { { pdf, "file", "dekont.pdf" } };
        Assert.Equal(HttpStatusCode.NoContent, (await site.Tenant.PostAsync(site.Url($"/payment-notices/{noticeId}/receipt"), form)).StatusCode);

        // A neighbour's notice for this unit is refused.
        var other = await site.Tenant.PostAsJsonAsync(site.Url("/payment-notices"), new
        {
            unitId = site.Units[1], financialAccountId = site.BankAccount, amountMinorUnits = 1, transferDate = "2026-11-20", senderName = "X"
        });
        Assert.Equal(HttpStatusCode.BadRequest, other.StatusCode);

        var approved = await Json(await site.Manager.PostAsync(site.Url($"/payment-notices/{noticeId}/approve"), null));
        Assert.Equal((int)PaymentNoticeStatus.Approved, approved.GetProperty("status").GetInt32());
        Assert.False(string.IsNullOrEmpty(approved.GetProperty("receiptNumber").GetString()));

        var mine = await Json(await site.Tenant.GetAsync(site.Url("/me/charges")));
        Assert.Equal(0, mine[0].GetProperty("openMinorUnits").GetInt64());
        Assert.Equal(HttpStatusCode.OK, (await site.Manager.GetAsync(site.Url($"/payment-notices/{noticeId}/receipt"))).StatusCode);
    }

    [Fact]
    public async Task A_csv_statement_keeps_identical_lines_matches_by_reference_and_does_not_import_twice()
    {
        var site = await NewSiteAsync();
        var reference = (await Json(await site.Tenant.GetAsync(site.Url("/payment-info")))).GetProperty("units")[0].GetProperty("paymentReference").GetString();
        var csv = $"Tarih;Açıklama;Tutar;Karşı Taraf;IBAN\n12.11.2026;{reference} KASIM AIDAT;1.500,00;AYSE YILMAZ;\n13.11.2026;AIDAT;750,00;;\n13.11.2026;AIDAT;750,00;;\n14.11.2026;ASANSOR BAKIM;-2.000,00;ABC ASANSOR;\n";
        var first = await Json(await site.Manager.PostAsJsonAsync(site.Url("/bank-statements/import"), new { financialAccountId = site.BankAccount, sourceFileName = "kasim.csv", content = csv }));
        Assert.Equal(4, first.GetProperty("newLines").GetInt32());
        Assert.True(first.GetProperty("autoApplied").GetInt32() >= 1);
        var lines = first.GetProperty("lines").EnumerateArray().ToArray();
        var byReference = lines.Single(l => l.GetProperty("description").GetString()!.Contains("KASIM"));
        Assert.Equal(100, byReference.GetProperty("matchScore").GetInt32());
        Assert.Equal((int)BankLineMatchStatus.Applied, byReference.GetProperty("matchStatus").GetInt32());

        var mine = await Json(await site.Tenant.GetAsync(site.Url("/me/charges")));
        Assert.Equal(0, mine[0].GetProperty("openMinorUnits").GetInt64());

        var again = await Json(await site.Manager.PostAsJsonAsync(site.Url("/bank-statements/import"), new { financialAccountId = site.BankAccount, sourceFileName = "kasim.csv", content = csv }));
        Assert.Equal(0, again.GetProperty("newLines").GetInt32());
        Assert.Equal(4, again.GetProperty("skippedDuplicates").GetInt32());

        // The two identical 750 TL lines are applied by hand to unit 2.
        var identical = lines.Where(l => l.GetProperty("amountMinorUnits").GetInt64() == 75_000).Select(l => l.GetProperty("lineId").GetGuid()).ToArray();
        var applied = await Json(await site.Manager.PostAsJsonAsync(site.Url($"/bank-statements/{first.GetProperty("importId").GetGuid()}/apply"), new
        {
            decisions = identical.Select(id => new { lineId = id, targetUnitId = site.Units[1], expenseCategory = (string?)null, ignore = false, saveAsRule = false })
        }));
        Assert.Equal(2, applied.GetProperty("payments").GetInt32());
        var unit2 = await Json(await site.Manager.GetAsync(site.Url($"/units/{site.Units[1]}/account")));
        Assert.Equal(0, unit2.GetProperty("openMinorUnits").GetInt64());
    }

    [Fact]
    public async Task A_statement_line_of_an_already_approved_notice_is_linked_not_paid_twice()
    {
        var site = await NewSiteAsync();
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var notice = await Json(await site.Tenant.PostAsJsonAsync(site.Url("/payment-notices"), new
        {
            unitId = site.Units[0], financialAccountId = site.BankAccount, amountMinorUnits = 150_000, transferDate = today.ToString("yyyy-MM-dd"), senderName = "Ayşe Yılmaz"
        }));
        await Json(await site.Manager.PostAsync(site.Url($"/payment-notices/{notice.GetProperty("id").GetGuid()}/approve"), null));

        var xlsx = Workbook([["İşlem Tarihi", "Açıklama", "Tutar", "Bakiye"], [today.ToString("dd.MM.yyyy"), "AYSE YILMAZ EFT", "1500,00", "10000,00"]]);
        var file = new ByteArrayContent(xlsx);
        file.Headers.ContentType = new MediaTypeHeaderValue("application/vnd.openxmlformats-officedocument.spreadsheetml.sheet");
        var form = new MultipartFormDataContent { { file, "file", "ekstre.xlsx" }, { new StringContent(site.BankAccount.ToString()), "financialAccountId" } };
        var result = await Json(await site.Manager.PostAsync(site.Url("/bank-statements/upload"), form));
        Assert.Equal(1, result.GetProperty("newLines").GetInt32());
        Assert.Equal(1, result.GetProperty("autoApplied").GetInt32());

        await using var db = host.NewDb();
        Assert.Equal(1, await db.LedgerEntries.CountAsync(e => e.PropertyId == site.Id && e.EntryType == LedgerEntryType.PaymentCredit));
    }

    private static byte[] Workbook(string[][] rows)
    {
        using var stream = new MemoryStream();
        using (var document = SpreadsheetDocument.Create(stream, SpreadsheetDocumentType.Workbook))
        {
            var workbook = document.AddWorkbookPart();
            workbook.Workbook = new Workbook();
            var sheetPart = workbook.AddNewPart<WorksheetPart>();
            var data = new SheetData();
            foreach (var row in rows)
                data.Append(new Row(row.Select(value => new Cell { DataType = CellValues.InlineString, InlineString = new InlineString(new Text(value)) })));
            sheetPart.Worksheet = new Worksheet(data);
            workbook.Workbook.AppendChild(new Sheets(new Sheet { Id = workbook.GetIdOfPart(sheetPart), SheetId = 1, Name = "Ekstre" }));
        }
        return stream.ToArray();
    }
}
