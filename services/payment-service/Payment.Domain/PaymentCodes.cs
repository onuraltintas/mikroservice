using System.Security.Cryptography;
using System.Text.RegularExpressions;

namespace Payment.Domain;

/// <summary>
/// Codes a payer writes into a transfer description (Site Takip "OST-7K4Q2M", Billing "EDU-…"). People type them with a
/// space, without the dash or in lower case; letters outside the alphabet never match.
/// </summary>
public static class PaymentCodes
{
    public const string Alphabet = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";
    public const int Length = 6;

    public static bool IsValidPrefix(string? prefix) => prefix is { Length: >= 2 and <= 5 } && prefix.All(c => c is >= 'A' and <= 'Z');

    public static string New(string prefix)
    {
        if (!IsValidPrefix(prefix)) throw new ArgumentException("The prefix is 2-5 capital letters.", nameof(prefix));
        return $"{prefix}-{RandomNumberGenerator.GetString(Alphabet, Length)}";
    }

    /// <summary>Billing's codes leave out L as well ("23456789ABCDEFGHJKMNPQRSTUVWXYZ"): it passes its own alphabet.</summary>
    public static bool IsValidAlphabet(string? alphabet) => alphabet is { Length: >= 10 and <= 36 } && alphabet.All(c => c is >= 'A' and <= 'Z' or >= '0' and <= '9');

    public static string? Find(string? text, string prefix, string? alphabet = null)
    {
        alphabet ??= Alphabet;
        if (string.IsNullOrWhiteSpace(text) || !IsValidPrefix(prefix) || !IsValidAlphabet(alphabet)) return null;
        var match = Regex.Match(text.ToUpperInvariant(), $@"(?<![A-Z0-9]){prefix}[\s\-_.]{{0,3}}([{alphabet}]{{{Length}}})(?![A-Z0-9])", RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(100));
        return match.Success ? $"{prefix}-{match.Groups[1].Value}" : null;
    }
}
