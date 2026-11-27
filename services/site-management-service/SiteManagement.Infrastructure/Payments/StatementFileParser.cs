using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;
using SiteManagement.Application;

namespace SiteManagement.Infrastructure.Payments;

/// <summary>One parsed statement line, with a key that is stable when the same file is uploaded again.</summary>
public sealed record StatementFileLine(
    int Index, DateOnly Date, bool IsIncoming, long AmountMinorUnits, string Description, string? Counterparty, string? Iban,
    long? BalanceMinorUnits, string? Reference, string Key);

/// <summary>
/// Plan 2.6c: bank statements as Excel (.xlsx), CSV or MT940. Columns are found by their Turkish headers
/// (Tarih, Açıklama, Tutar or Borç/Alacak, Bakiye, Karşı taraf, IBAN, Referans), so most bank exports work as they are.
/// Two identical transactions on one day are two lines (review: the old key dropped the second one).
/// </summary>
public static class StatementFileParser
{
    public static IReadOnlyList<StatementFileLine> Parse(string fileName, byte[] content)
    {
        var name = fileName.ToLowerInvariant();
        if (name.EndsWith(".xlsx", StringComparison.Ordinal) || (content.Length > 4 && content[0] == 0x50 && content[1] == 0x4B))
            return FromRows(ReadXlsx(content));

        var text = DecodeText(content);
        if (name.EndsWith(".sta", StringComparison.Ordinal) || name.EndsWith(".mt940", StringComparison.Ordinal) || text.TrimStart().StartsWith(":20:", StringComparison.Ordinal))
        {
            var lines = Mt940Parser.Parse(text);
            return WithKeys(lines.Select((l, i) => (i, l.TransactionDate, l.IsIncoming, l.AmountMinorUnits, l.Description, l.CounterpartyName,
                l.CounterpartyIban, (long?)null, (string?)null)).ToList());
        }

        return FromRows(ReadCsv(text));
    }

    private static string DecodeText(byte[] content)
    {
        try { return new UTF8Encoding(false, true).GetString(content).TrimStart('﻿'); }
        catch (DecoderFallbackException)
        {
            // Older Turkish bank exports are Windows-1254.
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
            return Encoding.GetEncoding(1254).GetString(content);
        }
    }

