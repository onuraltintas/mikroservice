namespace CourseManagement.Domain;

/// <summary>None stops the pay from its first day on.</summary>
public enum TeacherPayKind { None = 0, PerLesson = 1, PerHour = 2, Percent = 3, Monthly = 4 }

/// <summary>How a teacher is paid from a day on (user decisions, 23.12.2026). The latest rule that has started is in force.</summary>
public sealed class TeacherPayRule
{
    private TeacherPayRule() { }

    public Guid Id { get; private set; }
    public Guid WorkspaceId { get; private set; }
    public Guid TeacherUserId { get; private set; }
    public TeacherPayKind Kind { get; private set; }
    /// <summary>TL for a lesson, an hour or a month; for Percent the share of the money collected.</summary>
    public decimal Rate { get; private set; }
    public DateOnly StartsOn { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }

    public static TeacherPayRule Create(Guid workspaceId, Guid teacherUserId, TeacherPayKind kind, decimal rate, DateOnly startsOn, DateTimeOffset now)
    {
        if (workspaceId == Guid.Empty || teacherUserId == Guid.Empty) throw new ArgumentException("Pay rule identifiers are required.");
        var rule = new TeacherPayRule { Id = Guid.NewGuid(), WorkspaceId = workspaceId, TeacherUserId = teacherUserId, StartsOn = startsOn, CreatedAt = now.ToUniversalTime() };
        rule.Change(kind, rate);
        return rule;
    }

    public void Change(TeacherPayKind kind, decimal rate)
    {
        if (!IsValid(kind, rate, StartsOn)) throw new ArgumentException("The pay rule is not valid.");
        (Kind, Rate) = (kind, rate);
    }

    public static bool IsValid(TeacherPayKind kind, decimal rate, DateOnly startsOn) => Enum.IsDefined(kind)
        && decimal.Round(rate, 2) == rate && startsOn.Year is >= 2000 and <= 2100
        && (kind == TeacherPayKind.None ? rate == 0m : rate > 0m && rate <= (kind == TeacherPayKind.Percent ? 100m : 9_999_999.99m));
}

/// <summary>
/// The part of a payment that belongs to a teacher's students. It is written with the payment, so a later change of group
/// or teacher does not move money already collected to someone else. A reversal carries the same parts, negative.
/// </summary>
public sealed class PaymentTeacherShare
{
    private PaymentTeacherShare() { }

    public Guid Id { get; private set; }
    public Guid WorkspaceId { get; private set; }
    public Guid PaymentId { get; private set; }
    public Guid TeacherUserId { get; private set; }
    public decimal Amount { get; private set; }

    public static PaymentTeacherShare Create(Guid workspaceId, Guid paymentId, Guid teacherUserId, decimal amount)
    {
        if (workspaceId == Guid.Empty || paymentId == Guid.Empty || teacherUserId == Guid.Empty)
            throw new ArgumentException("Share identifiers are required.");
        return new PaymentTeacherShare { Id = Guid.NewGuid(), WorkspaceId = workspaceId, PaymentId = paymentId, TeacherUserId = teacherUserId, Amount = amount };
    }
}

public sealed record TaughtLesson(DateTimeOffset StartsAt, DateTimeOffset EndsAt);
public sealed record CollectedShare(DateTimeOffset ReceivedAt, decimal Amount);
/// <summary>Quantity: lessons, hours, the money collected, or the days of the month the monthly pay was in force.</summary>
public sealed record TeacherPayLine(TeacherPayKind Kind, decimal Rate, decimal Quantity, decimal Amount);

/// <summary>What a teacher earned in a month. Lessons are the completed ones: held is paid, even if no student came.</summary>
public static class TeacherPay
{
    public static IReadOnlyList<TeacherPayLine> ForMonth(DateOnly month, IReadOnlyCollection<TeacherPayRule> rules,
        IReadOnlyCollection<TaughtLesson> lessons, IReadOnlyCollection<CollectedShare> shares)
    {
        var first = new DateOnly(month.Year, month.Month, 1);
        var days = Enumerable.Range(0, DateTime.DaysInMonth(month.Year, month.Month)).Select(first.AddDays)
            .Select(day => (Day: day, Rule: RuleOn(rules, day))).ToDictionary(item => item.Day, item => item.Rule);
        decimal InForce<T>(TeacherPayRule rule, IEnumerable<T> items, Func<T, DateTimeOffset> at, Func<T, decimal> value) =>
            items.Where(item => days.GetValueOrDefault(DayOf(at(item))) == rule).Sum(value);
        return days.Values.OfType<TeacherPayRule>().Distinct().Where(rule => rule.Kind != TeacherPayKind.None).OrderBy(rule => rule.StartsOn)
            .Select(rule =>
            {
                var quantity = rule.Kind switch
                {
                    TeacherPayKind.PerLesson => InForce(rule, lessons, item => item.StartsAt, _ => 1m),
                    TeacherPayKind.PerHour => InForce(rule, lessons, item => item.StartsAt, item => (decimal)(item.EndsAt - item.StartsAt).TotalMinutes) / 60m,
                    TeacherPayKind.Percent => InForce(rule, shares, item => item.ReceivedAt, item => item.Amount),
                    _ => days.Values.Count(item => item == rule)
                };
                var amount = rule.Kind switch
                {
                    TeacherPayKind.Percent => quantity * rule.Rate / 100m,
                    TeacherPayKind.Monthly => quantity * rule.Rate / days.Count,
                    _ => quantity * rule.Rate
                };
                return new TeacherPayLine(rule.Kind, rule.Rate, Money(quantity), Money(amount));
            }).ToArray();
    }

    public static TeacherPayRule? RuleOn(IEnumerable<TeacherPayRule> rules, DateOnly day) =>
        rules.Where(rule => rule.StartsOn <= day).MaxBy(rule => rule.StartsOn);

    /// <summary>Splits money evenly over teachers; the odd cents go to the first ones, so the parts always add up.</summary>
    public static IReadOnlyList<(Guid TeacherUserId, decimal Amount)> Split(decimal amount, IEnumerable<Guid> teachers)
    {
        var list = teachers.Distinct().Order().ToArray();
        if (list.Length == 0) return [];
        var cents = (long)(Math.Abs(amount) * 100m);
        return list.Select((teacher, index) => (teacher, Math.Sign(amount) * (cents / list.Length + (index < cents % list.Length ? 1 : 0)) / 100m)).ToArray();
    }

    public static DateOnly DayOf(DateTimeOffset at) => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(at, CourseManagementTime.Turkey).DateTime);
    private static decimal Money(decimal value) => decimal.Round(value, 2, MidpointRounding.AwayFromZero);
}
