using CourseManagement.Domain;

namespace CourseManagement.Application.UnitTests;

public sealed class CollectionReportTests
{
    private static readonly Guid Maths = Guid.NewGuid();
    private static readonly Guid Music = Guid.NewGuid();

    [Fact]
    public void Payments_are_split_over_courses_and_the_rest_stays_unallocated()
    {
        var both = Payment("2026-11-10T09:00:00Z", 1000m);
        var free = Payment("2026-12-02T09:00:00Z", 200m, PaymentMethod.BankTransfer);
        var report = CollectionReport.Build([both, free],
            [new(both.Id, Maths, "Matematik", 600m), new(both.Id, Music, "Müzik", 300m), new(Guid.NewGuid(), Maths, "Matematik", 999m)]);

        Assert.Equal(1200m, report.Total.Net);
        Assert.Equal([("Matematik", 600m), ("Müzik", 300m), (CollectionReport.Unallocated, 300m)], report.ByCourse.Select(item => (item.Name, item.Net)));
        Assert.Equal([("2026-11", 1000m), ("2026-12", 200m)], report.ByMonth.Select(item => (item.Key, item.Net)));
        Assert.Equal([("BankTransfer", 200m), ("Cash", 1000m)], report.ByMethod.Select(item => (item.Key, item.Net)));
        Assert.All([report.ByCourse, report.ByMonth, report.ByMethod], rows => Assert.Equal(report.Total.Net, rows.Sum(item => item.Net)));
    }

    [Fact]
    public void A_reversal_is_shown_apart_in_the_month_it_was_made()
    {
        var paid = Payment("2026-11-10T09:00:00Z", 500m);
        var back = Payment("2026-12-03T09:00:00Z", -500m);
        var report = CollectionReport.Build([paid, back],
            [new(paid.Id, Maths, "Matematik", 500m), new(back.Id, Maths, "Matematik", -500m)]);

        Assert.Equal((500m, 500m, 0m), (report.Total.Collected, report.Total.Reversed, report.Total.Net));
        Assert.Equal([("2026-11", 500m), ("2026-12", -500m)], report.ByMonth.Select(item => (item.Key, item.Net)));
        Assert.Equal("Matematik", Assert.Single(report.ByCourse).Name);
    }

    [Fact]
    public void Months_follow_the_Turkish_day_and_no_payment_gives_an_empty_report()
    {
        // 22:30 UTC on 30 November is 1 December in Türkiye.
        Assert.Equal("2026-12", Assert.Single(CollectionReport.Build([Payment("2026-11-30T22:30:00Z", 10m)], []).ByMonth).Key);
        var empty = CollectionReport.Build([], []);
        Assert.Equal(0m, empty.Total.Net);
        Assert.Empty(empty.ByMonth);
        Assert.Empty(empty.ByCourse);
    }

    private static CollectionPayment Payment(string at, decimal amount, PaymentMethod method = PaymentMethod.Cash) =>
        new(Guid.NewGuid(), DateTimeOffset.Parse(at, System.Globalization.CultureInfo.InvariantCulture), method, amount);
}