    private static List<string[]> ReadCsv(string text)
    {
        var rows = new List<string[]>();
        foreach (var raw in text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
        {
            var delimiter = raw.Count(c => c == ';') >= raw.Count(c => c == ',') && raw.Contains(';') ? ';' : raw.Contains('\t') ? '\t' : ',';
            var cells = new List<string>();
            var current = new StringBuilder();
            var quoted = false;
            foreach (var ch in raw)
            {
                if (ch == '"') { quoted = !quoted; continue; }
                if (ch == delimiter && !quoted) { cells.Add(current.ToString().Trim()); current.Clear(); continue; }
                current.Append(ch);
            }
            cells.Add(current.ToString().Trim());
            rows.Add(cells.ToArray());
        }
        return rows;
    }

    private static List<string[]> ReadXlsx(byte[] content)
    {
        using var stream = new MemoryStream(content);
        using var document = SpreadsheetDocument.Open(stream, false);
        var workbook = document.WorkbookPart ?? throw new InvalidDataException("Excel dosyası okunamadı.");
        var sheet = workbook.Workbook.Descendants<Sheet>().FirstOrDefault() ?? throw new InvalidDataException("Excel dosyasında sayfa yok.");
        var part = (WorksheetPart)workbook.GetPartById(sheet.Id!);
        var shared = workbook.SharedStringTablePart?.SharedStringTable;
        var rows = new List<string[]>();
        foreach (var row in part.Worksheet.Descendants<Row>())
        {
            var cells = new SortedDictionary<int, string>();
            var position = 0;
            foreach (var cell in row.Elements<Cell>())
            {
                var column = cell.CellReference?.Value is { Length: > 0 } reference ? ColumnIndex(reference) : position;
                position = column + 1;
                var value = cell.CellValue?.InnerText ?? cell.InnerText ?? "";
                if (cell.DataType?.Value == CellValues.SharedString && shared is not null && int.TryParse(value, out var s))
                    value = shared.ElementAt(s).InnerText;
                else if (cell.DataType?.Value == CellValues.InlineString)
                    value = cell.InlineString?.InnerText ?? "";
                cells[column] = value.Trim();
            }
            if (cells.Count == 0) continue;
            var array = new string[cells.Keys.Max() + 1];
            for (var i = 0; i < array.Length; i++) array[i] = cells.GetValueOrDefault(i, "");
            rows.Add(array);
        }
        return rows;
    }

    private static int ColumnIndex(string? reference)
    {
        if (string.IsNullOrEmpty(reference)) return 0;
        var index = 0;
        foreach (var ch in reference.TakeWhile(char.IsLetter)) index = index * 26 + (char.ToUpperInvariant(ch) - 'A' + 1);
        return index - 1;
    }

    private static string Fold(string value) => value.ToLowerInvariant()
        .Replace('ı', 'i').Replace('i', 'i').Replace('ş', 's').Replace('ğ', 'g').Replace('ü', 'u').Replace('ö', 'o').Replace('ç', 'c')
        .Replace("İ".ToLowerInvariant(), "i").Replace(" ", "").Replace("_", "").Replace(".", "");

    private static List<StatementFileLine> FromRows(List<string[]> rows)
    {
        // The header row: the first row with a date column and an amount (or debit/credit) column.
        for (var h = 0; h < Math.Min(rows.Count, 30); h++)
        {
            var header = rows[h].Select(Fold).ToArray();
            int Find(params string[] keys) => Array.FindIndex(header, c => keys.Any(k => c.Contains(k)));
            var date = Find("islemtarihi", "tarih", "date");
            var amount = Find("islemtutari", "tutar", "amount");
            var debit = Find("borc", "debit", "cikis");
            var credit = Find("alacak", "credit", "giris");
            if (date < 0 || (amount < 0 && (debit < 0 || credit < 0))) continue;
            var description = Find("aciklama", "description", "islemadi");
            var balance = Find("bakiye", "balance");
            var counterparty = Find("karsitaraf", "gonderen", "alici", "adsoyad", "unvan", "counterparty");
            var iban = Find("iban");
            var reference = Find("referans", "dekontno", "islemno", "fisno", "reference");

            var parsed = new List<(int, DateOnly, bool, long, string, string?, string?, long?, string?)>();
            for (var r = h + 1; r < rows.Count; r++)
            {
                var row = rows[r];
                string Cell(int i) => i >= 0 && i < row.Length ? row[i] : "";
                if (!TryParseDate(Cell(date), out var day)) continue;
                long signed;
                if (amount >= 0)
                {
                    if (!TryParseAmount(Cell(amount), out signed) || signed == 0) continue;
                }
                else
                {
                    TryParseAmount(Cell(credit), out var plus);
                    TryParseAmount(Cell(debit), out var minus);
                    signed = Math.Abs(plus) - Math.Abs(minus);
                    if (signed == 0) continue;
                }
                long? bal = TryParseAmount(Cell(balance), out var b) && balance >= 0 ? b : null;
                parsed.Add((r, day, signed > 0, Math.Abs(signed), Cell(description), NullIfEmpty(Cell(counterparty)), NullIfEmpty(Cell(iban)), bal, NullIfEmpty(Cell(reference))));
            }
            return WithKeys(parsed);
        }

        // No header: the original positional format Tarih;Açıklama;Tutar;KarşıTaraf;IBAN.
        var legacy = BankStatementCsvParser.Parse(string.Join("\n", rows.Select(r => string.Join(";", r))));
        return WithKeys(legacy.Select((l, i) => (i, l.TransactionDate, l.IsIncoming, l.AmountMinorUnits, l.Description, l.CounterpartyName,
            l.CounterpartyIban, (long?)null, (string?)null)).ToList());
    }

    private static List<StatementFileLine> WithKeys(List<(int Index, DateOnly Date, bool In, long Amount, string Desc, string? Party, string? Iban, long? Balance, string? Ref)> lines)
    {
        var seen = new Dictionary<string, int>();
        var result = new List<StatementFileLine>();
        foreach (var l in lines)
        {
            var basis = $"{l.Date:yyyy-MM-dd}|{(l.In ? "+" : "-")}{l.Amount}|{l.Balance}|{l.Ref}|{l.Desc.ToUpperInvariant()}|{l.Iban}";
            var occurrence = seen.GetValueOrDefault(basis);
            seen[basis] = occurrence + 1;
            var key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"{basis}#{occurrence}")));
            result.Add(new StatementFileLine(l.Index, l.Date, l.In, l.Amount, l.Desc, l.Party, l.Iban?.Replace(" ", ""), l.Balance, l.Ref, key));
        }
        return result;
    }

    private static string? NullIfEmpty(string value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static bool TryParseDate(string raw, out DateOnly date)
    {
        raw = raw.Trim();
        if (double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out var oa) && oa > 20000 && oa < 80000)
        {
            date = DateOnly.FromDateTime(DateTime.FromOADate(oa));
            return true;
        }
        var head = raw.Split(' ', 'T')[0];
        string[] formats = ["dd.MM.yyyy", "d.M.yyyy", "dd/MM/yyyy", "d/M/yyyy", "yyyy-MM-dd", "dd-MM-yyyy"];
        return DateOnly.TryParseExact(head, formats, CultureInfo.InvariantCulture, DateTimeStyles.None, out date);
    }

    public static bool TryParseAmount(string raw, out long signedMinorUnits)
    {
        signedMinorUnits = 0;
        if (string.IsNullOrWhiteSpace(raw)) return false;
        var cleaned = raw.Replace("₺", "").Replace("TL", "", StringComparison.OrdinalIgnoreCase).Replace("TRY", "", StringComparison.OrdinalIgnoreCase)
            .Replace(" ", "").Replace(" ", "").Trim();
        var negative = cleaned.EndsWith('-') || (cleaned.StartsWith('(') && cleaned.EndsWith(')'));
        cleaned = cleaned.Trim('(', ')').TrimEnd('-');
        if (cleaned.Contains(',') && cleaned.Contains('.'))
            cleaned = cleaned.LastIndexOf(',') > cleaned.LastIndexOf('.') ? cleaned.Replace(".", "").Replace(',', '.') : cleaned.Replace(",", "");
        else if (cleaned.Contains(','))
            cleaned = cleaned.Replace(',', '.');
        if (!decimal.TryParse(cleaned, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var value))
            return false;
        signedMinorUnits = (long)Math.Round(value * 100m, 0, MidpointRounding.AwayFromZero) * (negative ? -1 : 1);
        return true;
    }
}
