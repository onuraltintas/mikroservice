using System.Text;
using CourseManagement.API;
using FluentAssertions;

namespace CourseManagement.IntegrationTests;

// Reports and statements as PDF files (15.12.2026): validation, rendering and the file name, without a database.
public sealed class PdfDocumentEndpointsTests
{
    private static PdfDocumentRequest Report(int rows, int columns = 3) => new(
        "Öğrenci listesi", "Etkin ve arşivdeki öğrenciler.", null,
        [new PdfDocumentSection(null, null,
            Enumerable.Range(1, columns).Select(index => (string?)$"Sütun {index}").ToList(),
            Enumerable.Range(1, rows).Select(row => (IReadOnlyList<string?>)Enumerable.Range(1, columns)
                .Select(column => (string?)$"Şükrü Çağlar {row}-{column}").ToList()).ToList())]);

    [Fact]
    public void Renders_a_pdf_with_turkish_text_and_many_pages()
    {
        var request = Report(400);
        PdfDocumentEndpoints.Validate(request).Should().BeNull();

        var bytes = PdfDocumentEndpoints.Render("TEST Kurs Merkezi", request, new DateTimeOffset(2026, 12, 15, 12, 0, 0, TimeSpan.FromHours(3)));

        Encoding.ASCII.GetString(bytes, 0, 5).Should().Be("%PDF-");
        bytes.Length.Should().BeGreaterThan(5_000);
    }

    [Fact]
    public void Renders_sections_with_a_summary_and_an_empty_table()
    {
        var request = new PdfDocumentRequest("Öğrenci ekstresi", null, null,
        [
            new PdfDocumentSection("Özet", [new PdfSummaryItem("Net bakiye", "1.250,00 TL")], null, null),
            new PdfDocumentSection("Tahsilat hareketleri", null, ["İşlem", "Tutar"], [])
        ]);
        PdfDocumentEndpoints.Validate(request).Should().BeNull();
        Encoding.ASCII.GetString(PdfDocumentEndpoints.Render("TEST", request, DateTimeOffset.UtcNow), 0, 5).Should().Be("%PDF-");
    }

    [Fact]
    public void Refuses_documents_that_are_too_large_or_malformed()
    {
        PdfDocumentEndpoints.Validate(Report(PdfDocumentEndpoints.MaxRows + 1)).Should().Be("Pdf.TooManyRows");
        PdfDocumentEndpoints.Validate(Report(1, PdfDocumentEndpoints.MaxColumns + 1)).Should().Be("Pdf.TooManyColumns");
        PdfDocumentEndpoints.Validate(new PdfDocumentRequest(" ", null, null, Report(1).Sections)).Should().Be("Pdf.InvalidDocument");
        PdfDocumentEndpoints.Validate(new PdfDocumentRequest("Rapor", null, null, [])).Should().Be("Pdf.InvalidDocument");
        PdfDocumentEndpoints.Validate(new PdfDocumentRequest("Rapor", null, null,
            [new PdfDocumentSection(null, null, ["Tek"], [["bir", "iki"]])])).Should().Be("Pdf.InvalidDocument");
    }

    [Theory]
    [InlineData(null, "Öğrenci listesi", "ogrenci-listesi-2026-12-15.pdf")]
    [InlineData("Borç ve paket durumu.pdf", "x", "borc-ve-paket-durumu.pdf")]
    [InlineData("../../etc/passwd", "x", "etc-passwd.pdf")]
    [InlineData("???", "x", "belge.pdf")]
    public void File_names_are_plain_ascii(string? requested, string title, string expected) =>
        PdfDocumentEndpoints.SafeFileName(requested, title, new DateTimeOffset(2026, 12, 15, 12, 0, 0, TimeSpan.FromHours(3)))
            .Should().Be(expected);
}
