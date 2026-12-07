using System.Globalization;
using System.Text;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;
using SiteManagement.Application;
using SiteManagement.Infrastructure.Reports;

namespace SiteManagement.Infrastructure.Imports;

/// <summary>
/// 07.12.2026: the unit-and-resident list as an Excel file (.xlsx, first sheet) or a CSV, and the downloadable template with
/// example rows. Site managers fill the template in Excel; CSV stays for those who already have one.
/// </summary>
public static class UnitImportFile
{
    public const string XlsxContentType = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";
    public const string TemplateFileName = "site-takip-daire-sakin-sablonu.xlsx";

    public static (IReadOnlyList<BulkUnitImportRow> Rows, IReadOnlyList<string> Errors) Parse(byte[] content)
    {
        if (content.Length == 0) return ([], ["Dosya boş."]);
        IReadOnlyList<IReadOnlyList<string>> table;
        try
        {
            table = IsZip(content) ? ReadXlsx(content) : UnitCsvImportParser.Split(DecodeText(content));
        }
        catch (Exception ex) when (ex is InvalidDataException or OpenXmlPackageException or IOException or FormatException)
        {
            return ([], ["Dosya okunamadı. Excel (.xlsx) şablonunu kullanın; eski Excel (.xls) dosyasını Excel'de .xlsx olarak kaydedin."]);
        }
        return UnitImportTable.Parse(table);
    }

    /// <summary>An .xlsx is a zip file ("PK"); an old .xls is not and is refused with a hint.</summary>
    private static bool IsZip(byte[] b) => b.Length > 3 && b[0] == 0x50 && b[1] == 0x4B;

    public static bool IsOldExcel(byte[] b) => b.Length > 7 && b[0] == 0xD0 && b[1] == 0xCF && b[2] == 0x11 && b[3] == 0xE0;

    private static string DecodeText(byte[] content)
    {
        try { return new UTF8Encoding(false, true).GetString(content).TrimStart('﻿'); }
        catch (DecoderFallbackException)
        {
            // Excel's "CSV" on a Turkish Windows is Windows-1254.
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
            return Encoding.GetEncoding(1254).GetString(content);
        }
    }

    /// <summary>The first sheet's cells as text; a number cell as written by Excel (invariant), gaps kept by column letter.</summary>
    public static IReadOnlyList<IReadOnlyList<string>> ReadXlsx(byte[] content)
    {
        using var stream = new MemoryStream(content);
        using var doc = SpreadsheetDocument.Open(stream, false);
        var workbook = doc.WorkbookPart ?? throw new InvalidDataException("No workbook.");
        var first = workbook.Workbook.Sheets?.Elements<Sheet>().FirstOrDefault() ?? throw new InvalidDataException("No sheet.");
        var part = (WorksheetPart)workbook.GetPartById(first.Id!.Value!);
        var shared = workbook.SharedStringTablePart?.SharedStringTable?.Elements<SharedStringItem>().Select(i => i.InnerText).ToList() ?? [];
        var rows = new List<IReadOnlyList<string>>();
        var data = part.Worksheet.GetFirstChild<SheetData>();
        if (data is null) return rows;
        uint expected = 1;
        foreach (var row in data.Elements<Row>())
        {
            var index = row.RowIndex?.Value ?? expected;
            while (expected < index && rows.Count < 5000) { rows.Add([]); expected++; }
            var cells = new List<string>();
            foreach (var cell in row.Elements<Cell>())
            {
                var col = ColumnIndex(cell.CellReference?.Value) ?? cells.Count;
                while (cells.Count < col) cells.Add("");
                cells.Add(CellText(cell, shared));
            }
            rows.Add(cells);
            expected = index + 1;
            if (rows.Count >= 5000) break;
        }
        return rows;
    }

