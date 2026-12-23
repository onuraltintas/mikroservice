using CourseManagement.Domain;

namespace CourseManagement.Application.UnitTests;

public sealed class TeacherPayTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 23, 9, 0, 0, TimeSpan.Zero);
    private static readonly DateOnly December = new(2026, 12, 1);

    private static TeacherPayRule Rule(TeacherPayKind kind, decimal rate, string from = "2026-12-01") =>
        TeacherPayRule.Create(Guid.NewGuid(), Guid.NewGuid(), kind, rate, DateOnly.Parse(from), Now);
    private static TaughtLesson Lesson(string startsAt, int minutes = 60) =>
        new(DateTimeOffset.Parse(startsAt), DateTimeOffset.Parse(startsAt).AddMinutes(minutes));
    private static decimal[] Amounts(TeacherPayRule[] rules, TaughtLesson[]? lessons = null, CollectedShare[]? shares = null) =>
        TeacherPay.ForMonth(December, rules, lessons ?? [], shares ?? []).Select(item => item.Amount).ToArray();

    [Fact]
    public void Lessons_and_hours_are_paid_by_what_was_held()
    {
        TaughtLesson[] lessons = [Lesson("2026-12-02T10:00:00+03:00", 90), Lesson("2026-12-09T10:00:00+03:00", 40)];
        Assert.Equal([800m], Amounts([Rule(TeacherPayKind.PerLesson, 400m)], lessons));
        Assert.Equal([1083.33m], Amounts([Rule(TeacherPayKind.PerHour, 500m)], lessons));
    }

    [Fact]
    public void A_percentage_counts_collected_money_and_a_reversal_takes_it_back()
    {
        CollectedShare[] shares = [new(Now, 1000m), new(Now, -250m)];
        Assert.Equal([300m], Amounts([Rule(TeacherPayKind.Percent, 40m)], shares: shares));
    }

    [Fact]
    public void A_new_rule_takes_over_on_its_day_in_Turkiye()
    {
        // 14 December 21:30 UTC is already the 15th in Türkiye.
        TaughtLesson[] lessons = [Lesson("2026-12-14T10:00:00Z"), Lesson("2026-12-14T21:30:00Z")];
        Assert.Equal([100m, 300m], Amounts([Rule(TeacherPayKind.PerLesson, 300m, "2026-12-15"), Rule(TeacherPayKind.PerLesson, 100m, "2026-01-01")], lessons));
    }

    [Fact]
    public void A_monthly_pay_is_whole_for_a_month_and_by_days_when_it_starts_or_stops_inside_it()
    {
        Assert.Equal([31000m], Amounts([Rule(TeacherPayKind.Monthly, 31000m, "2026-09-01")]));
        Assert.Equal([10000m], Amounts([Rule(TeacherPayKind.Monthly, 31000m, "2026-09-01"), Rule(TeacherPayKind.None, 0m, "2026-12-11")]));
        Assert.Empty(Amounts([Rule(TeacherPayKind.Monthly, 31000m, "2027-01-01")]));
        Assert.Empty(Amounts([]));
    }

    [Fact]
    public void Unusable_rules_are_refused()
    {
        Assert.Throws<ArgumentException>(() => Rule(TeacherPayKind.Percent, 100.01m));
        Assert.Throws<ArgumentException>(() => Rule(TeacherPayKind.PerLesson, 0m));
        Assert.Throws<ArgumentException>(() => Rule(TeacherPayKind.PerHour, 1.005m));
        Assert.Throws<ArgumentException>(() => Rule(TeacherPayKind.None, 5m));
        Assert.Throws<ArgumentException>(() => Rule((TeacherPayKind)9, 5m));
    }

    [Theory]
    [InlineData(100, 3)]
    [InlineData(-100, 3)]
    [InlineData(0.01, 2)]
    public void Money_split_over_teachers_adds_up(double amount, int teachers)
    {
        var parts = TeacherPay.Split((decimal)amount, Enumerable.Range(0, teachers).Select(_ => Guid.NewGuid()));
        Assert.Equal(teachers, parts.Count);
        Assert.Equal((decimal)amount, parts.Sum(item => item.Amount));
        Assert.True(parts.Max(item => item.Amount) - parts.Min(item => item.Amount) <= 0.01m);
        Assert.Empty(TeacherPay.Split(5m, []));
    }

    [Fact]
    public void A_payment_to_a_teacher_is_a_salary_and_stays_one()
    {
        var payment = Expense.CreateTeacherPayment(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), new DateOnly(2026, 11, 1), 500m, December, Now);
        Assert.Equal((ExpenseCategory.Salary, new DateOnly(2026, 11, 1)), (payment.Category, payment.PayMonth!.Value));
        payment.Update(ExpenseCategory.Salary, 600m, December, "Elden");
        Assert.Throws<InvalidOperationException>(() => payment.Update(ExpenseCategory.Rent, 600m, December, null));
    }
}
