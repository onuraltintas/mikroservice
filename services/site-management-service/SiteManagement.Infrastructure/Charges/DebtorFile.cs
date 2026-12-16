using System.Globalization;
using System.IO.Compression;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;
using SiteManagement.Application.Charges;

namespace SiteManagement.Infrastructure.Charges;

/// <summary>16.12.2026: one person's open debts as an Excel file to hand to them, and all of them in a zip.</summary>
public static class DebtorFile
{
    private const uint Title = 1, Label = 2, Value = 3, TotalLabel = 4, TotalMoney = 5, SubMoney = 6, Head = 7, HeadRight = 8, Cell = 9, DateCell = 10, MoneyCell = 11, FootLabel = 12, FootMoney = 13;
    private const int Columns = 8;

    public static byte[] Write(string site, DebtorStatement debtor, DateOnly today)
    {
        using var stream = new MemoryStream();
        using (var doc = SpreadsheetDocument.Create(stream, SpreadsheetDocumentType.Workbook))
        {
            var workbook = doc.AddWorkbookPart();
            workbook.Workbook = new Workbook();
            workbook.AddNewPart<WorkbookStylesPart>().Stylesheet = Stylesheet();
            var part = workbook.AddNewPart<WorksheetPart>();
            var data = new SheetData();
            var merges = new MergeCells();
            uint row = 0;

            void Add(double? height, params (int Column, object? Value, uint Style)[] cells)
            {
                var r = new Row { RowIndex = ++row };
                if (height is { } h) { r.Height = h; r.CustomHeight = true; }
                foreach (var (column, value, style) in cells) r.Append(CellOf($"{(char)('A' + column)}{row}", value, style));
                data.Append(r);
            }
            void Merge(int from, int to) => merges.Append(new MergeCell { Reference = $"{(char)('A' + from)}{row}:{(char)('A' + to)}{row}" });
            // Label over A:B, value over C:E.
            void Info(string label, object? value, uint labelStyle, uint valueStyle, double? height = null)
            {
                Add(height, (0, label, labelStyle), (1, null, labelStyle), (2, value, valueStyle), (3, null, valueStyle), (4, null, valueStyle));
                Merge(0, 1);
                Merge(2, 4);
            }

            Add(26, (0, $"{site} — Borç dökümü", Title));
            Merge(0, Columns - 1);
            Info("Adı soyadı", debtor.Name, Label, Value);
            Info("Daire", string.Join(", ", debtor.Units), Label, Value);
            Info("Belge tarihi", today.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture), Label, Value);
            Add(6);
            Info("TOPLAM BORÇ", debtor.OpenMinorUnits, TotalLabel, TotalMoney, 30);
            if (debtor.CreditMinorUnits > 0)
            {
                Info("Avans (fazla ödeme)", debtor.CreditMinorUnits, Label, SubMoney, 20);
                var net = debtor.OpenMinorUnits - debtor.CreditMinorUnits;
                Info(net >= 0 ? "NET ÖDENECEK" : "KALAN AVANS", Math.Abs(net), TotalLabel, TotalMoney, 30);
            }
            Add(10);
            Add(22, (0, "Borç tarihi", Head), (1, "Daire", Head), (2, "Borç türü", Head), (3, "Açıklama", Head), (4, "Son ödeme tarihi", Head),
                (5, "Borç tutarı", HeadRight), (6, "Ödenen", HeadRight), (7, "Kalan borç", HeadRight));
            var header = row;
            foreach (var l in debtor.Lines)
                Add(null, (0, l.EntryDate, DateCell), (1, l.Unit, Cell), (2, l.ChargeType, Cell), (3, l.Description, Cell), (4, l.DueDate, DateCell),
                    (5, l.AmountMinorUnits, MoneyCell), (6, l.PaidMinorUnits, MoneyCell), (7, l.RemainingMinorUnits, MoneyCell));
            Add(22, (0, "TOPLAM", FootLabel), (1, null, FootLabel), (2, null, FootLabel), (3, null, FootLabel), (4, null, FootLabel),
                (5, debtor.Lines.Sum(l => l.AmountMinorUnits), FootMoney), (6, debtor.Lines.Sum(l => l.PaidMinorUnits), FootMoney), (7, debtor.OpenMinorUnits, FootMoney));

            double Width(IEnumerable<string> texts, double min, double max) => Math.Clamp(texts.Max(t => t.Length) + 3, min, max);
            double[] widths = [13, Width(debtor.Lines.Select(l => l.Unit), 12, 24), Width(debtor.Lines.Select(l => l.ChargeType), 16, 30),
                Width(debtor.Lines.Select(l => l.Description), 26, 60), 18, 17, 17, 17];
            part.Worksheet = new Worksheet(
                new SheetProperties(new PageSetupProperties { FitToPage = true }),
                new SheetViews(new SheetView { ShowGridLines = false, WorkbookViewId = 0 }),
                new Columns(widths.Select((w, i) => new Column { Min = (uint)i + 1, Max = (uint)i + 1, Width = w, CustomWidth = true })),
                data, merges,
                new PageMargins { Left = 0.4, Right = 0.4, Top = 0.5, Bottom = 0.5, Header = 0.3, Footer = 0.3 },
                new PageSetup { PaperSize = 9, Orientation = OrientationValues.Landscape, FitToWidth = 1, FitToHeight = 0 });
            workbook.Workbook.Append(new BookViews(new WorkbookView()));
            workbook.Workbook.Append(new Sheets(new Sheet { Id = workbook.GetIdOfPart(part), SheetId = 1, Name = "Borç dökümü" }));
            // The table's header repeats on every printed page.
            workbook.Workbook.Append(new DefinedNames(new DefinedName($"'Borç dökümü'!${header}:${header}") { Name = "_xlnm.Print_Titles", LocalSheetId = 0 }));
            workbook.Workbook.Save();
        }
        return stream.ToArray();
    }

    public static byte[] Zip(string site, IReadOnlyList<DebtorStatement> debtors, DateOnly today)
    {
        using var stream = new MemoryStream();
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
            foreach (var debtor in debtors)
            {
                using var entry = zip.CreateEntry(debtor.FileName, CompressionLevel.Fastest).Open();
                entry.Write(Write(site, debtor, today));
            }
        return stream.ToArray();
    }

    /// <summary>The file carries the person's name; when two people share a name both also get their flat.</summary>
    public static IReadOnlyList<DebtorStatement> NameFiles(IReadOnlyList<DebtorStatement> debtors)
    {
        // "DEMİR" and "Demir" are the same name in Turkish, which an ordinal comparison does not see.
        static string Fold(string name) => Clean(name).ToUpper(CultureInfo.GetCultureInfo("tr-TR"));
        var shared = debtors.GroupBy(d => Fold(d.Name)).Where(g => g.Count() > 1).Select(g => g.Key).ToHashSet();
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        return debtors.Select(d =>
        {
            var name = Clean(d.Name);
            if (shared.Contains(Fold(d.Name))) name = $"{name} ({Clean(d.Units[0].Replace(" / ", "-"))})";
            var unique = name;
            for (var i = 2; !used.Add(unique); i++) unique = $"{name} {i}";
            return d with { FileName = unique + ".xlsx" };
        }).ToList();
    }

    /// <summary>Characters Windows refuses in a file name are dropped.</summary>
    private static string Clean(string name)
    {
        var text = new string(name.Select(c => char.IsControl(c) || "<>:\"/\\|?*".Contains(c) ? ' ' : c).ToArray());
        text = string.Join(' ', text.Split(' ', StringSplitOptions.RemoveEmptyEntries)).Trim('.', ' ');
        if (text.Length > 100) text = text[..100].TrimEnd('.', ' ');
        return text.Length == 0 ? "Borçlu" : text;
    }

    private static Cell CellOf(string reference, object? value, uint style) => value switch
    {
        null => new Cell { CellReference = reference, StyleIndex = style },
        long minor => new Cell { CellReference = reference, StyleIndex = style, DataType = CellValues.Number, CellValue = new CellValue((minor / 100m).ToString(CultureInfo.InvariantCulture)) },
        DateOnly date => new Cell { CellReference = reference, StyleIndex = style, DataType = CellValues.Number, CellValue = new CellValue(date.ToDateTime(TimeOnly.MinValue).ToOADate().ToString(CultureInfo.InvariantCulture)) },
        // An inline string is never read as a formula.
        _ => new Cell { CellReference = reference, StyleIndex = style, DataType = CellValues.InlineString, InlineString = new InlineString(new Text(Printable(value.ToString() ?? "")) { Space = SpaceProcessingModeValues.Preserve }) }
    };

    private static string Printable(string text) => new(text.Where(c => !char.IsControl(c)).ToArray());

    private static Stylesheet Stylesheet()
    {
        static Font F(double size, bool bold = false, string color = "FF1F2937")
        {
            var font = new Font();
            if (bold) font.Append(new Bold());
            font.Append(new FontSize { Val = size }, new Color { Rgb = color }, new FontName { Val = "Calibri" });
            return font;
        }
        static Fill Solid(string color) => new(new PatternFill(new ForegroundColor { Rgb = color }) { PatternType = PatternValues.Solid });
        static CellFormat X(uint font, uint fill = 0, uint border = 0, uint format = 0, HorizontalAlignmentValues? align = null, bool wrap = false) => new(
            new Alignment { Horizontal = align ?? HorizontalAlignmentValues.Left, Vertical = VerticalAlignmentValues.Center, WrapText = wrap })
        {
            FontId = font, FillId = fill, BorderId = border, NumberFormatId = format, ApplyFont = true, ApplyFill = true, ApplyBorder = true, ApplyNumberFormat = true, ApplyAlignment = true
        };
        var right = HorizontalAlignmentValues.Right;
        return new Stylesheet(
            new NumberingFormats(
                new NumberingFormat { NumberFormatId = 164, FormatCode = "#,##0.00\\ \"TL\"" },
                new NumberingFormat { NumberFormatId = 165, FormatCode = "dd\\.mm\\.yyyy" }) { Count = 2 },
            new Fonts(F(11), F(16, true, "FF0F766E"), F(11, false, "FF6B7280"), F(12, true), F(13, true, "FFB91C1C"), F(18, true, "FFB91C1C"), F(11, true, "FFFFFFFF"), F(13, true, "FF0F766E")) { Count = 8 },
            new Fills(new Fill(new PatternFill { PatternType = PatternValues.None }), new Fill(new PatternFill { PatternType = PatternValues.Gray125 }),
                Solid("FFFEE2E2"), Solid("FF0F766E"), Solid("FFF3F4F6")) { Count = 5 },
            new Borders(new Border(),
                new Border(new LeftBorder(), new RightBorder(), new TopBorder(), new BottomBorder(new Color { Rgb = "FFE5E7EB" }) { Style = BorderStyleValues.Thin }, new DiagonalBorder())) { Count = 2 },
            new CellStyleFormats(new CellFormat()) { Count = 1 },
            new CellFormats(
                new CellFormat(),
                X(1), X(2), X(3), X(4, 2), X(5, 2, 0, 164), X(7, 0, 0, 164),
                X(6, 3), X(6, 3, 0, 0, right), X(0, 0, 1, 0, null, true), X(0, 0, 1, 165), X(0, 0, 1, 164, right),
                X(3, 4), X(3, 4, 0, 164, right)) { Count = 14 });
    }
}
