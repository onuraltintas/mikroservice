using System.Globalization;
using System.Text;
using Microsoft.EntityFrameworkCore;
using SiteManagement.Application;
using SiteManagement.Application.Charges;
using SiteManagement.Domain;

namespace SiteManagement.Infrastructure.Imports;

/// <summary>A row of an amount list matched to a unit (or not, with the reason in the warnings).</summary>
public sealed record AmountFileRow(int Line, string Label, Guid? UnitId, string? UnitName, long AmountMinorUnits, string? Note);

/// <summary>
/// What an amount list said: the rows, and where the sheet tells them, the period, the due date and the bill it shares.
/// </summary>
public sealed record AmountFileResult(
    string? Title, string? Period, DateOnly? DueDate, long? BillMinorUnits, long TotalMinorUnits, long? FileTotalMinorUnits,
    IReadOnlyList<AmountFileRow> Rows, IReadOnlyList<string> Warnings);

/// <summary>
/// 14.12.2026: per-unit amounts from an Excel sheet, for a charge where every unit owes a different amount. Reads a heat
/// cost company's list ("askı listesi": BAĞIMSIZ NO, BLOK, … TOPLAM TUTAR, with the consumption and the 70/30 parts) as
/// well as any sheet with a unit column and an amount column. The extra money columns of a row become its note, so the
/// resident sees how their amount was made up.
/// </summary>
public static class ChargeAmountFile
{
    private static readonly CultureInfo Tr = CultureInfo.GetCultureInfo("tr-TR");

    public static async Task<AmountFileResult> ReadAsync(SiteManagementDbContext db, Guid propertyId, byte[] content, CancellationToken ct)
    {
        IReadOnlyList<IReadOnlyList<string>> table;
        try
        {
            table = content.Length > 3 && content[0] == 0x50 && content[1] == 0x4B
                ? UnitImportFile.ReadXlsx(content)
                : UnitCsvImportParser.Split(Encoding.UTF8.GetString(content));
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException or FormatException or DocumentFormat.OpenXml.Packaging.OpenXmlPackageException)
        {
            throw new FinanceRuleException("AmountFile.Unreadable", "Dosya okunamadı. Excel (.xlsx) olarak kaydedip yükleyin.");
        }

        var units = await db.Units.AsNoTracking().Include(u => u.Block).Where(u => u.PropertyId == propertyId && u.IsActive).ToListAsync(ct);
        var caretakers = await db.UnitExemptions.AsNoTracking()
            .Where(e => e.PropertyId == propertyId && e.Reason == ExemptionReason.Caretaker && e.EndDate == null).Select(e => e.UnitId).ToListAsync(ct);
        return Read(table, units, caretakers);
    }

