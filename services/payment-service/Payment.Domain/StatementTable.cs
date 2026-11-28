using System.Globalization;
using System.Text;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;

namespace Payment.Domain;

/// <summary>A statement file that cannot be read; the message is for the person who uploaded it.</summary>
public sealed class StatementException(string message) : Exception(message);

/// <summary>
/// Which columns of the uploaded table hold what; zero-based. The header row itself is skipped. Some banks (Halkbank)
/// write every amount without a sign and say in another column whether the money came in ("A", alacak) or went out
/// ("B", borç): then <see cref="DirectionColumn"/> and <see cref="IncomingValue"/> tell the incoming lines apart.
/// </summary>
public sealed record StatementMapping(int HeaderRow, int DateColumn, int DescriptionColumn, int AmountColumn, int? SenderColumn, int? ReferenceColumn,
    int? DirectionColumn = null, string? IncomingValue = null);

public sealed record TableLine(DateTime BookedAt, decimal Amount, string Description, string? Sender, string? Reference);

/// <summary>
/// Statements read as a table with columns the uploader confirms (moved from Billing, 28.11.2026): a preview with guessed
/// columns, then the incoming lines. <see cref="StatementParser"/> is the automatic reader Site Takip uses.
/// </summary>
public static class StatementTable
{
    public const int MaxFileBytes = 5 * 1024 * 1024;
    public const int MaxRows = 5_000;
    public const int PreviewRows = 40;
    private static readonly CultureInfo Turkish = new("tr-TR");
    private static readonly TimeSpan TurkeyOffset = TimeSpan.FromHours(3);
    private static readonly string[] DateFormats =
    [
        "dd.MM.yyyy HH:mm:ss", "dd.MM.yyyy HH:mm", "dd.MM.yyyy", "d.M.yyyy", "dd/MM/yyyy HH:mm:ss", "dd/MM/yyyy HH:mm", "dd/MM/yyyy", "d/M/yyyy",
        "dd-MM-yyyy HH:mm:ss", "dd-MM-yyyy HH:mm", "dd-MM-yyyy", "yyyy-MM-dd HH:mm:ss", "yyyy-MM-dd HH:mm", "yyyy-MM-dd", "yyyy-MM-ddTHH:mm:ss"
    ];

    /// <summary>"1.234,56", "1,234.56", "1234.56", "200", "+200,00 TL". Null when it is not a number.</summary>
    public static decimal? ParseAmount(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var value = new string(text.Where(character => char.IsDigit(character) || character is ',' or '.' or '-' or '+').ToArray());
        if (value.Length == 0 || !value.Any(char.IsDigit)) return null;
        var negative = value.StartsWith('-') || value.EndsWith('-');
        value = value.Trim('-', '+');
        var lastComma = value.LastIndexOf(',');
        var lastDot = value.LastIndexOf('.');
        char? decimalSeparator;
        if (lastComma >= 0 && lastDot >= 0) decimalSeparator = lastComma > lastDot ? ',' : '.';
        // In a Turkish statement a single comma is the decimal comma: "200,5", "1234,56".
        else if (lastComma >= 0) decimalSeparator = value.Count(character => character == ',') == 1 ? ',' : null;
        // A single dot followed by exactly three digits is a thousands separator in Turkish statements: "1.234".
        else if (lastDot >= 0) decimalSeparator = value.Count(character => character == '.') == 1 && value.Length - lastDot - 1 != 3 ? '.' : null;
        else decimalSeparator = null;
        var digits = new StringBuilder();
        for (var index = 0; index < value.Length; index++)
        {
            var character = value[index];
            if (char.IsDigit(character)) digits.Append(character);
            else if (character == decimalSeparator && index == (decimalSeparator == ',' ? lastComma : lastDot)) digits.Append('.');
        }
        return decimal.TryParse(digits.ToString(), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var amount)
            ? Math.Round(negative ? -amount : amount, 2, MidpointRounding.AwayFromZero)
            : null;
    }

