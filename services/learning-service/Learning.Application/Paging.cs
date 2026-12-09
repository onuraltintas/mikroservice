namespace Learning.Application;

/// <summary>One page of a list and how many rows the filters match in all.</summary>
public sealed record Paged<T>(IReadOnlyList<T> Items, int Total, int Page, int PageSize);

public static class Paging
{
    public const int DefaultSize = 20;
    public const int MaxSize = 100;

    public static (int Page, int Size) Clamp(int? page, int? pageSize) => (Math.Max(1, page ?? 1), Math.Clamp(pageSize ?? DefaultSize, 1, MaxSize));

    /// <summary>
    /// A "contains" pattern for ILIKE from what the user typed (wildcards escaped); null when there is nothing to search.
    /// Turkish İ, I and ı are folded to i, so "ışık" finds "Işık": the searched column is folded the same way in the query
    /// (<c>.Replace("İ", "i").Replace("I", "i").Replace("ı", "i")</c>).
    /// </summary>
    public static string? Pattern(string? search)
    {
        var text = (search ?? "").Trim();
        if (text.Length == 0) return null;
        if (text.Length > 100) text = text[..100];
        text = text.Replace("İ", "i").Replace("I", "i").Replace("ı", "i");
        return "%" + text.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_") + "%";
    }
}
