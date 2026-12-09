using System.Globalization;
using System.Text.RegularExpressions;

namespace Ai.Application;

/// <summary>
/// ADR-005 decision 3: personal details are replaced before a student's words leave our own server, and before an
/// editor reads them. Patterns catch what has a shape (phone, e-mail, identity and bank numbers, links); the caller
/// names what has none (the student's own name, school, city). It lowers the risk; it does not make text anonymous.
/// </summary>
public static partial class PiiMasker
{
    [GeneratedRegex(@"[A-Za-z0-9._%+-]+@[A-Za-z0-9.-]+\.[A-Za-z]{2,}")]
    private static partial Regex Email();

    [GeneratedRegex(@"\bTR\d{2}(?:\s?\d{4}){5}\s?\d{2}\b", RegexOptions.IgnoreCase)]
    private static partial Regex Iban();

    [GeneratedRegex(@"(?<!\d)(?:\+?90[\s.-]?|0)?\(?5\d{2}\)?[\s.-]?\d{3}[\s.-]?\d{2}[\s.-]?\d{2}(?!\d)")]
    private static partial Regex Phone();

    [GeneratedRegex(@"(?<!\d)[1-9]\d{10}(?!\d)")]
    private static partial Regex NationalId();

    [GeneratedRegex(@"https?://\S+|www\.\S+", RegexOptions.IgnoreCase)]
    private static partial Regex Link();

    public static string Mask(string? text, IReadOnlyList<string>? terms = null)
    {
        if (string.IsNullOrEmpty(text)) return "";
        var masked = Email().Replace(text, "[e-posta]");
        masked = Link().Replace(masked, "[bağlantı]");
        masked = Iban().Replace(masked, "[IBAN]");
        masked = Phone().Replace(masked, "[telefon]");
        masked = NationalId().Replace(masked, "[kimlik no]");
        // Longest first, so "Ayşe Nur Yılmaz" goes before "Ayşe"; whole words only, Turkish case rules.
        foreach (var term in (terms ?? []).Select(term => term?.Trim() ?? "").Where(term => term.Length >= 2).Distinct().OrderByDescending(term => term.Length).Take(50))
            masked = ReplaceWord(masked, term);
        return masked;
    }

    private static string ReplaceWord(string text, string term)
    {
        var culture = CultureInfo.GetCultureInfo("tr-TR");
        var (lowerText, lowerTerm) = (text.ToLower(culture), term.ToLower(culture));
        // Turkish lower-casing can change length ("İ" → "i̇" does not, but be safe): fall back to an ordinal search.
        if (lowerText.Length != text.Length) return text.Replace(term, "[ad]", StringComparison.OrdinalIgnoreCase);
        var result = new System.Text.StringBuilder();
        var at = 0;
        while (at < text.Length)
        {
            var found = lowerText.IndexOf(lowerTerm, at, StringComparison.Ordinal);
            if (found < 0) break;
            var end = found + lowerTerm.Length;
            // "Ali" is masked in "Ali'nin" and "Ali," but not inside "Kalite".
            var whole = (found == 0 || !char.IsLetterOrDigit(text[found - 1])) && (end == text.Length || !char.IsLetterOrDigit(text[end]) || IsSuffixStart(text, end));
            result.Append(text, at, found - at).Append(whole ? "[ad]" : text[found..end]);
            at = end;
        }
        return result.Append(text, at, text.Length - at).ToString();
    }

    /// <summary>Turkish suffixes follow a proper name after an apostrophe; without one the word is another word.</summary>
    private static bool IsSuffixStart(string text, int index) => text[index] is '\'' or '’';
}
