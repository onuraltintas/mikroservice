using System.Globalization;

namespace SiteManagement.Application;

/// <summary>
/// 07.12.2026: the rows of a unit-and-resident list, from an Excel file or a CSV. The header row (found among the first
/// rows, so the template's title line is fine) names the columns in any order: Blok, Daire No, Kat, Metrekare, Arsa payı,
/// Malik adı, Malik telefonu, Kiracı adı, Kiracı telefonu. Without a header the old fixed order is used.
/// </summary>
public static class UnitImportTable
{
    public enum Column { Block, Unit, Floor, Area, LandShare, OwnerName, OwnerPhone, TenantName, TenantPhone }

    /// <summary>Header names (lower case, Turkish letters folded) of each column.</summary>
    private static readonly Dictionary<Column, string[]> Names = new()
    {
        [Column.Block] = ["blok", "block", "bina"],
        [Column.Unit] = ["daire no", "daire", "daire numarasi", "bagimsiz bolum", "bagimsiz bolum no", "no"],
        [Column.Floor] = ["kat"],
        [Column.Area] = ["metrekare", "m2", "m²", "alan", "brut m2", "net m2"],
        [Column.LandShare] = ["arsa payi", "arsa pay", "arsa"],
        [Column.OwnerName] = ["malik adi", "malik", "malik ad soyad", "kat maliki", "ev sahibi"],
        [Column.OwnerPhone] = ["malik telefonu", "malik telefon", "malik tel", "ev sahibi telefonu"],
        [Column.TenantName] = ["kiraci adi", "kiraci", "kiraci ad soyad"],
        [Column.TenantPhone] = ["kiraci telefonu", "kiraci telefon", "kiraci tel"]
    };

    /// <summary>The template's columns, in order, as written in its header.</summary>
    public static readonly IReadOnlyList<string> TemplateHeaders =
        ["Blok", "Daire No", "Kat", "Metrekare", "Arsa payı", "Malik adı", "Malik telefonu", "Kiracı adı", "Kiracı telefonu"];

    private static readonly Column[] LegacyOrder =
        [Column.Block, Column.Unit, Column.Floor, Column.Area, Column.LandShare, Column.OwnerName, Column.OwnerPhone, Column.TenantName, Column.TenantPhone];

    public static (IReadOnlyList<BulkUnitImportRow> Rows, IReadOnlyList<string> Errors) Parse(IReadOnlyList<IReadOnlyList<string>> table)
    {
        var rows = new List<BulkUnitImportRow>();
        var errors = new List<string>();
        var (headerIndex, map) = FindHeader(table);
        if (headerIndex < 0) map = LegacyOrder.Select((c, i) => (c, i)).ToDictionary(x => x.c, x => x.i);

        for (var r = headerIndex + 1; r < table.Count; r++)
        {
            var cells = table[r];
            if (cells.All(string.IsNullOrWhiteSpace)) continue;
            string? Get(Column c) => map.TryGetValue(c, out var i) && i < cells.Count && !string.IsNullOrWhiteSpace(cells[i]) ? cells[i].Trim() : null;

            var line = r + 1;
            var unitNumber = Get(Column.Unit);
            if (unitNumber is null)
            {
                errors.Add($"Satır {line}: Daire numarası boş.");
                continue;
            }
            // The database's limits: block 80, unit number 32, names 160 characters.
            if (unitNumber.Length > 32) { errors.Add($"Satır {line}: Daire numarası en çok 32 karakter olabilir."); continue; }
            var block = Get(Column.Block) ?? "Ana Bina";
            if (block.Length > 80) { errors.Add($"Satır {line}: Blok adı en çok 80 karakter olabilir."); continue; }
            if ((Get(Column.OwnerName)?.Length ?? 0) > 160 || (Get(Column.TenantName)?.Length ?? 0) > 160)
            {
                errors.Add($"Satır {line}: Ad soyad en çok 160 karakter olabilir.");
                continue;
            }
            var floor = int.TryParse(Get(Column.Floor), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var f) ? f
                : TryParseDecimal(Get(Column.Floor), out var fd) ? (int)fd : 1;
            var area = TryParseDecimal(Get(Column.Area), out var a) ? a : 0m;
            var land = TryParseDecimal(Get(Column.LandShare), out var l) ? l : 0m;
            rows.Add(new BulkUnitImportRow(block, unitNumber, floor, area, land,
                Get(Column.OwnerName), Phone(Get(Column.OwnerPhone)), Get(Column.TenantName), Phone(Get(Column.TenantPhone))));
        }
        if (rows.Count == 0 && errors.Count == 0) errors.Add("Dosyada daire satırı bulunamadı.");
        return (rows, errors);
    }

