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

    // 21.12.2026: the manager shares a flat's bank details from the mobile flat screen.
    [Fact]
    public async Task A_manager_reads_a_flats_bank_details_with_the_same_reference_the_resident_sees()
    {
        var site = await NewSiteAsync();
        var forManager = await Json(await site.Manager.GetAsync(site.Url($"/units/{site.Units[0]}/payment-info")));
        Assert.Equal(2, forManager.GetProperty("accounts").GetArrayLength());
        var unit = forManager.GetProperty("units").EnumerateArray().Single();
        Assert.Equal(site.Units[0], unit.GetProperty("unitId").GetGuid());
        var reference = unit.GetProperty("paymentReference").GetString();
        Assert.Matches("^OST-[A-HJ-NP-Z2-9]{6}$", reference);
        var forTenant = await Json(await site.Tenant.GetAsync(site.Url("/payment-info")));
        Assert.Equal(reference, forTenant.GetProperty("units")[0].GetProperty("paymentReference").GetString());
        Assert.Equal(HttpStatusCode.NotFound, (await site.Manager.GetAsync(site.Url($"/units/{Guid.NewGuid()}/payment-info"))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await site.Tenant.GetAsync(site.Url($"/units/{site.Units[0]}/payment-info"))).StatusCode);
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
        // 12-13.11 are before the last day already read (14.11); 14.11 itself is read again and its known line skipped.
        Assert.Equal(3, again.GetProperty("skippedBeforeCutoff").GetInt32());
        Assert.Equal(1, again.GetProperty("skippedDuplicates").GetInt32());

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

    private async Task<(string First, string Second)> UnitDigitsAsync(Site site)
    {
        await using var db = host.NewDb();
        var numbers = await db.Units.Where(u => u.Id == site.Units[0] || u.Id == site.Units[1]).ToDictionaryAsync(u => u.Id, u => u.UnitNumber);
        static string Digits(string value) => new(value.Where(char.IsDigit).ToArray());
        return (Digits(numbers[site.Units[0]]), Digits(numbers[site.Units[1]]));
    }

    private static readonly string[] VakifHeader =
        ["HESAP NO", "FİŞ NO", "HAREKET TARIH", "İŞLEM TARİHİ", "KART NO", "İŞLEM", "TUTAR", "BAKİYE", "KANAL", "İŞLEM NO", "REFERANS", "HAVALE", "REF NO", "TCKN", "VKN", "B/A", "AÇIKLAMA"];

    private static string[] VakifRow(DateOnly day, string kind, string amount, string text) =>
        ["00158", "0", day.ToString("dd.MM.yyyy") + " 10:15", day.ToString("dd.MM.yyyy"), "", kind, amount, "1000", "Mobil Bankacılık", "2026" + day.DayNumber, "", "", "", "", "947", amount.StartsWith('-') ? "B" : "A", text];

    private static byte[] Vakif(params string[][] rows) =>
        Workbook([["HESAP SAHİBİ", "ÇINAR SİTE", "", "", "", "", "TARİH VE SAAT", "15.12.2026 22:46"], ["TARİH ARALIĞI", "x"], [], VakifHeader, .. rows]);

    private static async Task<JsonElement> UploadAsync(Site site, byte[] xlsx, string? notBefore = null)
    {
        var file = new ByteArrayContent(xlsx);
        file.Headers.ContentType = new MediaTypeHeaderValue("application/vnd.openxmlformats-officedocument.spreadsheetml.sheet");
        var form = new MultipartFormDataContent { { file, "file", "vakif.xlsx" }, { new StringContent(site.BankAccount.ToString()), "financialAccountId" } };
        if (notBefore is not null) form.Add(new StringContent(notBefore), "notBefore");
        return await Json(await site.Manager.PostAsync(site.Url("/bank-statements/upload"), form));
    }

    [Fact]
    public async Task A_vakifbank_statement_finds_the_unit_the_sender_and_the_biller()
    {
        var site = await NewSiteAsync();
        var (one, two) = await UnitDigitsAsync(site);
        var day = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(-20);
        var result = await UploadAsync(site, Vakif(
            VakifRow(day, "Gelen FAST Anlık Ödeme", "1500", $"Ayşe Yılmaz A blok daire {one} aidat ({day:dd.MM.yyyy} tarihli 7262 sorgu no'lu Türkiye İş Bankası A.Ş. AYŞE YILMAZ hesabından ÇINAR SİTE hesabına gelen FAST)"),
            VakifRow(day.AddDays(1), "Gelen FAST Anlık Ödeme", "700", $"A-{two} aidat ({day:dd.MM.yyyy} tarihli 1608 sorgu no'lu Denizbank A.Ş. KEMAL DEMİR hesabından ÇINAR SİTE hesabına)"),
            VakifRow(day.AddDays(2), "Sürmeli Gaz Tahsilatı", "-950", "Ad Soyad/Ünvan:,Sözleşme No:195035, Fatura No:2389, Son Ödeme Tarihi:14.10.2026, Sürmeli Gaz Tahsilatı"),
            VakifRow(day.AddDays(2), "Gönderilen havale", "-14000", "maaş / TR67 0001 5001 58** **** **51 80 nolu ÇINAR SİTE YÖNETİMİ hesabından TR53 0001 5001 5800 7364 6402 77 nolu ALİ VELİ hesabına 2026 referans nolu havale yapılmıştır.")));

        Assert.Equal(4, result.GetProperty("newLines").GetInt32());
        Assert.Equal(1, result.GetProperty("autoApplied").GetInt32());
        var lines = result.GetProperty("lines").EnumerateArray().ToArray();
        var ayse = lines.Single(l => l.GetProperty("amountMinorUnits").GetInt64() == 150_000);
        Assert.Equal(90, ayse.GetProperty("matchScore").GetInt32());
        Assert.Equal((int)BankLineMatchStatus.Applied, ayse.GetProperty("matchStatus").GetInt32());
        Assert.Equal("AYŞE YILMAZ", ayse.GetProperty("counterpartyName").GetString());

        var kemal = lines.Single(l => l.GetProperty("amountMinorUnits").GetInt64() == 70_000);
        Assert.Equal(site.Units[1], kemal.GetProperty("suggestedUnitId").GetGuid());
        Assert.Equal(75, kemal.GetProperty("matchScore").GetInt32());
        Assert.Equal((int)BankLineMatchStatus.Suggested, kemal.GetProperty("matchStatus").GetInt32());
        Assert.Equal("KEMAL DEMİR", kemal.GetProperty("counterpartyName").GetString());

        var gas = lines.Single(l => l.GetProperty("amountMinorUnits").GetInt64() == 95_000);
        Assert.Equal("Doğalgaz", gas.GetProperty("suggestedExpenseCategory").GetString());
        Assert.Equal("Sürmeli Gaz Tahsilatı", gas.GetProperty("counterpartyName").GetString());
        var salary = lines.Single(l => l.GetProperty("amountMinorUnits").GetInt64() == 1_400_000);
        Assert.Equal("Personel maaş", salary.GetProperty("suggestedExpenseCategory").GetString());
        Assert.Equal("ALİ VELİ", salary.GetProperty("counterpartyName").GetString());

        // The biller is remembered with its category; next month's bill is recorded by itself.
        var applied = await Json(await site.Manager.PostAsJsonAsync(site.Url($"/bank-statements/{result.GetProperty("importId").GetGuid()}/apply"), new
        {
            decisions = new[] { new { lineId = gas.GetProperty("lineId").GetGuid(), targetUnitId = (Guid?)null, expenseCategory = "Doğalgaz", ignore = false, saveAsRule = true } }
        }));
        Assert.Equal(1, applied.GetProperty("expenses").GetInt32());
        Assert.Equal(1, applied.GetProperty("rulesSaved").GetInt32());
        await using (var db = host.NewDb())
            Assert.Equal("Sürmeli Gaz Tahsilatı", await db.ExpenseRecords.Where(x => x.PropertyId == site.Id && x.AmountMinorUnits == 95_000).Select(x => x.Title).SingleAsync());
        var next = await UploadAsync(site, Vakif(VakifRow(day.AddDays(3), "Sürmeli Gaz Tahsilatı", "-1020", "Sözleşme No:195035, Fatura No:2411, Son Ödeme Tarihi:16.11.2026, Sürmeli Gaz Tahsilatı")));
        Assert.Equal(1, next.GetProperty("autoApplied").GetInt32());
    }

    [Fact]
    public async Task A_statement_does_not_look_before_the_last_day_already_read_and_reports_a_gap()
    {
        var site = await NewSiteAsync();
        var day = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(-25);
        var status = await Json(await site.Manager.GetAsync(site.Url($"/bank-statements/status?financialAccountId={site.BankAccount}")));
        Assert.True(!status.TryGetProperty("lastStatementDate", out var none) || none.ValueKind == JsonValueKind.Null);

        var first = await UploadAsync(site, Vakif(
            VakifRow(day, "Gelen FAST Anlık Ödeme", "111", "aidat"),
            VakifRow(day.AddDays(2), "Gelen FAST Anlık Ödeme", "222", "aidat")));
        Assert.Equal(2, first.GetProperty("newLines").GetInt32());
        status = await Json(await site.Manager.GetAsync(site.Url($"/bank-statements/status?financialAccountId={site.BankAccount}")));
        Assert.Equal(day.AddDays(2).ToString("yyyy-MM-dd"), status.GetProperty("lastStatementDate").GetString());

        // A wider file: the days before the last statement day are not taken; that day itself is, without its known lines.
        var wider = await UploadAsync(site, Vakif(
            VakifRow(day.AddDays(-5), "Gelen FAST Anlık Ödeme", "333", "eski"),
            VakifRow(day, "Gelen FAST Anlık Ödeme", "111", "aidat"),
            VakifRow(day.AddDays(2), "Gelen FAST Anlık Ödeme", "222", "aidat"),
            VakifRow(day.AddDays(2), "Gelen FAST Anlık Ödeme", "444", "aynı gün yeni"),
            VakifRow(day.AddDays(3), "Gelen FAST Anlık Ödeme", "555", "yeni")));
        Assert.Equal(2, wider.GetProperty("skippedBeforeCutoff").GetInt32());
        Assert.Equal(1, wider.GetProperty("skippedDuplicates").GetInt32());
        Assert.Equal(2, wider.GetProperty("newLines").GetInt32());
        Assert.True(!wider.TryGetProperty("gapWarning", out var noGap) || noGap.ValueKind == JsonValueKind.Null);

        var gap = await UploadAsync(site, Vakif(VakifRow(day.AddDays(10), "Gelen FAST Anlık Ödeme", "666", "sonra")));
        Assert.Contains("Aradaki günlerin", gap.GetProperty("gapWarning").GetString());

        // The manager can still go further back on purpose.
        var back = await UploadAsync(site, Vakif(VakifRow(day.AddDays(-5), "Gelen FAST Anlık Ödeme", "333", "eski")), day.AddDays(-30).ToString("yyyy-MM-dd"));
        Assert.Equal(1, back.GetProperty("newLines").GetInt32());
        Assert.Equal(0, back.GetProperty("skippedBeforeCutoff").GetInt32());
    }

    [Fact]
    public async Task Money_already_entered_by_hand_is_not_recorded_again_from_the_statement_unless_forced()
    {
        var site = await NewSiteAsync();
        var (_, two) = await UnitDigitsAsync(site);
        var day = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(-4);
        await Json(await site.Manager.PostAsJsonAsync(site.Url("/payments"), new
        {
            unitId = site.Units[1], financialAccountId = site.BankAccount, paymentMethod = 2, amountMinorUnits = 40_000, paymentDate = day.ToString("yyyy-MM-dd"), description = "Elden havale"
        }));
        await Json(await site.Manager.PostAsJsonAsync(site.Url("/expenses"), new
        {
            financialAccountId = site.BankAccount, category = "Su", title = "Su faturası", vendorName = (string?)null, amountMinorUnits = 12_345,
            expenseDate = day.ToString("yyyy-MM-dd"), hasDocument = false, noDocumentReason = "Test"
        }));

        var csv = $"Tarih;Açıklama;Tutar;Karşı Taraf;IBAN\n{day.AddDays(1):dd.MM.yyyy};A{two} aidat;400,00;MEHMET DEMIR;\n{day.AddDays(2):dd.MM.yyyy};SU FATURASI;-123,45;YOZGAT SU;\n{day.AddDays(2):dd.MM.yyyy};A{two} aidat;400,00;MEHMET DEMIR;\n";
        var result = await Json(await site.Manager.PostAsJsonAsync(site.Url("/bank-statements/import"), new { financialAccountId = site.BankAccount, sourceFileName = "elle.csv", content = csv }));
        Assert.Equal(2, result.GetProperty("alreadyRecorded").GetInt32());
        var lines = result.GetProperty("lines").EnumerateArray().ToArray();
        var recorded = lines.Where(l => l.GetProperty("matchStatus").GetInt32() == (int)BankLineMatchStatus.AlreadyRecorded).ToArray();
        Assert.Contains(recorded, l => l.GetProperty("direction").GetInt32() == (int)BankLineDirection.OutgoingDebit);
        var payment = recorded.Single(l => l.GetProperty("direction").GetInt32() == (int)BankLineDirection.IncomingCredit);
        // The second 400 TL is new money for the same unit (the hand-entered payment is used once) and is recorded by itself.
        Assert.Equal(1, result.GetProperty("autoApplied").GetInt32());

        await using (var db = host.NewDb())
        {
            Assert.Equal(2, await db.LedgerEntries.CountAsync(e => e.PropertyId == site.Id && e.EntryType == LedgerEntryType.PaymentCredit && e.UnitId == site.Units[1]));
            Assert.Equal(1, await db.ExpenseRecords.CountAsync(e => e.PropertyId == site.Id));
        }

        // Not applied without force; applied when the manager insists.
        var importId = result.GetProperty("importId").GetGuid();
        var skipped = await Json(await site.Manager.PostAsJsonAsync(site.Url($"/bank-statements/{importId}/apply"), new
        {
            decisions = new[] { new { lineId = payment.GetProperty("lineId").GetGuid(), targetUnitId = (Guid?)site.Units[1], expenseCategory = (string?)null, ignore = false, saveAsRule = false, force = false } }
        }));
        Assert.Equal(0, skipped.GetProperty("payments").GetInt32());
        var forced = await Json(await site.Manager.PostAsJsonAsync(site.Url($"/bank-statements/{importId}/apply"), new
        {
            decisions = new[] { new { lineId = payment.GetProperty("lineId").GetGuid(), targetUnitId = (Guid?)site.Units[1], expenseCategory = (string?)null, ignore = false, saveAsRule = false, force = true } }
        }));
        Assert.Equal(1, forced.GetProperty("payments").GetInt32());
    }

    [Fact]
    public async Task A_corrected_expense_category_follows_the_bill_by_its_subscriber_number_and_uses_the_sites_own_categories()
    {
        var site = await NewSiteAsync();
        var day = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(-20);
        await Json(await site.Manager.PostAsJsonAsync(site.Url("/expenses"), new
        {
            financialAccountId = site.BankAccount, category = "Çalışan Sigorta", title = "SGK", vendorName = (string?)null, amountMinorUnits = 1_000,
            expenseDate = day.AddDays(-30).ToString("yyyy-MM-dd"), hasDocument = false, noDocumentReason = "Test"
        }));
        // As on the first live upload: the electricity company was remembered by its name.
        await using (var db = host.NewDb())
        {
            db.BankMatchRules.Add(new BankMatchRule { Id = Guid.NewGuid(), PropertyId = site.Id, Direction = BankLineDirection.OutgoingDebit,
                MatchPattern = "Clk Çamlıbel Elektrik Tahsilatı", TargetExpenseCategory = "Elektrik", CreatedAtUtc = DateTimeOffset.UtcNow });
            await db.SaveChangesAsync();
        }
        static string Bill(string number) => $"Hesap Numarası:{number},Ad Soyad/Unvan:ÇINAR SİTE,Fatura Numarası: 75418,Son Ödeme Tarihi:11.12.2026, Clk Çamlıbel Elektrik Tahsilatı";

        var first = await UploadAsync(site, Vakif(
            VakifRow(day, "CLK Çamlıbel Elektrik Tahsilatı", "-7405", Bill("7542806162")),
            VakifRow(day, "SGK MOSİP Tahsilatı", "-2840,58", "Sicil No: 2683201011048532066, Ad/Ünvan: ÇINAR SİTE , S.Ö.T: 30.11.2026, SGK MOSİP Otmk Tahsilatı")));
        var lines = first.GetProperty("lines").EnumerateArray().ToArray();
        var sgk = lines.Single(l => l.GetProperty("amountMinorUnits").GetInt64() == 284_058);
        Assert.Equal("Çalışan Sigorta", sgk.GetProperty("suggestedExpenseCategory").GetString());
        var g = lines.Single(l => l.GetProperty("amountMinorUnits").GetInt64() == 740_500);
        Assert.Equal((int)BankLineMatchStatus.Applied, g.GetProperty("matchStatus").GetInt32());

        Guid expenseId;
        await using (var db = host.NewDb())
            expenseId = await db.ExpenseRecords.Where(x => x.PropertyId == site.Id && x.AmountMinorUnits == 740_500).Select(x => x.Id).SingleAsync();
        var changed = await site.Manager.PutAsJsonAsync(site.Url($"/expenses/{expenseId}/category"), new { category = "Elektrik G Blok" });
        Assert.Equal(HttpStatusCode.NoContent, changed.StatusCode);

        await using (var db = host.NewDb())
        {
            Assert.Equal("Elektrik G Blok", await db.ExpenseRecords.Where(x => x.Id == expenseId).Select(x => x.Category).SingleAsync());
            var rules = await db.BankMatchRules.Where(r => r.PropertyId == site.Id && r.Direction == BankLineDirection.OutgoingDebit).ToListAsync();
            Assert.Equal("Elektrik G Blok", rules.Single(r => r.MatchPattern == "7542806162").TargetExpenseCategory);
            Assert.DoesNotContain(rules, r => r.MatchPattern == "Clk Çamlıbel Elektrik Tahsilatı");
        }

        // Next month: block G's bill goes to its category by itself; block H's (another number) waits for the manager.
        var next = await UploadAsync(site, Vakif(
            VakifRow(day.AddDays(30), "CLK Çamlıbel Elektrik Tahsilatı", "-6100", Bill("7542806162")),
            VakifRow(day.AddDays(30), "CLK Çamlıbel Elektrik Tahsilatı", "-2500", Bill("8021299273"))));
        Assert.Equal(1, next.GetProperty("autoApplied").GetInt32());
        var h = next.GetProperty("lines").EnumerateArray().Single(l => l.GetProperty("amountMinorUnits").GetInt64() == 250_000);
        Assert.Equal((int)BankLineMatchStatus.Suggested, h.GetProperty("matchStatus").GetInt32());
        await using (var db = host.NewDb())
            Assert.Equal(1, await db.ExpenseRecords.CountAsync(x => x.PropertyId == site.Id && x.Category == "Elektrik G Blok" && x.AmountMinorUnits == 610_000));

        var missing = await site.Manager.PutAsJsonAsync(site.Url($"/expenses/{Guid.NewGuid()}/category"), new { category = "X" });
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
    }

    [Fact]
    public async Task Expense_categories_can_be_added_renamed_merged_hidden_and_deleted_when_unused()
    {
        var site = await NewSiteAsync();
        var day = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(-5).ToString("yyyy-MM-dd");
        async Task Expense(string category, long amount) => await Json(await site.Manager.PostAsJsonAsync(site.Url("/expenses"), new
        {
            financialAccountId = site.BankAccount, category, title = category, vendorName = (string?)null, amountMinorUnits = amount, expenseDate = day, hasDocument = false, noDocumentReason = "Test"
        }));
        await Expense("SGK", 1_000);
        await Expense("Çalışan Sigorta", 2_000);
        await Expense("Elektrik", 3_000);
        await using (var db = host.NewDb())
        {
            db.BankMatchRules.Add(new BankMatchRule { Id = Guid.NewGuid(), PropertyId = site.Id, Direction = BankLineDirection.OutgoingDebit, MatchPattern = "SGK MOSİP", TargetExpenseCategory = "SGK", CreatedAtUtc = DateTimeOffset.UtcNow });
            await db.SaveChangesAsync();
        }

        var added = await Json(await site.Manager.PostAsJsonAsync(site.Url("/expense-categories"), new { name = "Muhasebe" }));
        Assert.Equal(0, added.GetProperty("expenseCount").GetInt32());
        Assert.Equal(HttpStatusCode.BadRequest, (await site.Manager.PostAsJsonAsync(site.Url("/expense-categories"), new { name = "Elektrik" })).StatusCode);

        // Merge: "SGK" into "Çalışan Sigorta"; its expense and the remembered rule follow.
        Assert.Equal(HttpStatusCode.NoContent, (await site.Manager.PutAsJsonAsync(site.Url("/expense-categories"), new { name = "SGK", newName = "Çalışan Sigorta" })).StatusCode);
        // Rename: "Elektrik" to "Elektrik G Blok".
        Assert.Equal(HttpStatusCode.NoContent, (await site.Manager.PutAsJsonAsync(site.Url("/expense-categories"), new { name = "Elektrik", newName = "Elektrik G Blok" })).StatusCode);
        // Hide a category in use; it stays on its expenses.
        Assert.Equal(HttpStatusCode.NoContent, (await site.Manager.PutAsJsonAsync(site.Url("/expense-categories"), new { name = "Elektrik G Blok", isHidden = true })).StatusCode);

        var list = (await Json(await site.Manager.GetAsync(site.Url("/expense-categories")))).EnumerateArray().ToDictionary(c => c.GetProperty("name").GetString()!);
        Assert.False(list.ContainsKey("SGK"));
        Assert.False(list.ContainsKey("Elektrik"));
        Assert.Equal(2, list["Çalışan Sigorta"].GetProperty("expenseCount").GetInt32());
        Assert.Equal(3_000, list["Çalışan Sigorta"].GetProperty("totalMinorUnits").GetInt64());
        Assert.True(list["Elektrik G Blok"].GetProperty("isHidden").GetBoolean());
        Assert.True(list["Muhasebe"].GetProperty("isDefined").GetBoolean());
        await using (var db = host.NewDb())
            Assert.Equal("Çalışan Sigorta", await db.BankMatchRules.Where(r => r.PropertyId == site.Id && r.MatchPattern == "SGK MOSİP").Select(r => r.TargetExpenseCategory).SingleAsync());

        // Delete: only an unused category.
        Assert.Equal(HttpStatusCode.BadRequest, (await site.Manager.DeleteAsync(site.Url("/expense-categories?name=" + Uri.EscapeDataString("Çalışan Sigorta")))).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await site.Manager.DeleteAsync(site.Url("/expense-categories?name=Muhasebe"))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await site.Manager.DeleteAsync(site.Url("/expense-categories?name=Muhasebe"))).StatusCode);
        Assert.Contains((await site.Tenant.PostAsJsonAsync(site.Url("/expense-categories"), new { name = "X" })).StatusCode, new[] { HttpStatusCode.Forbidden, HttpStatusCode.NotFound });
    }

    [Fact]
    public async Task A_charge_type_never_used_can_be_deleted_one_in_use_or_aidat_cannot()
    {
        var site = await NewSiteAsync();
        var types = (await Json(await site.Manager.GetAsync(site.Url("/charge-types")))).EnumerateArray().ToArray();
        Guid Id(string code) => types.First(t => t.GetProperty("code").GetString() == code).GetProperty("id").GetGuid();
        var created = await Json(await site.Manager.PostAsJsonAsync(site.Url("/charge-types"), new
        {
            name = "Bahçe katkı", color = "#7C3AED", assignment = 2, tenantSharePercent = 0, lateFeeApplies = false, cardPayable = true, isActive = true, sortOrder = 50
        }));
        Assert.Equal(HttpStatusCode.NoContent, (await site.Manager.DeleteAsync(site.Url($"/charge-types/{created.GetProperty("id").GetGuid()}"))).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await site.Manager.DeleteAsync(site.Url($"/charge-types/{Id("SU")}"))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await site.Manager.DeleteAsync(site.Url($"/charge-types/{Id("AIDAT")}"))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await site.Manager.DeleteAsync(site.Url($"/charge-types/{Guid.NewGuid()}"))).StatusCode);

        // A type something was charged with stays (it can be closed).
        var demirbas = Id("DEMIRBAS");
        await Json(await site.Manager.PostAsJsonAsync(site.Url("/charges"), new
        {
            chargeTypeId = demirbas, method = 1, amountMinorUnits = 10_000, period = "2026-11", dueDate = "2026-11-20", description = "Demirbaş",
            scope = new { includeVacant = true }, publish = true
        }));
        var inUse = await site.Manager.DeleteAsync(site.Url($"/charge-types/{demirbas}"));
        Assert.Equal(HttpStatusCode.BadRequest, inUse.StatusCode);
        Assert.Contains("kapatın", await inUse.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Earlier_statements_are_listed_and_reopening_one_marks_money_entered_since_as_already_recorded()
    {
        var site = await NewSiteAsync();
        var day = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(-6);
        var csv = $"Tarih;Açıklama;Tutar;Karşı Taraf;IBAN\n{day:dd.MM.yyyy};AIDAT;777,00;;\n{day:dd.MM.yyyy};KIRTASIYE;-55,00;;\n";
        var first = await Json(await site.Manager.PostAsJsonAsync(site.Url("/bank-statements/import"), new { financialAccountId = site.BankAccount, sourceFileName = "aralik.csv", content = csv }));
        var importId = first.GetProperty("importId").GetGuid();

        var list = (await Json(await site.Manager.GetAsync(site.Url("/bank-statements")))).EnumerateArray().Single();
        Assert.Equal(importId, list.GetProperty("importId").GetGuid());
        Assert.Equal("aralik.csv", list.GetProperty("sourceFileName").GetString());
        Assert.Equal(2, list.GetProperty("waiting").GetInt32());

        // The manager entered the 777 TL by hand meanwhile.
        await Json(await site.Manager.PostAsJsonAsync(site.Url("/payments"), new
        {
            unitId = site.Units[1], financialAccountId = site.BankAccount, paymentMethod = 2, amountMinorUnits = 77_700, paymentDate = day.ToString("yyyy-MM-dd"), description = "Elle"
        }));
        var lines = (await Json(await site.Manager.PostAsync(site.Url($"/bank-statements/{importId}/recheck"), null))).EnumerateArray().ToArray();
        var aidat = lines.Single(l => l.GetProperty("amountMinorUnits").GetInt64() == 77_700);
        Assert.Equal((int)BankLineMatchStatus.AlreadyRecorded, aidat.GetProperty("matchStatus").GetInt32());
        Assert.Equal(site.Units[1], aidat.GetProperty("suggestedUnitId").GetGuid());

        list = (await Json(await site.Manager.GetAsync(site.Url("/bank-statements")))).EnumerateArray().Single();
        Assert.Equal(1, list.GetProperty("alreadyRecorded").GetInt32());
        Assert.Equal(1, list.GetProperty("waiting").GetInt32());
        Assert.Equal(HttpStatusCode.BadRequest, (await site.Manager.PostAsync(site.Url($"/bank-statements/{Guid.NewGuid()}/recheck"), null)).StatusCode);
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
