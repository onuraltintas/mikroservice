using FluentAssertions;
using SiteManagement.Application;
using Xunit;

namespace SiteManagement.Application.UnitTests;

/// <summary>07.12.2026: the unit-and-resident list from Excel: columns by name, the template's title row, Excel's number cells.</summary>
public sealed class UnitImportTableTests
{
    private static IReadOnlyList<IReadOnlyList<string>> T(params string[][] rows) => rows;

    [Fact]
    public void Reads_the_template_with_its_title_row_and_columns_in_any_order()
    {
        var (rows, errors) = UnitImportTable.Parse(T(
            ["OnAl Site Takip — daire ve sakin listesi"],
            [],
            ["Daire No", "Blok", "Kiracı adı", "Kiracı telefonu", "Malik adı", "Malik telefonu", "Kat", "Metrekare", "Arsa payı"],
            ["2", "A Blok", "Mehmet Kaya", "5357778899", "Ayşe Demir", "0533 444 55 66", "1", "95", "0.04"],
            ["", "", "", "", "", "", "", "", ""],
            ["1", "", "", "", "Ali Veli", "", "-1", "1.250,5", ""]));

        errors.Should().BeEmpty();
        rows.Should().HaveCount(2);
        rows[0].Should().BeEquivalentTo(new BulkUnitImportRow("A Blok", "2", 1, 95m, 0.04m, "Ayşe Demir", "0533 444 55 66", "Mehmet Kaya", "05357778899"));
        rows[1].BlockName.Should().Be("Ana Bina");
        rows[1].FloorNumber.Should().Be(-1);
        rows[1].AreaSquareMeters.Should().Be(1250.5m);
        rows[1].TenantFullName.Should().BeNull();
    }

    [Fact]
    public void Without_a_header_the_old_column_order_is_used()
    {
        var (rows, errors) = UnitImportTable.Parse(T(["A Blok", "1", "1", "120", "0,05", "Ahmet Yılmaz", "05321112233"]));
        errors.Should().BeEmpty();
        rows.Single().OwnerFullName.Should().Be("Ahmet Yılmaz");
        rows.Single().LandShareRatio.Should().Be(0.05m);
    }

    [Fact]
    public void A_row_without_a_unit_number_or_with_too_long_values_is_reported_by_its_line()
    {
        var (rows, errors) = UnitImportTable.Parse(T(
            ["Blok", "Daire No", "Malik adı"],
            ["A", "", "X"],
            ["A", new string('9', 33), "X"],
            ["A", "3", new string('a', 161)],
            ["A", "4", "Doğru"]));
        rows.Should().ContainSingle(r => r.UnitNumber == "4");
        errors.Should().HaveCount(3);
        errors[0].Should().StartWith("Satır 2:");
    }

    [Fact]
    public void An_empty_list_says_so()
    {
        var (rows, errors) = UnitImportTable.Parse(T(["Blok", "Daire No"]));
        rows.Should().BeEmpty();
        errors.Should().ContainSingle().Which.Should().Contain("bulunamadı");
    }

    [Theory]
    [InlineData("5321112233", "05321112233")]
    [InlineData("5321112233.0", "05321112233")]
    [InlineData("0532 111 22 33", "0532 111 22 33")]
    [InlineData("+90 532 111 22 33", "+90 532 111 22 33")]
    public void Excel_number_phones_get_their_leading_zero_back(string raw, string expected) =>
        UnitImportTable.Phone(raw).Should().Be(expected);

    [Fact]
    public void A_pasted_tab_separated_table_from_Excel_is_read_too()
    {
        var (rows, errors) = UnitCsvImportParser.Parse("Blok\tDaire No\tMalik adı\nA Blok\t1\tAhmet\n");
        errors.Should().BeEmpty();
        rows.Single().OwnerFullName.Should().Be("Ahmet");
    }
}
