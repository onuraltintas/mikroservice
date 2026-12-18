using System.Globalization;

namespace SiteManagement.Infrastructure;

/// <summary>Shared list paging and Turkish text search (18.12.2026): lists load page by page instead of stopping at a fixed row count.</summary>
public static class Paging
{
    private static readonly CultureInfo Tr = CultureInfo.GetCultureInfo("tr-TR");

    /// <summary>Clamps a requested page: no take means the list's old fixed limit, so older clients see what they saw before.</summary>
    public static (int Skip, int Take) Of(int? skip, int? take, int fallback, int max) =>
        (Math.Max(0, skip ?? 0), Math.Clamp(take ?? fallback, 1, max));

    /// <summary>Case-insensitive Turkish form: "iptal", "İPTAL" and "İptal" compare equal.</summary>
    public static string Fold(string? text) => (text ?? "").Trim().ToUpper(Tr);

    /// <summary>A unit label without spaces and dashes, so "G7", "g-7" and "G Blok G-7" can be matched.</summary>
    public static string Compact(string? text) => new(Fold(text).Where(char.IsLetterOrDigit).ToArray());
}
