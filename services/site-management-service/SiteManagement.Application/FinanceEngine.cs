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
}
