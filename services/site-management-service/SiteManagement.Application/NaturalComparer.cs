using System.Globalization;

namespace SiteManagement.Application;

/// <summary>
/// 07.12.2026: unit numbers and block names in the order people count them: "H-9" before "H-10", "2" before "12A",
/// "B Blok" before "C Blok". Runs of digits compare as numbers, the rest as Turkish text ignoring case.
/// </summary>
public sealed class NaturalComparer : IComparer<string?>
{
    public static readonly NaturalComparer Instance = new();
    private static readonly CompareInfo Turkish = CultureInfo.GetCultureInfo("tr-TR").CompareInfo;

    public int Compare(string? x, string? y)
    {
        if (ReferenceEquals(x, y)) return 0;
        if (x is null) return -1;
        if (y is null) return 1;
        int i = 0, j = 0;
        while (i < x.Length && j < y.Length)
        {
            bool xd = char.IsAsciiDigit(x[i]), yd = char.IsAsciiDigit(y[j]);
            int si = i, sj = j;
            while (i < x.Length && char.IsAsciiDigit(x[i]) == xd) i++;
            while (j < y.Length && char.IsAsciiDigit(y[j]) == yd) j++;
            int c;
            if (xd && yd)
            {
                var a = x.AsSpan(si, i - si).TrimStart('0');
                var b = y.AsSpan(sj, j - sj).TrimStart('0');
                c = a.Length != b.Length ? a.Length.CompareTo(b.Length) : a.SequenceCompareTo(b);
            }
            else c = Turkish.Compare(x, si, i - si, y, sj, j - sj, CompareOptions.IgnoreCase);
            if (c != 0) return c;
        }
        var rest = (x.Length - i).CompareTo(y.Length - j);
        return rest != 0 ? rest : string.CompareOrdinal(x, y);
    }
}
