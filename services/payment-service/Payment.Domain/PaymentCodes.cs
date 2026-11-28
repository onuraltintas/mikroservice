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

    public static string? Find(string? text, string prefix)
    {
        if (string.IsNullOrWhiteSpace(text) || !IsValidPrefix(prefix)) return null;
        var match = Regex.Match(text.ToUpperInvariant(), $@"(?<![A-Z0-9]){prefix}[\s\-_.]?([{Alphabet}]{{{Length}}})(?![A-Z0-9])", RegexOptions.None, TimeSpan.FromMilliseconds(100));
        return match.Success ? $"{prefix}-{match.Groups[1].Value}" : null;
    }
}
