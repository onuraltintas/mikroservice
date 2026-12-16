using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using SiteManagement.Infrastructure.Payables;
using Xunit;

namespace SiteManagement.Application.UnitTests;

/// <summary>16.12.2026: reading bills without AI: label rules on text, the e-Arşiv QR JSON and UBL-TR XML.</summary>
public sealed class InvoiceReadingTests
{
    private const string EArsivText = """
        KILIÇ ASANSÖR SANAYİ VE TİCARET LTD. ŞTİ.
        Atatürk Bulv. No:12 Çankaya / ANKARA
        Vergi Dairesi: Kavaklıdere VKN: 1234567890
        e-Arşiv Fatura
        SAYIN
        YEMENOĞLU BULVAR 1071 SİTESİ G-H BLOKLARI APARTMAN YÖNETİCİLİĞİ
        VKN: 9876543210
        Fatura No: KAS2026000000118
        Fatura Tarihi: 01-12-2026
        ETTN: 3f2b8c1e-9a4d-4c2b-8f1e-0123456789ab
        Asansör aylık bakım bedeli 1 Adet 3.000,00 TL
        Mal Hizmet Toplam Tutarı 3.000,00 TL
        Hesaplanan KDV (%20) 600,00 TL
        Vergiler Dahil Toplam Tutar 3.600,00 TL
        Ödenecek Tutar 3.600,00 TL
        Son Ödeme Tarihi: 25.12.2026
        """;

    [Fact]
    public void An_e_arsiv_bill_text_gives_payee_number_dates_and_the_amount_to_pay()
    {
        var d = InvoiceText.Parse(EArsivText, "pdf");
        Assert.Equal(360_000, d.AmountMinorUnits);
        Assert.Equal(new DateOnly(2026, 12, 25), d.DueDate);
        Assert.Equal(new DateOnly(2026, 12, 1), d.InvoiceDate);
        Assert.Equal("KAS2026000000118", d.InvoiceNumber);
        Assert.Equal("3f2b8c1e-9a4d-4c2b-8f1e-0123456789ab", d.Ettn);
        Assert.StartsWith("KILIÇ ASANSÖR", d.PayeeName);
        // The seller's number comes first; the buyer's (after SAYIN) is a candidate too.
        Assert.Equal(["1234567890", "9876543210"], d.TaxNumbers);
        Assert.Contains("amount", d.Uncertain);
        Assert.Contains("dueDate", d.Uncertain);
    }

    [Fact]
    public void An_electricity_bill_gives_the_subscriber_number_and_due_date()
    {
        var d = InvoiceText.Parse("""
            ÇAMLIBEL ELEKTRİK PERAKENDE SATIŞ A.Ş.
            Sözleşme Hesap No: 7542806162
            Fatura Numarası: 754185271984
            Fatura Tarihi 25.11.2026
            Son Ödeme Tarihi
            11.12.2026
            Toplam Tüketim 812 kWh
            Ödenecek Tutar: 7.405,00 TL
            """, "pdf");
        Assert.Equal("7542806162", d.SubscriberNo);
        Assert.Equal("754185271984", d.InvoiceNumber);
        Assert.Equal(new DateOnly(2026, 12, 11), d.DueDate);
        Assert.Equal(740_500, d.AmountMinorUnits);
        Assert.StartsWith("ÇAMLIBEL ELEKTRİK", d.PayeeName);
    }

    [Fact]
    public void Noisy_ocr_in_capitals_without_turkish_letters_still_reads()
    {
        var d = InvoiceText.Parse("""
            SURMELI GAZ DAGITIM A.S
            ABONE NO : 195035
            SON ODEME TARIHI : 15/12/2026
            GENEL TOPLAM 101.000,00
            ODENECEK TUTAR : 100.830,00 TL
            """, "ocr");
        Assert.Equal(10_083_000, d.AmountMinorUnits);
        Assert.Equal(new DateOnly(2026, 12, 15), d.DueDate);
        Assert.Equal("195035", d.SubscriberNo);
        Assert.Equal("ocr", d.Source);
    }

