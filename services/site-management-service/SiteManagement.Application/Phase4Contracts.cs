using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace SiteManagement.Application;

/// <summary>
/// SWIFT MT940 banka ekstresi çift yönlü ayrıştırıcısı (:61: işlem satırı + :86: açıklama satırı).
/// C = Credit (Gelen Ödeme), D = Debit (Giden Harcama).
/// </summary>
public static partial class Mt940Parser
{
    // Örn: :61:2611261126C1450,00NTRFNONREF veya :61:261125D8420,50NTRF
    [GeneratedRegex(@"^:61:(\d{6})(?:\d{4})?(C|D)([\d,]+)", RegexOptions.Compiled)]
    private static partial Regex Tag61Regex();

    public static IReadOnlyList<BankFeedLineDto> Parse(string mt940Content)
    {
        var results = new List<BankFeedLineDto>();
        if (string.IsNullOrWhiteSpace(mt940Content)) return results;

        var lines = mt940Content.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        for (var i = 0; i < lines.Length; i++)
        {
            var match = Tag61Regex().Match(lines[i]);
            if (!match.Success) continue;

            var yymmdd = match.Groups[1].Value;
            var year = 2000 + int.Parse(yymmdd[..2], CultureInfo.InvariantCulture);
            var month = int.Parse(yymmdd.Substring(2, 2), CultureInfo.InvariantCulture);
            var day = int.Parse(yymmdd.Substring(4, 2), CultureInfo.InvariantCulture);
            var date = new DateOnly(year, month, day);

            var isIncoming = match.Groups[2].Value == "C";
            var amountRaw = match.Groups[3].Value.Replace(',', '.');
            if (!decimal.TryParse(amountRaw, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var dec))
                continue;
            var minorUnits = (long)Math.Round(dec * 100m, 0, MidpointRounding.AwayFromZero);

            var description = "MT940 Banka Hareketi";
            if (i + 1 < lines.Length && lines[i + 1].StartsWith(":86:", StringComparison.Ordinal))
            {
                description = lines[i + 1][4..].Trim();
                i++;
            }

            var hashInput = $"MT940|{date:yyyy-MM-dd}|{(isIncoming ? "+" : "-")}{minorUnits}|{description.ToUpperInvariant()}";
            var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(hashInput)));

            results.Add(new BankFeedLineDto(date, isIncoming, minorUnits, description, null, null, hash));
        }

        return results;
    }
}