    /// <summary>The parsing itself, kept apart from the database for the unit tests.</summary>
    public static AmountFileResult Read(IReadOnlyList<IReadOnlyList<string>> table, IReadOnlyList<Unit> units, IReadOnlyCollection<Guid> caretakerUnits)
    {
        var warnings = new List<string>();
        string Cell(int r, int c) => r < table.Count && c < table[r].Count ? (table[r][c] ?? "").Trim() : "";

        // The header row: one cell names the unit (Bağımsız No / Daire), another the amount (Toplam Tutar / Tutar).
        int header = -1, unitCol = -1, amountCol = -1, blockCol = -1, labelCol = -1, noteCol = -1;
        for (var r = 0; r < Math.Min(table.Count, 60) && header < 0; r++)
        {
            var folded = table[r].Select(Fold).ToList();
            var amount = folded.FindIndex(f => f.Contains("toplamtutar"));
            if (amount < 0) amount = folded.FindLastIndex(f => f.Contains("tutar") || f == "borc" || f.Contains("borctutari"));
            var unit = folded.FindIndex(f => f.Contains("bagimsiz"));
            if (unit < 0) unit = folded.FindIndex(f => f.StartsWith("daire") && !f.Contains("alan"));
            if (amount < 0 || unit < 0) continue;
            header = r; amountCol = amount; unitCol = unit;
            blockCol = folded.FindIndex(f => f == "blok" || f.StartsWith("blok"));
            labelCol = folded.FindIndex(f => f.Contains("adsoyad") || f == "ad" || f.Contains("sakin"));
            noteCol = folded.FindIndex(f => f is "aciklama" or "not" or "notlar");
        }
        if (header < 0)
            throw new FinanceRuleException("AmountFile.NoHeader", "Dosyada daire ve tutar sütunu bulunamadı. Başlık satırında \"Daire\" (ya da \"Bağımsız No\") ve \"Tutar\" yazmalı.");

        // Money columns of a heat cost list that explain the amount (consumption, the 70% and 30% parts, fees).
        var detailCols = table[header].Select((h, i) => (Header: Clean(h), Folded: Fold(h), Index: i))
            .Where(h => h.Index != amountCol && h.Index != unitCol && h.Index != blockCol && h.Index != labelCol && h.Index != noteCol
                && (h.Folded.Contains("tuketim") || h.Folded.Contains("gider") || h.Folded.Contains("fark") || h.Folded.Contains("lisans") || h.Folded.Contains("bedel")))
            .ToList();

        // Above the header: the title (period), the due date and the shared bill.
        string? title = null, period = null;
        DateOnly? due = null;
        long? bill = null;
        for (var r = 0; r < header; r++)
        {
            for (var c = 0; c < table[r].Count; c++)
            {
                var text = Cell(r, c);
                if (text.Length == 0) continue;
                var f = Fold(text);
                if (period is null && PeriodOf(text) is { } p) { period = p; title = string.Join(" ", text.Split((char[])['\n', '\r'], StringSplitOptions.RemoveEmptyEntries).Select(s => s.Trim())); }
                if (due is null && f.Contains("sonodeme")) due = NextValue(table[r], c, DateOf);
                if (bill is null && f.Contains("fatura") && !f.Contains("su")) bill = NextValue(table[r], c, Money);
            }
        }

        var rows = new List<AmountFileRow>();
        long? fileTotal = null;
        var seen = new Dictionary<Guid, int>();
        for (var r = header + 1; r < table.Count; r++)
        {
            var unitText = Cell(r, unitCol);
            if (unitText.StartsWith('*')) break;
            var label = labelCol >= 0 ? Cell(r, labelCol) : "";
            if (label.Length == 0 && unitText.Length > 12 && !unitText.Any(char.IsDigit)) continue;
            var amount = Money(Cell(r, amountCol));
            if (unitText.Length == 0 && label.Length == 0)
            {
                // The totals row of a list has no unit but an amount.
                if (amount is { } t && rows.Count > 0 && fileTotal is null) fileTotal = t;
                if (Cell(r, 0).StartsWith('*')) break;
                continue;
            }
            if (amount is null) { warnings.Add($"Satır {r + 1} ({Name(unitText, label)}): tutar okunamadı, atlandı."); continue; }

            var blockText = blockCol >= 0 ? Cell(r, blockCol) : "";
            var match = Match(units, caretakerUnits, blockText, unitText, label);
            var shown = Name(blockText.Length > 0 && !unitText.Contains('-') ? $"{blockText}-{unitText}" : unitText, label);
            if (match is null) warnings.Add($"Satır {r + 1} ({shown}): sitede eşleşen daire bulunamadı; elle seçin ya da atlayın.");
            else if (seen.TryGetValue(match.Id, out var other))
            {
                warnings.Add($"Satır {r + 1} ({shown}): {match.UnitNumber} dairesi satır {other} ile aynı; ikincisi eşleştirilmedi.");
                match = null;
            }
            else seen[match.Id] = r + 1;

            var details = detailCols.Select(d => (d.Header, Value: Money(Cell(r, d.Index)), Raw: Cell(r, d.Index)))
                .Where(d => d.Raw.Length > 0)
                .Select(d => d.Header.Contains("kwh", StringComparison.OrdinalIgnoreCase) || Fold(d.Header).Contains("tuketimi")
                    ? $"{d.Header} {Number(d.Raw)}" : $"{d.Header} {Tl(d.Value ?? 0)}")
                .ToList();
            if (noteCol >= 0 && Cell(r, noteCol) is { Length: > 0 } extra) details.Insert(0, extra);
            var note = details.Count == 0 ? null : string.Join(" · ", details);
            rows.Add(new AmountFileRow(r + 1, shown, match?.Id, match is null ? null : $"{match.Block?.Name} / {match.UnitNumber}", amount.Value,
                note is null ? null : note.Length <= 200 ? note : note[..200]));
        }

        if (rows.Count == 0) throw new FinanceRuleException("AmountFile.Empty", "Dosyada tutar satırı bulunamadı.");
        var total = rows.Sum(r => r.AmountMinorUnits);
        if (fileTotal is { } ft && ft != total)
            warnings.Add($"Satırların toplamı {Tl(total)} TL, dosyadaki toplam {Tl(ft)} TL; farkı kontrol edin.");
        var missing = units.Where(u => !seen.ContainsKey(u.Id)).Select(u => u.UnitNumber).OrderBy(n => n, NaturalComparer.Instance).ToList();
        if (missing.Count > 0)
            warnings.Add($"Dosyada olmayan {missing.Count} daire bu borçlandırmaya girmez: {string.Join(", ", missing.Take(12))}{(missing.Count > 12 ? "…" : "")}.");
        return new AmountFileResult(title, period, due, bill, total, fileTotal, rows, warnings);
    }

    private static string Name(string unit, string label) =>
        label.Length > 0 && !Fold(label).StartsWith("daire") ? $"{unit} {label}".Trim() : unit;

