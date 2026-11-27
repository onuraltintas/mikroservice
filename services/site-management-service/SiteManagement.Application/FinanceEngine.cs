using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using SiteManagement.Domain;

namespace SiteManagement.Application;

/// <summary>
/// Çift yönlü banka ekstresi ayrıştırıcı:
/// Format: Tarih;Aciklama;Tutar;KarsiTaraf;IBAN
/// (+) pozitif tutar = Gelen Tahsilat (Ödeme), (-) negatif tutar = Giden Harcama (Gider)
/// </summary>
public static class BankStatementCsvParser
{
    public static IReadOnlyList<BankFeedLineDto> Parse(string csvContent)
    {
        var result = new List<BankFeedLineDto>();
        if (string.IsNullOrWhiteSpace(csvContent)) return result;

        var lines = csvContent.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var lineIndex = 0;
        foreach (var line in lines)
        {
            lineIndex++;
            if (lineIndex == 1 && (line.StartsWith("Tarih", StringComparison.OrdinalIgnoreCase) || line.StartsWith("Date", StringComparison.OrdinalIgnoreCase)))
                continue;

            var delimiter = line.Contains(';') ? ';' : ',';
            var cols = line.Split(delimiter).Select(c => c.Trim().Trim('"')).ToArray();
            if (cols.Length < 3) continue;

            if (!TryParseDate(cols[0], out var date)) continue;
            var description = cols[1];
            if (!TryParseAmount(cols[2], out var signedMinorUnits) || signedMinorUnits == 0) continue;

            var counterparty = cols.Length > 3 && !string.IsNullOrWhiteSpace(cols[3]) ? cols[3] : null;
            var iban = cols.Length > 4 && !string.IsNullOrWhiteSpace(cols[4]) ? cols[4] : null;
            var isIncoming = signedMinorUnits > 0;
            var absAmount = Math.Abs(signedMinorUnits);

            var hashInput = $"{date:yyyy-MM-dd}|{(isIncoming ? "+" : "-")}{absAmount}|{description.ToUpperInvariant()}|{iban ?? ""}";
            var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(hashInput)));

            result.Add(new BankFeedLineDto(date, isIncoming, absAmount, description, counterparty, iban, hash));
        }

        return result;
    }

    public static string SuggestExpenseCategory(string description, string? counterparty)
    {
        var text = $"{description} {counterparty}".ToUpperInvariant();
        if (text.Contains("ELEKTRİK") || text.Contains("ELEKTRIK") || text.Contains("BEDAŞ") || text.Contains("ENERJİ")) return "Elektrik";
        if (text.Contains("İSKİ") || text.Contains("ASKİ") || text.Contains("SU FATURA")) return "Su";
        if (text.Contains("DOĞALGAZ") || text.Contains("DOGALGAZ") || text.Contains("İGDAŞ")) return "Doğalgaz";
        if (text.Contains("ASANSÖR") || text.Contains("ASANSOR")) return "Asansör Bakımı";
        if (text.Contains("TEMİZLİK") || text.Contains("TEMIZLIK")) return "Temizlik";
        if (text.Contains("GÜVENLİK") || text.Contains("GUVENLIK")) return "Güvenlik";
        if (text.Contains("BAHÇE") || text.Contains("PEYZAJ")) return "Bahçe & Peyzaj";
        return "Genel Gider";
    }

    private static bool TryParseDate(string raw, out DateOnly date)
    {
        string[] formats = ["yyyy-MM-dd", "dd.MM.yyyy", "dd/MM/yyyy", "d.M.yyyy"];
        return DateOnly.TryParseExact(raw.Trim(), formats, CultureInfo.InvariantCulture, DateTimeStyles.None, out date);
    }

    private static bool TryParseAmount(string raw, out long signedMinorUnits)
    {
        signedMinorUnits = 0;
        var cleaned = raw.Replace("₺", "").Replace("TL", "", StringComparison.OrdinalIgnoreCase).Replace(" ", "").Trim();
        if (cleaned.Contains(',') && !cleaned.Contains('.'))
            cleaned = cleaned.Replace(',', '.');
        else if (cleaned.Contains(',') && cleaned.Contains('.'))
        {
            if (cleaned.LastIndexOf(',') > cleaned.LastIndexOf('.'))
                cleaned = cleaned.Replace(".", "").Replace(',', '.');
            else
                cleaned = cleaned.Replace(",", "");
        }

        if (!decimal.TryParse(cleaned, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var dec))
            return false;

        signedMinorUnits = (long)Math.Round(dec * 100m, 0, MidpointRounding.AwayFromZero);
        return true;
    }
}
