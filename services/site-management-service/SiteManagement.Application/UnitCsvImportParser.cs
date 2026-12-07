namespace SiteManagement.Application;

/// <summary>
/// A pasted or saved CSV (semicolon, comma or tab separated) of the unit-and-resident list. Since 07.12.2026 the columns are
/// read by their header names like an Excel file (<see cref="UnitImportTable"/>); a list without a header keeps the old
/// order: Blok;DaireNo;Kat;Metrekare;ArsaPayi;MalikAdi;MalikTelefon;KiraciAdi;KiraciTelefon.
/// </summary>
public static class UnitCsvImportParser
{
    public static (IReadOnlyList<BulkUnitImportRow> Rows, IReadOnlyList<string> Errors) Parse(string csvContent)
    {
        if (string.IsNullOrWhiteSpace(csvContent))
            return ([], ["Liste boş."]);
        return UnitImportTable.Parse(Split(csvContent));
    }

    public static IReadOnlyList<IReadOnlyList<string>> Split(string text)
    {
        var lines = text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
        var first = lines.FirstOrDefault(l => l.Trim().Length > 0) ?? "";
        var delimiter = first.Contains('\t') ? '\t' : first.Contains(';') ? ';' : ',';
        return lines.Select(l => (IReadOnlyList<string>)l.Split(delimiter).Select(c => c.Trim().Trim('"').Trim()).ToList()).ToList();
    }
}
