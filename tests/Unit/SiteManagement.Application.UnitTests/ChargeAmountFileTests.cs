using FluentAssertions;
using SiteManagement.Domain;
using SiteManagement.Infrastructure.Imports;
using SiteManagement.Infrastructure.Notifications;
using Xunit;

namespace SiteManagement.Application.UnitTests;

/// <summary>14.12.2026: per-unit amounts from a heat cost company's list or from a plain "Daire / Tutar" sheet.</summary>
public sealed class ChargeAmountFileTests
{
    private static readonly Block G = new() { Id = Guid.NewGuid(), Name = "G Blok" };
    private static readonly Block H = new() { Id = Guid.NewGuid(), Name = "H Blok" };

    private static Unit U(Block b, string number, UnitType type = UnitType.Residential) =>
        new() { Id = Guid.NewGuid(), BlockId = b.Id, Block = b, UnitNumber = number, UnitType = type, IsActive = true };

    private static readonly Unit G0 = U(G, "G-0", UnitType.CommonArea), G1 = U(G, "G-1"), G2 = U(G, "G-2"), H1 = U(H, "H-1"), H2 = U(H, "H-2");
    private static readonly Unit[] Units = [G0, G1, G2, H1, H2];

    private static IReadOnlyList<string> Row(params object?[] cells) => cells.Select(c => c?.ToString() ?? "").ToList();

    /// <summary>The layout of a heat cost list ("askı listesi"): a title, period facts, then one row per flat and the totals.</summary>
    private static IReadOnlyList<IReadOnlyList<string>> HeatList() =>
    [
        Row(null, null, null, null, null, null, null, null, "ÖRNEK SİTESİ\nG-H BLOK\nEKİM 2026 DÖNEMİ\nBİNA ASKI LİSTESİ"),
        Row(),
        Row("DÖNEM BİLGİLERİ", null, null, null, null, null, null, "BİNA ISITMA TÜKETİM BİLGİLERİ"),
        Row("Son Ödeme Tarihi", null, "46342", null, null, null, null, "Tüketim Tutarı", null, null, null, "66.150,01 TL"),
        Row("Doğalgaz Faturası", null, "94.500,00 TL"),
        Row("Soğuk Su Faturası", null, "0,00 TL"),
        Row(),
        Row("BAĞIMSIZ\nNO", "AD SOYAD", null, "BLOK", null, "DAİRE\nALANI\n(m2)", "ISITMA\nTÜKETİMİ\n(kWh)", null, null, "ISITMA\nGİDERİ\n(%70)\n(TL)",
            "15 DERECE\nFARK TUTARI\n(TL)", null, "ORTA ALAN GİDERİ\n(%30)\n(TL)", "PROGRAM\nLİSANS\nBEDELİ \n(TL)", null, null, "TOPLAM\nTUTAR\n(TL)"),
        Row("1", "DAİRE 1", null, "G", null, "128", "1624.61", null, null, "3371.98", "0", null, "866.89", "40", null, null, "4278.87"),
        Row("2", "DAİRE 2", null, "G", null, "128", "609.2", null, null, "1264.43", "0", null, "866.89", "40", null, null, "2171.32"),
        Row("17", "GÖREVLİ DAİRESİ", null, "G", null, "90", "413", null, null, "0", "857.21", null, "609.53", "40", null, null, "1506.74"),
        Row("1", "DAİRE 1", null, "H", null, "128", "1696.72", null, null, "3521.65", "0", null, "866.89", "40", null, null, "4428.54"),
        Row(),
        Row(null, null, null, null, null, null, "4343.53", null, null, "8157.06", "857.21", null, "3210.2", "160", null, null, "12385.47"),
        Row(),
        Row("*** Yönetmeliğe göre oluşturulmuştur.")
    ];

