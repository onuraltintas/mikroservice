using System.Text;
using Payment.Domain;

namespace Payment.IntegrationTests;

/// <summary>A made-up statement in the layout Halkbank exports (semicolons, Windows-1254, direction in "B/A").</summary>
internal static class HalkbankSample
{
    public const string Iban = "TR330006100519786457841326";

    public static byte[] File(string iban, params (string Date, string Reference, string Amount, string Direction, string Description)[] lines)
    {
        var text = new StringBuilder()
            .Append("Şube Kodu:                    ;0000                         ;;;;;\r\n")
            .Append("Şube Adı:                     ;ÖRNEK ŞB.                    ;;;;;\r\n")
            .Append("Hesap No:                     ;00000000                     ;;;;;\r\n")
            .Append($"IBAN No:                      ;{iban}                      ;;;;;\r\n")
            .Append("Sorgu Başlangıç Tarihi:       ;2026-08-17                   ;;;;;\r\n")
            .Append("Sorgu Bitiş Tarihi:           ;2026-11-15                   ;;;;;\r\n")
            .Append(";;;;;;;;;;\r\n")
            .Append("İŞLEM TARİHİ;BİM REF                   ;TUTAR                        ;B/A;BAKİYE                   ;AÇIKLAMA                      ;VALOR       ;REFERANS        ;MENÜ ;\r\n");
        foreach (var line in lines)
            text.Append($"{line.Date}  ;{line.Reference};        {line.Amount}    ;{line.Direction}  ;                1.000,00;{line.Description}                    ;{line.Date}  ;20260000HV000001;HVLE ;\r\n");
        text.Append(";;;;;;;;;;\r\n")
            .Append("\"Söz konusu hesap hareket bilgilerinin değiştirilmesi ihtimaline istinaden;taraflar arasındaki uyuşmazlıklarda Banka kayıtları esas alınır.\";;;;;\r\n")
            .Append("İnternet Sitesi Adresi: www.example.invalid;;;;;\r\n");
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        return Encoding.GetEncoding(1254).GetBytes(text.ToString());
    }
}

/// <summary>The table reader moved from Billing (28.11.2026); Billing's own cases.</summary>
public sealed class StatementTableTests
{
    private const string BillingAlphabet = "23456789ABCDEFGHJKMNPQRSTUVWXYZ";

    [Theory]
    [InlineData("HAVALE - TEST KİŞİ TARAFINDAN GÖNDERİLEN,EDU-7K4Q2M,TR33", "EDU-7K4Q2M")]
    [InlineData("edu 7k4q2m koçluk ödemesi", "EDU-7K4Q2M")]
    [InlineData("EDU7K4Q2M", "EDU-7K4Q2M")]
    [InlineData("ödeme EDU_7K4Q2M.", "EDU-7K4Q2M")]
    // Not a code: a letter outside the alphabet (O, I, L, 0, 1), too short, or glued to other letters.
    [InlineData("EDU-7K4Q2O", null)]
    [InlineData("EDU-7K4Q2", null)]
    [InlineData("XEDU-7K4Q2M", null)]
    [InlineData("EDU-7K4Q2M9", null)]
    [InlineData("EDUCATION FEE", null)]
    [InlineData("", null)]
    public void Payment_code_is_read_from_a_description_however_it_was_typed(string description, string? expected) =>
        Assert.Equal(expected, PaymentCodes.Find(description, "EDU", BillingAlphabet));

    [Theory]
    [InlineData("66.000,00", 66000.00)]
    [InlineData("                   801,74    ", 801.74)]
    [InlineData("342.393,55", 342393.55)]
    [InlineData("1.234", 1234)]
    [InlineData("1234.56", 1234.56)]
    [InlineData("1,234.56", 1234.56)]
    [InlineData("200", 200)]
    [InlineData("+200,5 TL", 200.5)]
    [InlineData("-16,76", -16.76)]
    public void Amounts_are_read_in_turkish_and_plain_forms(string text, double expected) =>
        Assert.Equal((decimal)expected, StatementTable.ParseAmount(text));

    [Fact]
    public void What_is_not_an_amount_or_a_date_is_null()
    {
        Assert.Null(StatementTable.ParseAmount("A"));
        Assert.Null(StatementTable.ParseAmount(""));
        Assert.Null(StatementTable.ParseDate("Sorgu"));
        Assert.Null(StatementTable.ParseDate("32.13.2026"));
    }

    [Theory]
    [InlineData("08.09.2026  ", "2026-09-07T21:00:00Z")]
    [InlineData("08/09/2026 10:46", "2026-09-08T07:46:00Z")]
    [InlineData("2026-09-08", "2026-09-07T21:00:00Z")]
    [InlineData("46273", "2026-09-07T21:00:00Z")]
    public void Dates_are_turkey_time(string text, string expectedUtc) =>
        Assert.Equal(DateTime.Parse(expectedUtc).ToUniversalTime(), StatementTable.ParseDate(text));

    [Fact]
    public void The_halkbank_layout_is_recognised_and_only_money_coming_in_is_read()
    {
        var content = HalkbankSample.File(HalkbankSample.Iban,
            ("08.09.2026", "2026-09-08-10.46.56.075171", "200,00", "A", "HAVALE - TEST KİŞİ TARAFINDAN GÖNDERİLEN,EDU-7K4Q2M,TR33******"),
            ("08.09.2026", "2026-09-08-12.18.42.776000", "801,74", "B", "VERGİ TAHSİLATI"),
            ("09.09.2026", "2026-09-09-09.00.00.000001", "1.250,50", "A", "GELEN FAST - ÖRNEK ŞİRKET"));
        var rows = StatementTable.ReadCsv(StatementTable.DecodeText(content));

        var mapping = StatementTable.SuggestMapping(rows);
        // Empty rows are dropped when the file is read, so the header is the seventh row that has something in it.
        Assert.Equal(new StatementMapping(6, 0, 5, 2, null, 1, 3, "A"), mapping);
        Assert.Equal(HalkbankSample.Iban, StatementTable.StatementIban(rows, mapping!.HeaderRow));

        var lines = StatementTable.ReadLines(rows, mapping);
        Assert.Equal([200.00m, 1250.50m], lines.Select(line => line.Amount));
        Assert.Equal("2026-09-08-10.46.56.075171", lines[0].Reference);
        Assert.Contains("GÖNDERİLEN", lines[0].Description);
        Assert.Contains("ÖRNEK ŞİRKET", lines[1].Description);
    }

    [Fact]
    public void A_plain_csv_with_signed_amounts_and_commas_is_read_too()
    {
        var rows = StatementTable.ReadCsv("Tarih,Açıklama,Tutar\n15.11.2026,\"Ödeme, EDU-7K4Q2M\",\"200,00\"\n15.11.2026,Masraf,\"-5,00\"\n");
        var mapping = StatementTable.SuggestMapping(rows);
        Assert.Equal(new StatementMapping(0, 0, 1, 2, null, null), mapping);
        var line = Assert.Single(StatementTable.ReadLines(rows, mapping!));
        Assert.Equal(("Ödeme, EDU-7K4Q2M", 200m), (line.Description, line.Amount));
        Assert.Null(StatementTable.StatementIban(rows, 0));
    }
}
