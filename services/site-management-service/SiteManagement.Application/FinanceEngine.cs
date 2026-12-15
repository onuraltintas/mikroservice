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
    /// <summary>A category from the expense list of the web panel (Elektrik, Su, Doğalgaz…); "Diğer" when nothing fits.</summary>
    public static string SuggestExpenseCategory(string description, string? counterparty)
    {
        var text = " " + Fold($"{description} {counterparty}") + " ";
        bool Has(params string[] words) => words.Any(w => text.Contains(w, StringComparison.Ordinal));
        bool Word(string word) => System.Text.RegularExpressions.Regex.IsMatch(text, $@"\b{word}\b");
        if (Word("SGK") || Has("SOSYAL GUVENLIK")) return "SGK";
        if (Has("ASANSOR")) return "Asansör bakım";
        if (Has("ELEKTRIK", "ENERJI", "BEDAS", "CAMLIBEL")) return "Elektrik";
        if (Has("DOGALGAZ", "DOGAL GAZ", "IGDAS") || Word("GAZ")) return "Doğalgaz";
        if (Word("ISKI") || Word("ASKI") || Has(" SU FATURA", " SU TAHSILAT", " SU IDARESI")) return "Su";
        if (Has("TEMIZLIK")) return "Temizlik";
        if (Has("GUVENLIK")) return "Güvenlik";
        if (Has("BAHCE", "PEYZAJ")) return "Bahçe";
        if (Word("MAAS") || Has("MAAS ", "PERSONEL UCRET")) return "Personel maaş";
        if (Has("SIGORTA")) return "Sigorta";
        if (Has("MASRAF", "KOMISYON", "BSMV", "HESAP ISLETIM")) return "Banka masrafı";
        return "Diğer";
    }

    private static string Fold(string value) => value.ToUpperInvariant()
        .Replace('İ', 'I').Replace('Ş', 'S').Replace('Ğ', 'G').Replace('Ü', 'U').Replace('Ö', 'O').Replace('Ç', 'C').Replace('ı', 'I')
        .Replace("I\u0307", "I");
}
