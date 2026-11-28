using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;

namespace SiteManagement.Infrastructure.Reports;

/// <summary>A sheet: a title, a header row and rows. A cell is a string, a long (kuruş, written as TL) or a decimal/int.</summary>
public sealed record XlsxSheet(string Name, string Title, IReadOnlyList<string> Headers, IReadOnlyList<IReadOnlyList<object?>> Rows,
    IReadOnlyList<object?>? Totals = null);

/// <summary>Plan section 6: Excel exports. Money is a number cell with a TL format, so it can be summed in Excel.</summary>
public static class XlsxWriter
{
    private const uint Bold = 1, MoneyStyle = 2, BoldMoney = 3, TitleStyle = 4, NumberStyle = 5;

    public static byte[] Write(IReadOnlyList<XlsxSheet> sheets)
    {
        using var stream = new MemoryStream();
        using (var doc = SpreadsheetDocument.Create(stream, SpreadsheetDocumentType.Workbook))
        {
            var workbook = doc.AddWorkbookPart();
            workbook.Workbook = new Workbook();
            var styles = workbook.AddNewPart<WorkbookStylesPart>();
            styles.Stylesheet = Stylesheet();
            var sheetList = workbook.Workbook.AppendChild(new Sheets());
            uint id = 1;
            foreach (var sheet in sheets)
            {
                var part = workbook.AddNewPart<WorksheetPart>();
                var data = new SheetData();
                var columns = new Columns();
                for (var c = 0; c < sheet.Headers.Count; c++)
                {
                    var width = Math.Clamp(Math.Max(sheet.Headers[c].Length, sheet.Rows.Select(r => c < r.Count ? Text(r[c]).Length : 0).DefaultIfEmpty(0).Max()) + 3, 10, 60);
                    columns.Append(new Column { Min = (uint)c + 1, Max = (uint)c + 1, Width = width, CustomWidth = true });
                }
                data.Append(RowOf([sheet.Title], TitleStyle));
                data.Append(new Row());
                data.Append(RowOf(sheet.Headers.Cast<object?>().ToList(), Bold));
                foreach (var row in sheet.Rows) data.Append(RowOf(row, null));
                if (sheet.Totals is not null) data.Append(RowOf(sheet.Totals, Bold));
                part.Worksheet = new Worksheet(columns, data);
                sheetList.Append(new Sheet { Id = workbook.GetIdOfPart(part), SheetId = id++, Name = SafeName(sheet.Name) });
            }
            workbook.Workbook.Save();
        }
        return stream.ToArray();
    }

    private static string SafeName(string name)
    {
        var clean = new string(name.Where(ch => !"[]:*?/\\".Contains(ch)).ToArray());
        return clean.Length > 31 ? clean[..31] : clean;
    }

    private static string Text(object? value) => value switch
    {
        null => "",
        long l => (l / 100m).ToString("N2"),
        _ => value.ToString() ?? ""
    };

    private static Row RowOf(IReadOnlyList<object?> values, uint? style)
    {
        var row = new Row();
        foreach (var value in values)
        {
            Cell cell = value switch
            {
                long minor => new Cell { DataType = CellValues.Number, CellValue = new CellValue((minor / 100m).ToString(System.Globalization.CultureInfo.InvariantCulture)), StyleIndex = style == Bold ? BoldMoney : MoneyStyle },
                int or decimal or double => new Cell { DataType = CellValues.Number, CellValue = new CellValue(Convert.ToDecimal(value).ToString(System.Globalization.CultureInfo.InvariantCulture)), StyleIndex = style ?? NumberStyle },
                DateOnly date => InlineText(date.ToString("dd.MM.yyyy"), style),
                _ => InlineText(SafeText(value?.ToString() ?? ""), style)
            };
            row.Append(cell);
        }
        return row;
    }

    /// <summary>A text Excel would read as a formula gets a leading apostrophe.</summary>
    private static string SafeText(string text) => text.Length > 0 && "=+-@".Contains(text[0]) ? "'" + text : text;

    private static Cell InlineText(string text, uint? style) => new()
    {
        DataType = CellValues.InlineString,
        InlineString = new InlineString(new Text(text) { Space = SpaceProcessingModeValues.Preserve }),
        StyleIndex = style ?? 0
    };

    private static Stylesheet Stylesheet() => new(
        new NumberingFormats(new NumberingFormat { NumberFormatId = 164, FormatCode = "#,##0.00\\ \"TL\"" }) { Count = 1 },
        new Fonts(
            new Font(new FontSize { Val = 11 }, new FontName { Val = "Calibri" }),
            new Font(new Bold(), new FontSize { Val = 11 }, new FontName { Val = "Calibri" }),
            new Font(new Bold(), new FontSize { Val = 14 }, new Color { Rgb = "FF0F766E" }, new FontName { Val = "Calibri" })) { Count = 3 },
        new Fills(new Fill(new PatternFill { PatternType = PatternValues.None }), new Fill(new PatternFill { PatternType = PatternValues.Gray125 })) { Count = 2 },
        new Borders(new Border()) { Count = 1 },
        new CellFormats(
            new CellFormat(),
            new CellFormat { FontId = 1, ApplyFont = true },
            new CellFormat { NumberFormatId = 164, ApplyNumberFormat = true },
            new CellFormat { NumberFormatId = 164, FontId = 1, ApplyNumberFormat = true, ApplyFont = true },
            new CellFormat { FontId = 2, ApplyFont = true },
            new CellFormat { NumberFormatId = 4, ApplyNumberFormat = true }) { Count = 6 });
}
