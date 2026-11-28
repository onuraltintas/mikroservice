using System.Globalization;

namespace SiteManagement.Application;

/// <summary>
/// Sütun formatı (CSV / noktalı virgül veya virgül ayraçlı):
/// Blok;DaireNo;Kat;Metrekare;ArsaPayi;MalikAdi;MalikTelefon;KiraciAdi;KiraciTelefon
/// </summary>
public static class UnitCsvImportParser
{
    public static (IReadOnlyList<BulkUnitImportRow> Rows, IReadOnlyList<string> Errors) Parse(string csvContent)
    {
        var rows = new List<BulkUnitImportRow>();
        var errors = new List<string>();
        if (string.IsNullOrWhiteSpace(csvContent))
        {
            errors.Add("CSV içeriği boş.");
            return (rows, errors);
        }

        var lines = csvContent
            .Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        var lineNumber = 0;
        foreach (var line in lines)
        {
            lineNumber++;
            if (lineNumber == 1 && (line.StartsWith("Blok", StringComparison.OrdinalIgnoreCase) || line.StartsWith("Block", StringComparison.OrdinalIgnoreCase)))
                continue;

            var delimiter = line.Contains(';') ? ';' : ',';
            var cols = line.Split(delimiter).Select(c => c.Trim().Trim('"')).ToArray();
            if (cols.Length < 2)
            {
                errors.Add($"Satır {lineNumber}: En az Blok ve Daire No sütunu gerekli.");
                continue;
            }

            var blockName = string.IsNullOrWhiteSpace(cols[0]) ? "Ana Bina" : cols[0];
            var unitNumber = cols[1];
            if (string.IsNullOrWhiteSpace(unitNumber))
            {
                errors.Add($"Satır {lineNumber}: Daire numarası boş olamaz.");
                continue;
            }

            var floor = cols.Length > 2 && int.TryParse(cols[2], out var f) ? f : 1;
            var area = cols.Length > 3 && TryParseDecimal(cols[3], out var a) ? a : 0m;
            var landShare = cols.Length > 4 && TryParseDecimal(cols[4], out var ls) ? ls : 0m;
            var ownerName = cols.Length > 5 && !string.IsNullOrWhiteSpace(cols[5]) ? cols[5] : null;
            var ownerPhone = cols.Length > 6 && !string.IsNullOrWhiteSpace(cols[6]) ? cols[6] : null;
            var tenantName = cols.Length > 7 && !string.IsNullOrWhiteSpace(cols[7]) ? cols[7] : null;
            var tenantPhone = cols.Length > 8 && !string.IsNullOrWhiteSpace(cols[8]) ? cols[8] : null;

            rows.Add(new BulkUnitImportRow(
                blockName,
                unitNumber,
                floor,
                area,
                landShare,
                ownerName,
                ownerPhone,
                tenantName,
                tenantPhone));
        }

        return (rows, errors);
    }

    private static bool TryParseDecimal(string raw, out decimal value)
    {
        var trimmed = raw.Trim();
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

        return decimal.TryParse(
            trimmed,
            NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint,
            CultureInfo.InvariantCulture,
            out value);
    }
}
