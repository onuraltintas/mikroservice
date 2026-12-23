namespace CourseManagement.Domain;

public sealed record CollectionPayment(Guid Id, DateTimeOffset ReceivedAt, PaymentMethod Method, decimal Amount);
public sealed record CollectionShare(Guid PaymentId, Guid CourseId, string CourseName, decimal Amount);
/// <summary>Collected and reversed are kept apart; a reversal counts on the day it was made, so Net matches the payment list.</summary>
public sealed record CollectionTotal(string Key, string Name, decimal Collected, decimal Reversed)
{
    public decimal Net => Collected - Reversed;
}
public sealed record CollectionBreakdown(CollectionTotal Total, IReadOnlyList<CollectionTotal> ByMonth,
    IReadOnlyList<CollectionTotal> ByMethod, IReadOnlyList<CollectionTotal> ByCourse);

/// <summary>Totals of the detailed collections report (23.12.2026). A payment reaches a course through the installments it paid.</summary>
public static class CollectionReport
{
    /// <summary>The key of money that was not matched to an installment.</summary>
    public const string Unallocated = "";

    public static CollectionBreakdown Build(IReadOnlyCollection<CollectionPayment> payments, IReadOnlyCollection<CollectionShare> shares)
    {
        var shared = shares.GroupBy(item => item.PaymentId).ToDictionary(group => group.Key, group => group.Sum(item => item.Amount));
        var known = payments.Select(item => item.Id).ToHashSet();
        var byCourse = shares.Where(item => known.Contains(item.PaymentId))
            .Select(item => (Key: item.CourseId.ToString(), Name: item.CourseName, item.Amount))
            .Concat(payments.Select(item => (Key: Unallocated, Name: Unallocated, Amount: item.Amount - shared.GetValueOrDefault(item.Id)))
                .Where(item => item.Amount != 0m));
        return new CollectionBreakdown(
            Sum(Unallocated, Unallocated, payments.Select(item => item.Amount)),
            Totals(payments.Select(item => (Month(item.ReceivedAt), Month(item.ReceivedAt), item.Amount)))
                .OrderBy(item => item.Key, StringComparer.Ordinal).ToArray(),
            Totals(payments.Select(item => (item.Method.ToString(), item.Method.ToString(), item.Amount)))
                .OrderBy(item => item.Key, StringComparer.Ordinal).ToArray(),
            Totals(byCourse).OrderBy(item => item.Key == Unallocated).ThenByDescending(item => item.Net)
                .ThenBy(item => item.Name, StringComparer.Ordinal).ToArray());
    }

    private static string Month(DateTimeOffset at) =>
        TimeZoneInfo.ConvertTime(at, CourseManagementTime.Turkey).ToString("yyyy-MM", System.Globalization.CultureInfo.InvariantCulture);

    private static IEnumerable<CollectionTotal> Totals(IEnumerable<(string Key, string Name, decimal Amount)> rows) =>
        rows.GroupBy(item => item.Key).Select(group => Sum(group.Key, group.First().Name, group.Select(item => item.Amount)));

    private static CollectionTotal Sum(string key, string name, IEnumerable<decimal> amounts)
    {
        var values = amounts.ToArray();
        return new CollectionTotal(key, name, values.Where(item => item > 0m).Sum(), -values.Where(item => item < 0m).Sum());
    }
}