    [Fact]
    public void Text_without_labels_gives_nothing_rather_than_a_guess()
    {
        var d = InvoiceText.Parse("Merhaba\n12,50\n2026 yılı\n", "ocr");
        Assert.Null(d.AmountMinorUnits);
        Assert.Null(d.DueDate);
        Assert.Null(d.InvoiceNumber);
        Assert.Empty(InvoiceText.Parse("", "ocr").TaxNumbers);
    }

    [Theory]
    [InlineData("3.600,00 TL", 360_000L)]
    [InlineData("100.830,00", 10_083_000L)]
    [InlineData("14000,00₺", 1_400_000L)]
    [InlineData("1 234,56", 123_456L)]
    [InlineData("3600.00", 360_000L)]
    [InlineData("15.12.2026", null)]
    [InlineData("yok", null)]
    public void Turkish_amounts(string text, long? expected) => Assert.Equal(expected, InvoiceText.ParseMoney(text));

    [Theory]
    [InlineData("15.12.2026", 2026, 12, 15)]
    [InlineData("5/1/2027", 2027, 1, 5)]
    [InlineData("2026-12-01", 2026, 12, 1)]
    public void Dates(string text, int y, int m, int d) => Assert.Equal(new DateOnly(y, m, d), InvoiceText.ParseDate(text));

    [Fact]
    public void Impossible_dates_are_not_read() => Assert.Null(InvoiceText.ParseDate("31.02.2026"));

    [Fact]
    public void The_e_arsiv_qr_json_is_exact()
    {
        var d = EArsivQr.TryParse("""{"vkntckn":"1234567890","avkntckn":"9876543210","senaryo":"EARSIVFATURA","tip":"SATIS","tarih":"2026-12-01","no":"KAS2026000000118","ettn":"3F2B8C1E-9A4D-4C2B-8F1E-0123456789AB","parabirimi":"TRY","malhizmettoplam":"3000","hesaplanankdv(20)":"600","vergidahil":"3600","odenecek":"3600.00"}""");
        Assert.NotNull(d);
        Assert.Equal("qr", d.Source);
        Assert.Equal(["1234567890"], d.TaxNumbers);
        Assert.Equal("KAS2026000000118", d.InvoiceNumber);
        Assert.Equal(360_000, d.AmountMinorUnits);
        Assert.Equal(new DateOnly(2026, 12, 1), d.InvoiceDate);
        Assert.Equal("3f2b8c1e-9a4d-4c2b-8f1e-0123456789ab", d.Ettn);
        Assert.Empty(d.Uncertain);
        Assert.Null(EArsivQr.TryParse("https://example.com"));
        Assert.Null(EArsivQr.TryParse("{bozuk"));
    }

    [Fact]
    public void The_qr_wins_and_the_text_fills_what_it_lacks()
    {
        var qr = EArsivQr.TryParse("""{"vkntckn":"1234567890","no":"KAS2026000000118","tarih":"2026-12-01","odenecek":"3600"}""")!;
        var merged = qr.Fill(InvoiceText.Parse(EArsivText.Replace("Ödenecek Tutar 3.600,00", "Ödenecek Tutar 9.999,00"), "pdf"));
        Assert.Equal(360_000, merged.AmountMinorUnits);
        Assert.DoesNotContain("amount", merged.Uncertain);
        Assert.Equal(new DateOnly(2026, 12, 25), merged.DueDate);
        Assert.Contains("dueDate", merged.Uncertain);
        Assert.Equal("qr+pdf", merged.Source);
    }

