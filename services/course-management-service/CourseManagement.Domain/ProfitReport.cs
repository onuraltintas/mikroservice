using System.Globalization;

namespace CourseManagement.Domain;

public sealed record ExpenseAmount(ExpenseCategory Category, DateOnly SpentOn, decimal Amount);
public sealed record ProfitMonth(string Month, decimal Income, decimal Expense)
{
    public decimal Net => Income - Expense;
}
public sealed record ExpenseCategoryTotal(string Category, decimal Amount);
public sealed record ProfitBreakdown(decimal Income, decimal Expense, IReadOnlyList<ProfitMonth> ByMonth,
    IReadOnlyList<ExpenseCategoryTotal> ByCategory)
{
    public decimal Net => Income - Expense;
}

/// <summary>Money collected less money spent (23.12.2026). It is cash based: unpaid installments are not income.</summary>
public static class ProfitReport
{
    public static ProfitBreakdown Build(IReadOnlyCollection<CollectionPayment> payments, IReadOnlyCollection<ExpenseAmount> expenses)
    {
        var income = CollectionReport.Build(payments, []).ByMonth.ToDictionary(item => item.Key, item => item.Net);
        var spent = expenses.GroupBy(item => item.SpentOn.ToString("yyyy-MM", CultureInfo.InvariantCulture))
            .ToDictionary(group => group.Key, group => group.Sum(item => item.Amount));
        return new ProfitBreakdown(income.Values.Sum(), spent.Values.Sum(),
            income.Keys.Union(spent.Keys).Order(StringComparer.Ordinal)
                .Select(month => new ProfitMonth(month, income.GetValueOrDefault(month), spent.GetValueOrDefault(month))).ToArray(),
            expenses.GroupBy(item => item.Category).Select(group => new ExpenseCategoryTotal(group.Key.ToString(), group.Sum(item => item.Amount)))
                .OrderByDescending(item => item.Amount).ThenBy(item => item.Category, StringComparer.Ordinal).ToArray());
    }
}
