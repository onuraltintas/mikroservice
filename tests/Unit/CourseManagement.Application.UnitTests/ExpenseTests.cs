using CourseManagement.Domain;

namespace CourseManagement.Application.UnitTests;

public sealed class ExpenseTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 23, 9, 0, 0, TimeSpan.Zero);

    private static IReadOnlyList<Expense> Create(decimal amount = 100m, int months = 1, string day = "2026-12-01", string? text = null) =>
        Expense.Create(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), ExpenseCategory.Rent, amount, DateOnly.Parse(day), text, months, Now);

    [Fact]
    public void A_monthly_expense_is_one_record_a_month_and_keeps_the_day_where_it_exists()
    {
        var rows = Create(months: 4, day: "2026-12-31", text: " Kira ");
        Assert.Equal(["2026-12-31", "2027-01-31", "2027-02-28", "2027-03-31"], rows.Select(item => item.SpentOn.ToString("yyyy-MM-dd")));
        Assert.All(rows, item => Assert.Equal(rows[0].Id, item.SeriesId));
        Assert.Equal(4, rows.Select(item => item.Id).Distinct().Count());
        Assert.Equal("Kira", rows[0].Description);
        Assert.Null(Create()[0].SeriesId);
    }

    [Fact]
    public void Unusable_values_are_refused_and_a_cancelled_expense_stays_as_it_was()
    {
        Assert.Throws<ArgumentException>(() => Create(0m));
        Assert.Throws<ArgumentException>(() => Create(1.005m));
        Assert.Throws<ArgumentException>(() => Create(text: new string('a', 201)));
        Assert.Throws<ArgumentOutOfRangeException>(() => Create(months: 25));
        var expense = Create()[0];
        expense.Cancel(Now);
        expense.Cancel(Now.AddDays(1));
        Assert.Equal(Now, expense.CancelledAt);
        Assert.Throws<InvalidOperationException>(() => expense.Update(ExpenseCategory.Tax, 5m, new DateOnly(2026, 12, 2), null));
    }

    [Fact]
    public void Net_income_is_collections_less_expenses_for_each_month()
    {
        CollectionPayment Paid(string at, decimal amount) => new(Guid.NewGuid(), DateTimeOffset.Parse(at), PaymentMethod.Cash, amount);
        var report = ProfitReport.Build([Paid("2026-11-10T09:00:00Z", 1000m), Paid("2026-11-30T22:00:00Z", 300m), Paid("2026-12-05T09:00:00Z", -100m)],
            [new(ExpenseCategory.Rent, new DateOnly(2026, 11, 1), 400m), new(ExpenseCategory.Rent, new DateOnly(2027, 1, 1), 400m),
                new(ExpenseCategory.Tax, new DateOnly(2026, 11, 30), 50m)]);
        // 30 November 22:00 UTC is already 1 December in Türkiye.
        Assert.Equal([("2026-11", 550m), ("2026-12", 200m), ("2027-01", -400m)], report.ByMonth.Select(item => (item.Month, item.Net)));
        Assert.Equal((1200m, 850m, 350m), (report.Income, report.Expense, report.Net));
        Assert.Equal([("Rent", 800m), ("Tax", 50m)], report.ByCategory.Select(item => (item.Category, item.Amount)));
    }
}