    private static (int Index, Dictionary<Column, int> Map) FindHeader(IReadOnlyList<IReadOnlyList<string>> table)
    {
        for (var r = 0; r < Math.Min(table.Count, 10); r++)
        {
            var map = new Dictionary<Column, int>();
            for (var c = 0; c < table[r].Count; c++)
            {
                // Exact names, spaces ignored ("DaireNo" of the old CSV header is "daire no").
                var name = Fold(table[r][c]).Replace(" ", "");
                if (name.Length == 0) continue;
                var hit = Names.SelectMany(n => n.Value.Select(v => (Column: n.Key, Name: v.Replace(" ", ""))))
                    .Where(x => name == x.Name).Select(x => (Column?)x.Column).FirstOrDefault();
                if (hit is { } col && !map.ContainsKey(col)) map[col] = c;
            }
            if (map.ContainsKey(Column.Unit) && (map.ContainsKey(Column.Block) || map.Count >= 3)) return (r, map);
        }
        return (-1, new Dictionary<Column, int>());
    }

    /// <summary>Lower case, Turkish letters to ASCII, inner spaces single, a trailing "(…)" or ":" dropped.</summary>
    public static string Fold(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return "";
        var t = text.Trim();
        var paren = t.IndexOf('(');
        if (paren > 0) t = t[..paren];
        t = t.Trim().TrimEnd(':', '*').Trim().ToLower(new CultureInfo("tr-TR"));
        t = t.Replace('ı', 'i').Replace('ğ', 'g').Replace('ü', 'u').Replace('ş', 's').Replace('ö', 'o').Replace('ç', 'c').Replace("i\u0307", "i");
        return string.Join(' ', t.Split(' ', StringSplitOptions.RemoveEmptyEntries));
    }

    /// <summary>Excel drops a phone's leading zero when the cell is a number: 5321112233 → 05321112233.</summary>
    public static string? Phone(string? raw)
    {
        if (raw is null) return null;
        var t = raw.Trim();
        if (t.EndsWith(".0")) t = t[..^2];
        var digits = new string(t.Where(char.IsDigit).ToArray());
        if (digits.Length == 10 && digits[0] == '5' && !t.StartsWith('+')) return "0" + digits;
        return t.Length > 32 ? t[..32] : t;
    }

    public static bool TryParseDecimal(string? raw, out decimal value)
    {
        value = 0;
        if (string.IsNullOrWhiteSpace(raw)) return false;
        var trimmed = raw.Trim().Replace(" ", "");
        if (trimmed.Contains(',') && !trimmed.Contains('.'))
            trimmed = trimmed.Replace(',', '.');
        else if (trimmed.Contains(',') && trimmed.Contains('.'))
        {
            // Türkçe format: 1.250,50 -> 1250.50
            if (trimmed.LastIndexOf(',') > trimmed.LastIndexOf('.'))
                trimmed = trimmed.Replace(".", "").Replace(',', '.');
            else
                trimmed = trimmed.Replace(",", "");
        }
        return decimal.TryParse(trimmed, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint | NumberStyles.AllowExponent,
            CultureInfo.InvariantCulture, out value);
    }
}