    public const string Ubl = """
        <?xml version="1.0" encoding="UTF-8"?>
        <Invoice xmlns="urn:oasis:names:specification:ubl:schema:xsd:Invoice-2"
                 xmlns:cac="urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2"
                 xmlns:cbc="urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2">
          <cbc:ID>ABC2026000000042</cbc:ID>
          <cbc:UUID>11111111-2222-3333-4444-555555555555</cbc:UUID>
          <cbc:IssueDate>2026-12-05</cbc:IssueDate>
          <cac:AccountingSupplierParty><cac:Party>
            <cac:PartyIdentification><cbc:ID schemeID="VKN">1112223334</cbc:ID></cac:PartyIdentification>
            <cac:PartyIdentification><cbc:ID schemeID="MERSISNO">0111222333444555</cbc:ID></cac:PartyIdentification>
            <cac:PartyName><cbc:Name>Bekir Muhasebe Hizmetleri</cbc:Name></cac:PartyName>
          </cac:Party></cac:AccountingSupplierParty>
          <cac:PaymentMeans><cbc:PaymentMeansCode>42</cbc:PaymentMeansCode><cbc:PaymentDueDate>2026-12-15</cbc:PaymentDueDate></cac:PaymentMeans>
          <cac:LegalMonetaryTotal>
            <cbc:TaxInclusiveAmount currencyID="TRY">1500.00</cbc:TaxInclusiveAmount>
            <cbc:PayableAmount currencyID="TRY">1500.00</cbc:PayableAmount>
          </cac:LegalMonetaryTotal>
        </Invoice>
        """;

    [Fact]
    public void A_ubl_tr_e_invoice_is_exact()
    {
        var d = UblInvoice.TryParse(Encoding.UTF8.GetBytes(Ubl.Trim()));
        Assert.NotNull(d);
        Assert.Equal("Bekir Muhasebe Hizmetleri", d.PayeeName);
        Assert.Equal(["1112223334"], d.TaxNumbers);
        Assert.Equal("ABC2026000000042", d.InvoiceNumber);
        Assert.Equal(new DateOnly(2026, 12, 5), d.InvoiceDate);
        Assert.Equal(new DateOnly(2026, 12, 15), d.DueDate);
        Assert.Equal(150_000, d.AmountMinorUnits);
        Assert.Empty(d.Uncertain);
        Assert.Null(UblInvoice.TryParse(Encoding.UTF8.GetBytes("<html><body>x</body></html>")));
        Assert.Null(UblInvoice.TryParse(Encoding.UTF8.GetBytes("<Invoice")));
    }

    [Fact]
    public void File_types_by_their_first_bytes()
    {
        Assert.Equal("application/pdf", PayableOperations.ContentTypeOf(Encoding.ASCII.GetBytes("%PDF-1.7 ...")));
        Assert.Equal("image/png", PayableOperations.ContentTypeOf([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]));
        Assert.Equal("image/jpeg", PayableOperations.ContentTypeOf([0xFF, 0xD8, 0xFF, 0xE0]));
        Assert.Equal("application/xml", PayableOperations.ContentTypeOf([0xEF, 0xBB, 0xBF, (byte)'\n', (byte)'<', (byte)'?']));
        Assert.Null(PayableOperations.ContentTypeOf(Encoding.ASCII.GetBytes("MZ executable")));
    }

    private sealed class FakeTools(string? qr, string? ocr) : IInvoiceTools
    {
        public Task<string?> ReadQrAsync(string imagePath, CancellationToken ct) => Task.FromResult(qr);
        public Task<string?> OcrAsync(string imagePath, CancellationToken ct) => Task.FromResult(ocr);
        public Task<IReadOnlyList<string>> RenderPdfAsync(string pdfPath, string outputPrefix, int pages, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<string>>([]);
    }

    [Fact]
    public async Task A_photo_is_read_by_its_qr_code_and_ocr_fills_the_due_date()
    {
        var reader = new InvoiceReader(new FakeTools("""{"vkntckn":"1234567890","no":"KAS2026000000118","odenecek":"3600"}""", EArsivText),
            NullLogger<InvoiceReader>.Instance);
        var d = await reader.ReadAsync([0xFF, 0xD8, 0xFF, 0xE0, 1, 2, 3], "image/jpeg", CancellationToken.None);
        Assert.Equal("qr+ocr", d.Source);
        Assert.Equal(360_000, d.AmountMinorUnits);
        Assert.Equal(new DateOnly(2026, 12, 25), d.DueDate);
        Assert.Contains("dueDate", d.Uncertain);
    }

