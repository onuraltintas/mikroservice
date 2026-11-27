using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using SiteManagement.Domain;

namespace SiteManagement.Application;

public static class FinanceDistributionEngine
{
    public sealed record UnitWeightInput(
        Guid UnitId,
        string BlockName,
        string UnitNumber,
        decimal AreaSquareMeters,
        decimal LandShareRatio,
        Guid? OwnerOccupancyId,
        string? OwnerName,
        Guid? TenantOccupancyId,
        string? TenantName);

    /// <summary>
    /// Toplam tutarı kuruş kaybı olmadan (remainder kuruşları sırayla dağıtarak) dairelere paylaştırır.
    /// Demirbaş (Capital) giderleri KMK gereği yalnızca Kat Malikine yazılır.
    /// </summary>
    public static AssessmentPreviewResult CalculateDistribution(
        ChargeScope scope,
        AssessmentDistributionMethod method,
        long totalOrPerUnitMinorUnits,
        IReadOnlyList<UnitWeightInput> units)
    {
        if (units.Count == 0 || totalOrPerUnitMinorUnits <= 0)
            return new AssessmentPreviewResult(scope, method, 0, 0, []);

        var amounts = new long[units.Count];
        if (method == AssessmentDistributionMethod.FixedPerUnit)
        {
            for (var i = 0; i < units.Count; i++)
                amounts[i] = totalOrPerUnitMinorUnits;
        }
        else
        {
            var weights = method switch
            {
                AssessmentDistributionMethod.LandShare => units.Select(u => u.LandShareRatio > 0 ? u.LandShareRatio : 1m).ToArray(),
                AssessmentDistributionMethod.SquareMeters => units.Select(u => u.AreaSquareMeters > 0 ? u.AreaSquareMeters : 1m).ToArray(),
                _ => units.Select(_ => 1m).ToArray()
            };

            var totalWeight = weights.Sum();
            long allocated = 0;
            for (var i = 0; i < units.Count; i++)
            {
                var share = (long)Math.Floor(totalOrPerUnitMinorUnits * (weights[i] / totalWeight));
                amounts[i] = share;
                allocated += share;
            }

            // Kalan kuruşları (remainder) ilk dairelerden başlayarak +1 kuruş olarak dağıt (toplam tam tutsun)
            var remainder = totalOrPerUnitMinorUnits - allocated;
            for (var i = 0; i < remainder; i++)
                amounts[i % units.Count] += 1;
        }

        var items = new List<AssessmentUnitPreviewItem>(units.Count);
        for (var i = 0; i < units.Count; i++)
        {
            var u = units[i];
            Guid? targetOccId;
            string targetName;
            OccupancyRole? targetRole;

            if (scope == ChargeScope.Capital)
            {
                // KMK: Demirbaş / yatırım gideri yalnızca Kat Malikine yazılır
                targetOccId = u.OwnerOccupancyId;
                targetName = u.OwnerName ?? "Kat Maliki Tanımsız";
                targetRole = OccupancyRole.Owner;
            }
            else if (u.TenantOccupancyId.HasValue)
            {
                targetOccId = u.TenantOccupancyId;
                targetName = u.TenantName ?? "Kiracı";
                targetRole = OccupancyRole.Tenant;
            }
            else
            {
                targetOccId = u.OwnerOccupancyId;
                targetName = u.OwnerName ?? "Malik Tanımsız";
                targetRole = u.OwnerOccupancyId.HasValue ? OccupancyRole.Owner : null;
            }

            items.Add(new AssessmentUnitPreviewItem(
                u.UnitId, u.BlockName, u.UnitNumber, targetOccId, targetName, targetRole, amounts[i]));
        }

        return new AssessmentPreviewResult(scope, method, amounts.Sum(), items.Count, items);
    }

    /// <summary>
    /// KMK m.20 bileşik faizsiz gecikme tazminatı hesaplaması (varsayılan aylık %5, gün bazlı oransal).
    /// </summary>
    public static long CalculateSimpleLateFeeMinorUnits(long principalMinorUnits, decimal monthlyPercent, int overdueDays)
    {
        if (principalMinorUnits <= 0 || monthlyPercent <= 0 || overdueDays <= 0)
            return 0;

        var fee = principalMinorUnits * (monthlyPercent / 100m) * (overdueDays / 30m);
        return (long)Math.Round(fee, 0, MidpointRounding.AwayFromZero);
    }
}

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