    /// <summary>"G" + "5" → the unit "G-5" (or "5") in a block named "G…"; a caretaker's flat by its label.</summary>
    private static Unit? Match(IReadOnlyList<Unit> units, IReadOnlyCollection<Guid> caretakerUnits, string block, string number, string label)
    {
        var inBlock = block.Length == 0 ? units
            : units.Where(u => Fold(u.Block?.Name ?? "").StartsWith(Fold(block)) || Fold(u.UnitNumber).StartsWith(Fold(block) + "-")).ToList();
        var folded = Fold(label);
        if (folded.Contains("gorevli") || folded.Contains("kapici"))
        {
            var flats = inBlock.Where(u => caretakerUnits.Contains(u.Id)).ToList();
            if (flats.Count == 0) flats = inBlock.Where(u => u.UnitType == UnitType.CommonArea).ToList();
            return flats.Count == 1 ? flats[0] : null;
        }
        var n = Fold(number);
        if (n.Length == 0) n = new string(folded.Where(char.IsDigit).ToArray());
        if (n.Length == 0) return null;
        var hits = inBlock.Where(u =>
        {
            var un = Fold(u.UnitNumber);
            return un == n || un == Fold(block) + "-" + n || (un.Contains('-') && un[(un.LastIndexOf('-') + 1)..] == n && block.Length > 0);
        }).ToList();
        return hits.Count == 1 ? hits[0] : null;
    }

    private static T? NextValue<T>(IReadOnlyList<string> row, int from, Func<string, T?> parse) where T : struct
    {
        for (var c = from + 1; c < row.Count && c <= from + 6; c++)
            if (!string.IsNullOrWhiteSpace(row[c]) && parse(row[c].Trim()) is { } v) return v;
        return null;
    }

    private static readonly string[] Months = ["ocak", "subat", "mart", "nisan", "mayis", "haziran", "temmuz", "agustos", "eylul", "ekim", "kasim", "aralik"];

    /// <summary>"EKİM 2026 DÖNEMİ" → "2026-10".</summary>
    public static string? PeriodOf(string text)
    {
        var words = Fold(text, keepSpaces: true).Split([' ', '\n', '\r', '\t', '-', '/'], StringSplitOptions.RemoveEmptyEntries);
        for (var i = 0; i < words.Length - 1; i++)
        {
            var m = Array.IndexOf(Months, words[i]);
            if (m >= 0 && int.TryParse(words[i + 1], out var y) && y is > 2000 and < 2100) return $"{y:D4}-{m + 1:D2}";
        }
        return null;
    }

    private static DateOnly? DateOf(string text)
    {
        if (double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var serial) && serial is > 30000 and < 80000)
            return DateOnly.FromDateTime(DateTime.FromOADate(serial));
        return DateOnly.TryParseExact(text.Split(' ')[0], ["dd.MM.yyyy", "d.M.yyyy", "yyyy-MM-dd", "dd/MM/yyyy"], CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)
            ? d : null;
    }

    /// <summary>"4278.87", "4.278,87 TL", "4278,87" → kuruş; anything else null.</summary>
    public static long? Money(string text)
    {
        var t = text.Replace("TL", "", StringComparison.OrdinalIgnoreCase).Replace("₺", "").Replace(" ", "").Trim();
        if (t.Length == 0) return null;
        decimal value;
        if (t.Contains(',') && (!t.Contains('.') || t.LastIndexOf(',') > t.LastIndexOf('.')))
        {
            if (!decimal.TryParse(t.Replace(".", ""), NumberStyles.Number, Tr, out value)) return null;
        }
        else if (!decimal.TryParse(t.Replace(",", ""), NumberStyles.Number | NumberStyles.AllowExponent, CultureInfo.InvariantCulture, out value)) return null;
        return value < 0 ? null : (long)Math.Round(value * 100m, MidpointRounding.AwayFromZero);
    }

    private static string Tl(long minor) => (minor / 100m).ToString("N2", Tr);

    private static string Number(string raw) =>
        decimal.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? d.ToString("#,##0.##", Tr) : raw;

    private static string Clean(string header)
    {
        var text = string.Join(" ", header.Split((char[])[' ', '\n', '\r', '\t'], StringSplitOptions.RemoveEmptyEntries));
        return text.Replace("(TL)", "").Replace("  ", " ").Trim();
    }

    public static string Fold(string text) => Fold(text, keepSpaces: false);

    private static string Fold(string text, bool keepSpaces)
    {
        var sb = new StringBuilder(text.Length);
        foreach (var ch in text.ToLower(Tr))
        {
            var c = ch switch { 'ı' => 'i', 'İ' => 'i', 'ş' => 's', 'ğ' => 'g', 'ü' => 'u', 'ö' => 'o', 'ç' => 'c', _ => ch };
            if (char.IsLetterOrDigit(c) || c == '-' || (keepSpaces && char.IsWhiteSpace(c))) sb.Append(c);
            else if (keepSpaces) sb.Append(' ');
        }
        return sb.ToString();
    }
}