    [Fact]
    public async Task Without_tools_a_photo_gives_an_empty_form()
    {
        var reader = new InvoiceReader(new FakeTools(null, null), NullLogger<InvoiceReader>.Instance);
        var d = await reader.ReadAsync([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A], "image/png", CancellationToken.None);
        Assert.Null(d.AmountMinorUnits);
        Assert.Null(d.PayeeName);
    }

    // Real outputs of the service image's tools (tesseract 5 tur+eng, zbarimg) on sample bills, 16.12.2026.
    private const string TesseractPhoto = """
        KILIÇ ASANSÖR SANAYİ VE TİCARET LTD. ŞTİ.
        Atatürk Bulv. No:12 Çankaya / ANKARA
        Vergi Dairesi: Kavaklıdere VKN: 1234567890

        e-Arşiv Fatura
        SAYIN
        YEMENOĞLU BULVAR 1071 SİTESİ YÖNETİCİLİĞİ

        Fatura No: KAS2026000000118

        Fatura Tarihi: 01.12.2026

        Asansör aylık bakım bedeli 3.000,00 TL
        Hesaplanan KDV (420) 600,00 TL
        Vergiler Dahil Toplam Tutar 3.600,00 TL
        Ödenecek Tutar 3.600,00 TL

        Son Odeme Tarihi: 25.12.2026
        """;

    private const string TesseractScannedPdf = """
        KILIÇ ASANSÖR SANAYİ VE TİCARET LTD. ŞTİ.
        Atatürk Bulv. No:12 Çankaya / ANKARA
        Vergi Dairesi: Kavaklıdere VKN: 1234567890

        e-Arşiv Fatura
        SAYIN
        YEMENOĞLU BULVAR 1071 SİTESİ YÖNETİCİLİĞİ

        Fatura No: KAS2026000000118

        Fatura Tarihi: 01.12.2026

        Asansör aylık bakım bedeli 3.000,00 TL
        Hesaplanan KDV (9620) 600,00 TL
        Vergiler Dahil Toplam Tutar 3.600,00 TL
        Ödenecek Tutar (3.600,00 TL

        Son Ödeme Tarihi: 25.12.2026
        """;

    private const string ZbarQr = """
        {"vkntckn": "1234567890", "avkntckn": "9876543210", "senaryo": "EARSIVFATURA", "tip": "SATIS", "tarih": "2026-12-01", "no": "KAS2026000000118", "ettn": "3f2b8c1e-9a4d-4c2b-8f1e-0123456789ab", "parabirimi": "TRY", "malhizmettoplam": "3000", "hesaplanankdv(20)": "600", "vergidahil": "3600", "odenecek": "3600"}
        """;

    [Fact]
    public void Tesseract_output_of_a_photo_and_a_scanned_pdf_reads_the_same_bill()
    {
        foreach (var text in new[] { TesseractPhoto, TesseractScannedPdf })
        {
            var d = InvoiceText.Parse(text, "ocr");
            Assert.Equal(360_000, d.AmountMinorUnits);
            Assert.Equal(new DateOnly(2026, 12, 25), d.DueDate);
            Assert.Equal("KAS2026000000118", d.InvoiceNumber);
            Assert.Equal("1234567890", d.TaxNumbers[0]);
            Assert.StartsWith("KILIÇ ASANSÖR", d.PayeeName);
        }
    }

    [Fact]
    public void Zbarimg_output_of_an_e_arsiv_qr_is_read()
    {
        var d = EArsivQr.TryParse(ZbarQr);
        Assert.NotNull(d);
        Assert.Equal(360_000, d.AmountMinorUnits);
        Assert.Equal("KAS2026000000118", d.InvoiceNumber);
    }
}
