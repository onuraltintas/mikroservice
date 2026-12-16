using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using QuestPDF.Fluent;
using SiteManagement.Domain;

namespace SiteManagement.IntegrationTests;

/// <summary>16.12.2026: a bill's file read into the payable form, kept with the payable and copied to the expense that pays it.</summary>
[Collection(SiteManagementCollection.Name)]
public sealed class PayableFilesTests(SiteManagementHost host)
{
    private sealed record Site(Guid Id, Guid Account, HttpClient Client)
    {
        public string Url(string path) => $"/api/site-management/v1/properties/{Id}{path}";
    }

    private async Task<Site> NewSiteAsync()
    {
        var manager = Guid.NewGuid();
        var id = await host.SetupAsync(manager, $"Fatura {Guid.NewGuid():N}"[..14], 1);
        await using var db = host.NewDb();
        var account = await db.FinancialAccounts.Where(a => a.PropertyId == id).Select(a => a.Id).FirstAsync();
        return new Site(id, account, host.Client(manager));
    }

    private static async Task<JsonElement> Json(HttpResponseMessage response)
    {
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, $"{(int)response.StatusCode}: {text}");
        return text.Length == 0 ? default : JsonDocument.Parse(text).RootElement.Clone();
    }

    private static Task<HttpResponseMessage> UploadAsync(Site site, string path, byte[] bytes, string name, string type)
    {
        var form = new MultipartFormDataContent();
        var file = new ByteArrayContent(bytes);
        file.Headers.ContentType = new MediaTypeHeaderValue(type);
        form.Add(file, "file", name);
        return site.Client.PostAsync(site.Url(path), form);
    }

    private static string Ubl(string number, string tax = "1112223334", string amount = "1500.00") => $"""
        <?xml version="1.0" encoding="UTF-8"?>
        <Invoice xmlns="urn:oasis:names:specification:ubl:schema:xsd:Invoice-2" xmlns:cac="urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2" xmlns:cbc="urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2">
          <cbc:ID>{number}</cbc:ID><cbc:IssueDate>2026-12-05</cbc:IssueDate>
          <cac:AccountingSupplierParty><cac:Party><cac:PartyIdentification><cbc:ID schemeID="VKN">{tax}</cbc:ID></cac:PartyIdentification>
            <cac:PartyName><cbc:Name>Bekir Muhasebe Hizmetleri</cbc:Name></cac:PartyName></cac:Party></cac:AccountingSupplierParty>
          <cac:PaymentMeans><cbc:PaymentDueDate>2026-12-15</cbc:PaymentDueDate></cac:PaymentMeans>
          <cac:LegalMonetaryTotal><cbc:PayableAmount currencyID="TRY">{amount}</cbc:PayableAmount></cac:LegalMonetaryTotal>
        </Invoice>
        """.Trim();

    private static byte[] PdfBill()
    {
        QuestPDF.Settings.License = QuestPDF.Infrastructure.LicenseType.Community;
        return Document.Create(c => c.Page(p => p.Content().Column(col =>
        {
            col.Item().Text("KILIC ASANSOR SANAYI VE TICARET LTD. STI.");
            col.Item().Text("VKN: 1234567890");
            col.Item().Text("Fatura No: KAS2026000000118");
            col.Item().Text("Fatura Tarihi: 01.12.2026");
            col.Item().Text("Odenecek Tutar 3.600,00 TL");
            col.Item().Text("Son Odeme Tarihi: 25.12.2026");
        }))).GeneratePdf();
    }

    [Fact]
    public async Task An_e_invoice_xml_fills_the_form_and_the_biller_is_remembered_for_the_next_bill()
    {
        var site = await NewSiteAsync();
        var scan = await Json(await UploadAsync(site, "/payables/scan", Encoding.UTF8.GetBytes(Ubl("ABC2026000000042")), "fatura.xml", "text/xml"));
        Assert.Equal("xml", scan.GetProperty("source").GetString());
        Assert.Equal("Bekir Muhasebe Hizmetleri", scan.GetProperty("payeeName").GetString());
        Assert.Equal(150_000, scan.GetProperty("amountMinorUnits").GetInt64());
        Assert.Equal("2026-12-15", scan.GetProperty("dueDate").GetString());
        Assert.Equal("ABC2026000000042", scan.GetProperty("invoiceNumber").GetString());
        Assert.Equal(0, scan.GetProperty("uncertain").GetArrayLength());
        Assert.False(scan.GetProperty("knownVendor").GetBoolean());

        // The manager renames the payee and picks the category, then saves with the file.
        var created = await Json(await site.Client.PostAsJsonAsync(site.Url("/payables"), new
        {
            payeeName = "Bekir Bey", category = "Muhasebe", title = "Muhasebe ücreti (Aralık 2026)", amountMinorUnits = 150_000L, dueDate = "2026-12-15",
            invoiceNumber = "ABC2026000000042", note = (string?)null, fileIds = new[] { scan.GetProperty("fileId").GetGuid() }
        }));
        var file = Assert.Single(created.GetProperty("files").EnumerateArray());
        Assert.Equal("application/xml", file.GetProperty("contentType").GetString());
        var download = await site.Client.GetAsync(site.Url($"/payables/files/{file.GetProperty("id").GetGuid()}"));
        Assert.Equal(HttpStatusCode.OK, download.StatusCode);
        Assert.Contains("ABC2026000000042", await download.Content.ReadAsStringAsync());

        // Next month's bill of the same company: known by its tax number, with the manager's names.
        var next = await Json(await UploadAsync(site, "/payables/scan", Encoding.UTF8.GetBytes(Ubl("ABC2026000000077", amount: "1750.00")), "ocak.xml", "application/xml"));
        Assert.True(next.GetProperty("knownVendor").GetBoolean());
        Assert.Equal("Bekir Bey", next.GetProperty("payeeName").GetString());
        Assert.Equal("Muhasebe", next.GetProperty("category").GetString());
        Assert.Equal(JsonValueKind.Null, next.GetProperty("duplicatePayableId").ValueKind);

        // The same bill again is flagged.
        var again = await Json(await UploadAsync(site, "/payables/scan", Encoding.UTF8.GetBytes(Ubl("ABC2026000000042")), "tekrar.xml", "application/xml"));
        Assert.Equal(created.GetProperty("id").GetGuid(), again.GetProperty("duplicatePayableId").GetGuid());
    }

    [Fact]
    public async Task A_pdf_bill_is_read_by_its_text_and_goes_to_the_expense_when_paid()
    {
        var site = await NewSiteAsync();
        var scan = await Json(await UploadAsync(site, "/payables/scan", PdfBill(), "asansor.pdf", "application/pdf"));
        Assert.Contains("pdf", scan.GetProperty("source").GetString());
        Assert.Equal(360_000, scan.GetProperty("amountMinorUnits").GetInt64());
        Assert.Equal("2026-12-25", scan.GetProperty("dueDate").GetString());
        Assert.Equal("KAS2026000000118", scan.GetProperty("invoiceNumber").GetString());
        Assert.Equal("1234567890", scan.GetProperty("taxNumber").GetString());
        var uncertain = scan.GetProperty("uncertain").EnumerateArray().Select(x => x.GetString()).ToList();
        Assert.Contains("amount", uncertain);

        var bill = await Json(await site.Client.PostAsJsonAsync(site.Url("/payables"), new
        {
            payeeName = "Kılıç Asansör", category = "Asansör Bakım", title = "Asansör bakımı", amountMinorUnits = 360_000L, dueDate = "2026-12-25",
            invoiceNumber = (string?)null, note = (string?)null, fileIds = new[] { scan.GetProperty("fileId").GetGuid() }
        }));
        Assert.Equal("KAS2026000000118", bill.GetProperty("invoiceNumber").GetString());
        var paid = await Json(await site.Client.PostAsJsonAsync(site.Url($"/payables/{bill.GetProperty("id").GetGuid()}/pay"), new
        {
            financialAccountId = site.Account, amountMinorUnits = 360_000L, paidOn = "2026-12-16", hasDocument = false
        }));
        var expenseId = paid.GetProperty("payments")[0].GetProperty("expenseId").GetGuid();
        var docs = await Json(await site.Client.GetAsync(site.Url($"/expenses/{expenseId}/attachments")));
        Assert.Equal("asansor.pdf", Assert.Single(docs.EnumerateArray()).GetProperty("fileName").GetString());
        await using var db = host.NewDb();
        Assert.True((await db.ExpenseRecords.SingleAsync(e => e.Id == expenseId)).HasDocument);
    }

    [Fact]
    public async Task A_file_added_after_payment_also_reaches_the_expense_and_bad_files_are_refused()
    {
        var site = await NewSiteAsync();
        var bill = await Json(await site.Client.PostAsJsonAsync(site.Url("/payables"), new
        {
            payeeName = "Sürmeli Gaz", category = "Doğalgaz", title = "Doğalgaz", amountMinorUnits = 100_000L, dueDate = "2026-12-15"
        }));
        var id = bill.GetProperty("id").GetGuid();
        var paid = await Json(await site.Client.PostAsJsonAsync(site.Url($"/payables/{id}/pay"), new
        {
            financialAccountId = site.Account, amountMinorUnits = 100_000L, paidOn = "2026-12-16", hasDocument = false
        }));
        var expenseId = paid.GetProperty("payments")[0].GetProperty("expenseId").GetGuid();

        byte[] jpeg = [0xFF, 0xD8, 0xFF, 0xE0, 0, 16, (byte)'J', (byte)'F', (byte)'I', (byte)'F', 0, 1, 1, 0, 0, 1, 0, 1, 0, 0, 0xFF, 0xD9];
        await Json(await UploadAsync(site, $"/payables/{id}/files", jpeg, "fatura.jpg", "image/jpeg"));
        var docs = await Json(await site.Client.GetAsync(site.Url($"/expenses/{expenseId}/attachments")));
        Assert.Single(docs.EnumerateArray());

        var bad = await UploadAsync(site, "/payables/scan", Encoding.ASCII.GetBytes("MZ not a bill"), "virus.exe", "application/octet-stream");
        Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);
        Assert.Contains("Payable.FileType", await bad.Content.ReadAsStringAsync());

        // An unreadable photo still gives a form to fill by hand.
        var photo = await Json(await UploadAsync(site, "/payables/scan", jpeg, "kagit.jpg", "image/jpeg"));
        Assert.Equal(JsonValueKind.Null, photo.GetProperty("amountMinorUnits").ValueKind);
        Assert.Contains("okunamadı", photo.GetProperty("message").GetString());
    }
}