    /// <summary>A statement date in Turkey time, as UTC. Excel serial numbers are read too. Null when it is not a date.</summary>
    public static DateTime? ParseDate(string? text)
    {
        var value = text?.Trim();
        if (string.IsNullOrEmpty(value)) return null;
        DateTime local;
        if (DateTime.TryParseExact(value, DateFormats, Turkish, DateTimeStyles.None, out var parsed)) local = parsed;
        else if (double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var serial) && serial is > 20_000 and < 80_000) local = DateTime.FromOADate(serial);
        else return null;
        return DateTime.SpecifyKind(local - TurkeyOffset, DateTimeKind.Utc);
    }

    /// <summary>The header row and columns guessed from the usual Turkish column names; null when they are not found.</summary>
    public static StatementMapping? SuggestMapping(IReadOnlyList<IReadOnlyList<string>> rows)
    {
        for (var rowIndex = 0; rowIndex < Math.Min(rows.Count, PreviewRows); rowIndex++)
        {
            var cells = rows[rowIndex].Select(cell => cell.Trim().ToLower(Turkish)).ToArray();
            int Find(params string[] names) => Array.FindIndex(cells, cell => names.Any(name => cell.Contains(name, StringComparison.Ordinal)));
            int? Optional(params string[] names) => Find(names) is var index and >= 0 ? index : null;
            var date = Find("tarih");
            var description = Find("açıklama", "aciklama");
            // "Alacak" is the incoming column where a statement splits money in and out; otherwise the signed amount.
            var amount = Find("alacak") is var credit and >= 0 ? credit : Find("tutar", "miktar");
            if (date >= 0 && description >= 0 && amount >= 0)
            {
                // Halkbank: "B/A" holds A for money in and B for money out; "BİM REF" is the line's own reference.
                var direction = Array.FindIndex(cells, cell => cell is "b/a" or "borç/alacak" or "borc/alacak");
                return new StatementMapping(rowIndex, date, description, amount, Optional("gönderen", "gonderen", "karşı hesap", "karsi hesap"),
                    Optional("bim ref", "dekont", "referans", "fiş no", "fis no", "işlem no", "islem no"),
                    direction >= 0 ? direction : null, direction >= 0 ? "A" : null);
            }
        }
        return null;
    }

    /// <summary>The incoming lines of the table under the header row. Lines without a date or with no money coming in are skipped.</summary>
    public static IReadOnlyList<TableLine> ReadLines(IReadOnlyList<IReadOnlyList<string>> rows, StatementMapping mapping)
    {
        var lines = new List<TableLine>();
        for (var rowIndex = mapping.HeaderRow + 1; rowIndex < rows.Count; rowIndex++)
        {
            var row = rows[rowIndex];
            string? Cell(int? column) => column is { } index && index >= 0 && index < row.Count ? row[index].Trim() : null;
            var date = ParseDate(Cell(mapping.DateColumn));
            var amount = ParseAmount(Cell(mapping.AmountColumn));
            if (date is null || amount is null) continue;
            if (mapping.DirectionColumn is not null)
            {
                if (!string.Equals(Cell(mapping.DirectionColumn), mapping.IncomingValue?.Trim(), StringComparison.OrdinalIgnoreCase)) continue;
                amount = Math.Abs(amount.Value);
            }
            if (amount <= 0) continue;
            lines.Add(new TableLine(date.Value, amount.Value, Limit(Cell(mapping.DescriptionColumn), 1_000) ?? string.Empty,
                Empty(Limit(Cell(mapping.SenderColumn), 200)), Empty(Limit(Cell(mapping.ReferenceColumn), 100))));
        }
        return lines;
    }

    /// <summary>
    /// The IBAN a statement names in the lines above its header (Halkbank: "IBAN No:"); null when it names none. An
    /// upload for another account than the chosen one is refused with it.
    /// </summary>
    public static string? StatementIban(IReadOnlyList<IReadOnlyList<string>> rows, int headerRow)
    {
        foreach (var row in rows.Take(Math.Min(headerRow, rows.Count)))
            foreach (var cell in row)
                // Shape only (TR + 24 digits): the statement's own text is compared with the chosen account, not checked.
                if (Iban.Normalize(cell) is { Length: 26 } iban && iban.StartsWith("TR", StringComparison.Ordinal) && iban[2..].All(char.IsDigit)) return iban;
        return null;
    }

    /// <summary>The text of an uploaded CSV: UTF-8 when it is valid UTF-8, otherwise Turkish Windows (1254), as banks export it.</summary>
    public static string DecodeText(byte[] content)
    {
        try
        {
            return new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true).GetString(content).TrimStart('\uFEFF');
        }
        catch (DecoderFallbackException)
        {
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
            return Encoding.GetEncoding(1254).GetString(content);
        }
    }

    /// <summary>Rows of a CSV text; the separator (; tab or ,) is the one the first lines use most. Quoted cells are understood.</summary>
    public static IReadOnlyList<IReadOnlyList<string>> ReadCsv(string text)
    {
        var sample = string.Join('\n', text.Split('\n').Take(10));
        var separator = new[] { ';', '\t', ',' }.OrderByDescending(candidate => sample.Count(character => character == candidate)).First();
        var rows = new List<IReadOnlyList<string>>();
        var row = new List<string>();
        var cell = new StringBuilder();
        var quoted = false;
        for (var index = 0; index < text.Length; index++)
        {
            var character = text[index];
            if (quoted)
            {
                if (character == '"' && index + 1 < text.Length && text[index + 1] == '"') { cell.Append('"'); index++; }
                else if (character == '"') quoted = false;
                else cell.Append(character);
            }
            else if (character == '"' && cell.Length == 0) quoted = true;
            else if (character == separator) { row.Add(cell.ToString()); cell.Clear(); }
            else if (character is '\n' or '\r')
            {
                if (character == '\r' && index + 1 < text.Length && text[index + 1] == '\n') index++;
                row.Add(cell.ToString());
                cell.Clear();
                if (row.Any(item => item.Length > 0)) rows.Add(row);
                row = [];
                if (rows.Count > MaxRows) break;
            }
            else cell.Append(character);
        }
        row.Add(cell.ToString());
        if (row.Any(item => item.Length > 0)) rows.Add(row);
        return rows;
    }

    private static string? Limit(string? value, int length) => value is { } text && text.Length > length ? text[..length] : value;
    private static string? Empty(string? value) => string.IsNullOrWhiteSpace(value) ? null : value;

    public static IReadOnlyList<IReadOnlyList<string>> ReadRows(byte[] content)
    {
        if (content.Length is 0 or > MaxFileBytes)
            throw new StatementException("Ekstre dosyası en fazla 5 MB olabilir.");
        IReadOnlyList<IReadOnlyList<string>> rows;
        // An .xlsx is a zip ("PK"); the old binary .xls starts with D0 CF and cannot be read.
        if (content.AsSpan().StartsWith("PK"u8)) rows = ReadXlsx(content);
        else if (content.AsSpan().StartsWith(new byte[] { 0xD0, 0xCF, 0x11, 0xE0 }))
            throw new StatementException("Eski Excel (.xls) dosyası okunamıyor; ekstreyi CSV ya da .xlsx olarak indirin.");
        else rows = ReadCsv(DecodeText(content));
        if (rows.Count == 0) throw new StatementException("Dosya boş ya da okunamadı; CSV ya da .xlsx yükleyin.");
        if (rows.Count > MaxRows)
            throw new StatementException("Dosyada 5000'den çok satır var; daha kısa bir tarih aralığı indirin.");
        return rows;
    }

    private static IReadOnlyList<IReadOnlyList<string>> ReadXlsx(byte[] content)
    {
        try
        {
            using var stream = new MemoryStream(content, writable: false);
            using var document = SpreadsheetDocument.Open(stream, false);
            var workbook = document.WorkbookPart ?? throw new InvalidDataException();
            var shared = workbook.SharedStringTablePart?.SharedStringTable.Elements<SharedStringItem>().Select(item => item.InnerText).ToArray() ?? [];
            var sheet = workbook.Workbook.Descendants<Sheet>().FirstOrDefault() ?? throw new InvalidDataException();
            var part = (WorksheetPart)workbook.GetPartById(sheet.Id!.Value!);
            var rows = new List<IReadOnlyList<string>>();
            foreach (var row in part.Worksheet.Descendants<Row>())
            {
                var cells = new List<string>();
                foreach (var cell in row.Elements<Cell>())
                {
                    var column = ColumnIndex(cell.CellReference?.Value);
                    while (cells.Count < column) cells.Add(string.Empty);
                    var raw = cell.CellValue?.InnerText ?? cell.InnerText;
                    cells.Add(cell.DataType?.Value == CellValues.SharedString && int.TryParse(raw, out var index) && index >= 0 && index < shared.Length
                        ? shared[index] : raw);
                }
                if (cells.Any(item => item.Length > 0)) rows.Add(cells);
                if (rows.Count > MaxRows) break;
            }
            return rows;
        }
        catch (Exception exception) when (exception is not StatementException)
        {
            throw new StatementException("Excel dosyası okunamadı; ekstreyi CSV olarak indirip yeniden deneyin.");
        }
    }

    /// <summary>"C7" → 2. Cells without a reference follow each other.</summary>
    private static int ColumnIndex(string? reference)
    {
        if (string.IsNullOrEmpty(reference)) return 0;
        var index = 0;
        foreach (var character in reference.TakeWhile(char.IsLetter)) index = index * 26 + (char.ToUpperInvariant(character) - 'A' + 1);
        return Math.Clamp(index - 1, 0, 200);
    }
}