    private static string CellText(Cell cell, List<string> shared)
    {
        var raw = cell.CellValue?.Text ?? "";
        if (cell.DataType?.Value == CellValues.SharedString)
            return int.TryParse(raw, out var i) && i >= 0 && i < shared.Count ? shared[i] : "";
        if (cell.DataType?.Value == CellValues.InlineString) return cell.InlineString?.InnerText ?? "";
        if (cell.DataType?.Value == CellValues.Boolean) return raw == "1" ? "1" : "0";
        // A number: "120", "0.05" or "1.2E-2"; written back without the scientific form.
        return double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out var d)
            ? ((decimal)d).ToString(CultureInfo.InvariantCulture) : raw;
    }

    /// <summary>"C7" → 2.</summary>
    private static int? ColumnIndex(string? reference)
    {
        if (string.IsNullOrEmpty(reference)) return null;
        var n = 0;
        foreach (var ch in reference)
        {
            if (!char.IsLetter(ch)) break;
            n = n * 26 + (char.ToUpperInvariant(ch) - 'A' + 1);
        }
        return n == 0 ? null : n - 1;
    }

    /// <summary>
    /// 07.12.2026: the site's units and current residents in the template's columns, so the list can be edited in Excel and
    /// loaded again (units that exist are skipped, new rows are added).
    /// </summary>
    public static async Task<byte[]> ExportAsync(SiteManagement.Infrastructure.SiteManagementDbContext db, Guid propertyId, CancellationToken ct)
    {
        var site = await Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions.FirstAsync(
            db.Properties.Where(p => p.Id == propertyId).Select(p => p.Name), ct);
        var units = await Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions.ToListAsync(
            db.Units.Where(u => u.PropertyId == propertyId && u.IsActive)
                .Select(u => new { Block = u.Block!.Name, u.UnitNumber, u.FloorNumber, u.AreaSquareMeters, u.LandShareRatio, u.Id }), ct);
        var occupants = await Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions.ToListAsync(
            db.UnitOccupancies.Where(o => o.PropertyId == propertyId && o.IsActive)
                .Select(o => new { o.UnitId, o.Role, o.FullName, o.PhoneNumber, o.StartDate }), ct);
        string? Pick(Guid unit, SiteManagement.Domain.OccupancyRole role, bool phone)
        {
            var o = occupants.Where(x => x.UnitId == unit && x.Role == role).OrderByDescending(x => x.StartDate).FirstOrDefault();
            return o is null ? null : phone ? o.PhoneNumber : o.FullName;
        }
        var ordered = units.OrderBy(u => u.Block, NaturalComparer.Instance).ThenBy(u => u.UnitNumber, NaturalComparer.Instance);
        // 07.12.2026: an area or land share never entered stays empty instead of 0.00 / 0.000000.
        static object? Optional(decimal value) => value == 0 ? null : value / 1.0000000000000000000000000000m;
        return XlsxWriter.Write([
            new XlsxSheet("Daireler", $"{site} — daire ve sakin listesi ({TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, TimeZoneInfo.FindSystemTimeZoneById("Europe/Istanbul")):dd.MM.yyyy})", UnitImportTable.TemplateHeaders,
                ordered.Select(u => (IReadOnlyList<object?>)[u.Block, u.UnitNumber, u.FloorNumber, Optional(u.AreaSquareMeters), Optional(u.LandShareRatio),
                    Pick(u.Id, SiteManagement.Domain.OccupancyRole.Owner, false), Pick(u.Id, SiteManagement.Domain.OccupancyRole.Owner, true),
                    Pick(u.Id, SiteManagement.Domain.OccupancyRole.Tenant, false), Pick(u.Id, SiteManagement.Domain.OccupancyRole.Tenant, true)]).ToList())
        ]);
    }

    /// <summary>The template: the columns, three example rows to replace, and a sheet that explains each column.</summary>
    public static byte[] Template() => XlsxWriter.Write([
        new XlsxSheet("Daireler", "OnAl Site Takip — daire ve sakin listesi (örnek satırları silip kendi bilgilerinizi yazın)",
            UnitImportTable.TemplateHeaders,
            [
                ["A Blok", "1", 1, 120m, 0.05m, "Ahmet Yılmaz", "0532 111 22 33", "", ""],
                ["A Blok", "2", 1, 95m, 0.04m, "Ayşe Demir", "0533 444 55 66", "Mehmet Kaya", "0535 777 88 99"],
                ["B Blok", "1", 2, 110m, 0.045m, "Fatma Şahin", "", "", ""]
            ]),
        new XlsxSheet("Açıklama", "Sütunlar", ["Sütun", "Zorunlu mu?", "Açıklama"],
            [
                ["Blok", "Hayır", "Boşsa \"Ana Bina\" sayılır. Tek binalı apartmanlarda boş bırakabilirsiniz."],
                ["Daire No", "Evet", "Daire ya da bağımsız bölüm numarası (1, 2, 12A…)."],
                ["Kat", "Hayır", "Sayı; bodrum için -1. Boşsa 1."],
                ["Metrekare", "Hayır", "Aidat m²'ye göre dağıtılacaksa doldurun."],
                ["Arsa payı", "Hayır", "Ondalık sayı, örn. 0,05. Aidat arsa payına göre dağıtılacaksa doldurun."],
                ["Malik adı / telefonu", "Hayır", "Kat maliki. Telefonu 05xx xxx xx xx biçiminde yazın."],
                ["Kiracı adı / telefonu", "Hayır", "Dairede kiracı varsa. Kiracı varsa aidat kiracıya, yoksa maliğe yazılır."],
                ["", "", "Aynı blok ve daire numarası sistemde zaten varsa o satır atlanır; iki kez aktarmak çift kayıt oluşturmaz."]
            ])
    ]);
}
