using System.Numerics;

namespace Payment.Domain;

/// <summary>Turkish IBAN rules for bank transfers (moved from Site Takip, 28.11.2026).</summary>
public static class Iban
{
    public static string? Normalize(string? iban) =>
        string.IsNullOrWhiteSpace(iban) ? null : new string(iban.Where(char.IsLetterOrDigit).ToArray()).ToUpperInvariant();

    /// <summary>TR + 24 digits with a valid ISO 13616 (mod 97) check.</summary>
    public static bool IsValidTurkish(string? iban)
    {
        if (iban is null || iban.Length != 26 || !iban.StartsWith("TR", StringComparison.Ordinal) || !iban[2..].All(char.IsDigit)) return false;
        var rearranged = iban[4..] + "2927" + iban[2..4]; // T=29, R=27
        return BigInteger.Parse(rearranged) % 97 == 1;
    }

    private static readonly Dictionary<string, string> Banks = new()
    {
        ["00010"] = "Ziraat Bankası", ["00012"] = "Halkbank", ["00015"] = "VakıfBank", ["00032"] = "TEB", ["00046"] = "Akbank",
        ["00059"] = "Şekerbank", ["00062"] = "Garanti BBVA", ["00064"] = "İş Bankası", ["00067"] = "Yapı Kredi", ["00111"] = "QNB",
        ["00134"] = "DenizBank", ["00205"] = "Kuveyt Türk", ["00206"] = "Türkiye Finans", ["00209"] = "Ziraat Katılım", ["00210"] = "Vakıf Katılım",
        ["00203"] = "Albaraka Türk", ["00123"] = "HSBC", ["00099"] = "ING", ["00146"] = "Odeabank", ["00143"] = "Aktif Bank"
    };

    public static string? Bank(string? iban) => iban is { Length: 26 } && Banks.TryGetValue(iban[4..9], out var bank) ? bank : null;
}