    [Fact]
    public void A_heat_cost_list_gives_each_flat_its_total_with_the_parts_as_a_note()
    {
        var result = ChargeAmountFile.Read(HeatList(), Units, []);

        result.Period.Should().Be("2026-10");
        result.DueDate.Should().Be(new DateOnly(2026, 11, 16));
        result.BillMinorUnits.Should().Be(94_500_00);
        result.Rows.Should().HaveCount(4);
        result.Rows.Select(r => r.UnitId).Should().Equal(G1.Id, G2.Id, G0.Id, H1.Id);   // the caretaker's flat by its label
        result.Rows[1].AmountMinorUnits.Should().Be(2_171_32);
        result.TotalMinorUnits.Should().Be(12_385_47);
        result.FileTotalMinorUnits.Should().Be(12_385_47);
        result.Rows[0].Note.Should().Contain("ISITMA TÜKETİMİ (kWh) 1.624,61").And.Contain("ISITMA GİDERİ (%70) 3.371,98")
            .And.Contain("ORTA ALAN GİDERİ (%30) 866,89").And.Contain("PROGRAM LİSANS BEDELİ 40,00");
        result.Warnings.Should().ContainSingle(w => w.Contains("Dosyada olmayan 1 daire") && w.Contains("H-2"));
    }

    [Fact]
    public void A_marked_caretaker_flat_wins_and_an_unknown_or_repeated_flat_is_left_for_the_manager()
    {
        var keeper = U(G, "G-0");   // a flat, not a common area, marked as the caretaker's by an exemption
        ChargeAmountFile.Read(HeatList(), [keeper, G1, G2, H1, H2], [keeper.Id]).Rows.Single(r => r.Label.Contains("GÖREVLİ")).UnitId.Should().Be(keeper.Id);

        var table = HeatList().ToList();
        table[11] = Row("9", "DAİRE 9", null, "H", null, "128", "1", null, null, "1", "0", null, "1", "40", null, null, "4428.54");
        table.Insert(12, Row("1", "DAİRE 1", null, "G", null, "128", "1", null, null, "1", "0", null, "1", "40", null, null, "10"));
        var result = ChargeAmountFile.Read(table, Units, []);

        result.Rows.Single(r => r.Label == "H-9").UnitId.Should().BeNull();
        result.Rows.Where(r => r.Label == "G-1").Select(r => r.UnitId).Should().Equal(G1.Id, null);
        result.Warnings.Should().Contain(w => w.Contains("H-9") && w.Contains("eşleşen daire bulunamadı"));
        result.Warnings.Should().Contain(w => w.Contains("aynı"));
        result.Warnings.Should().Contain(w => w.Contains("Satırların toplamı"));
    }

    [Fact]
    public void A_plain_sheet_with_a_unit_and_an_amount_column_is_enough()
    {
        IReadOnlyList<IReadOnlyList<string>> table =
        [
            Row("Daire", "Tutar", "Açıklama"),
            Row("G-1", "1.250,50 TL", "Su sayacı 12 m³"),
            Row("H-2", "980", null)
        ];
        var result = ChargeAmountFile.Read(table, Units, []);
        result.Rows.Select(r => (r.UnitId, r.AmountMinorUnits, r.Note)).Should().Equal((G1.Id, 1_250_50L, "Su sayacı 12 m³"), (H2.Id, 980_00L, null));
        result.Period.Should().BeNull();
    }

    [Theory]
    [InlineData("4278.87", 427887L)]
    [InlineData("4.278,87 TL", 427887L)]
    [InlineData("94.500,00 TL", 9450000L)]
    [InlineData("1,250.5", 125050L)]
    [InlineData("abc", null)]
    public void Amounts_are_read_in_both_notations(string text, long? expected) => ChargeAmountFile.Money(text).Should().Be(expected);

    [Fact]
    public void An_SMS_keeps_its_link_whole_and_addresses_are_masked()
    {
        var link = "https://onalsitetakip.com/o/abcdefghjkmn";
        var text = NotificationOperations.SmsTextWithLink("Çok Uzun Adlı Bir Site", "Ödemeniz 7 gün gecikti", new string('x', 300), link);
        text.Length.Should().BeLessThanOrEqualTo(SmsKinds.MaxLength);
        text.Should().EndWith(" " + link);
        NotificationOperations.MaskPhone("5321112233").Should().Be("0532 *** ** 33");
        NotificationOperations.MaskEmail("ayse@ornek.com").Should().Be("a***@ornek.com");
    }
}
