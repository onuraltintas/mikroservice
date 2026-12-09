namespace Billing.Infrastructure;

/// <summary>
/// maxöğren packages (ADR-004, prices approved by the user on 09.12.2026: at least %25 under the 2026 market, a year,
/// taxes included, no trial). The migration adds them inactive; the admin opens the ones whose content is ready.
/// </summary>
public static class LearningCatalog
{
    public sealed record EntitlementSeed(string Id, string Key, string Name);

    public sealed record PlanSeed(string Id, string Name, string Description, Domain.BuyerType BuyerType, decimal Price,
        int DurationDays, int? SeatCount, decimal? ExtraSeatPrice, int SortOrder, string[] Features, string[] EntitlementKeys);

    public static readonly EntitlementSeed[] Entitlements =
    [
        new("b1120000-0000-4000-8000-000000000008", "learning.okul-5", "maxöğren 5. sınıf"),
        new("b1120000-0000-4000-8000-000000000009", "learning.okul-6", "maxöğren 6. sınıf"),
        new("b1120000-0000-4000-8000-00000000000a", "learning.okul-7", "maxöğren 7. sınıf"),
        new("b1120000-0000-4000-8000-00000000000b", "learning.okul-8", "maxöğren 8. sınıf"),
        new("b1120000-0000-4000-8000-00000000000c", "learning.okul-9", "maxöğren 9. sınıf"),
        new("b1120000-0000-4000-8000-00000000000d", "learning.okul-10", "maxöğren 10. sınıf"),
        new("b1120000-0000-4000-8000-00000000000e", "learning.okul-11", "maxöğren 11. sınıf"),
        new("b1120000-0000-4000-8000-00000000000f", "learning.okul-12", "maxöğren 12. sınıf"),
        new("b1120000-0000-4000-8000-000000000010", "learning.lgs", "maxöğren LGS"),
        new("b1120000-0000-4000-8000-000000000011", "learning.yks-tyt", "maxöğren TYT"),
        new("b1120000-0000-4000-8000-000000000012", "learning.yks-ayt", "maxöğren AYT"),
        new("b1120000-0000-4000-8000-000000000013", "learning.ydt", "maxöğren YDT"),
        new("b1120000-0000-4000-8000-000000000014", "learning.kurum-icerigi", "maxöğren öğretmen ve kurum içeriği")
    ];

    /// <summary>Every exam and grade: what a seat of a teacher, kurs or kurum plan opens.</summary>
    public static readonly string[] AllContent = Entitlements.Select(item => item.Key).ToArray();

    private static readonly string[] Common =
        ["Konu anlatım videoları, özetler ve etkileşimli etkinlikler", "Konu testleri ve çıkmış sorular", "Raporlar ve veli takibi"];

    public static readonly PlanSeed[] Plans = BuildPlans();

    private static PlanSeed[] BuildPlans()
    {
        var plans = new List<PlanSeed>();
        var sort = 500;
        void Individual(string suffix, string name, decimal price, params string[] keys) =>
            plans.Add(new($"b1150005-0000-4000-8000-0000000000{suffix}", name, $"{name}: bir yıl boyunca bütün dersler.",
                Domain.BuyerType.Individual, price, 365, null, null, sort++, Common, keys));

        Individual("01", "maxöğren 5. sınıf", 6_749m, "learning.okul-5");
        Individual("02", "maxöğren 6. sınıf", 6_749m, "learning.okul-6");
        Individual("03", "maxöğren 7. sınıf", 6_749m, "learning.okul-7");
        Individual("04", "maxöğren LGS", 11_999m, "learning.okul-8", "learning.lgs");
        Individual("05", "maxöğren 9. sınıf", 20_999m, "learning.okul-9");
        Individual("06", "maxöğren 10. sınıf", 20_999m, "learning.okul-10");
        Individual("07", "maxöğren 11. sınıf", 20_999m, "learning.okul-11");
        Individual("08", "maxöğren TYT", 20_999m, "learning.yks-tyt");
        Individual("09", "maxöğren TYT ve AYT", 29_999m, "learning.okul-12", "learning.yks-tyt", "learning.yks-ayt");
        Individual("10", "maxöğren YDT", 19_999m, "learning.ydt");

        // Seat plans: the yearly price; three months cost 0,375 of it. An extra seat costs the per-student price.
        (int Seats, decimal Year, bool Teacher, bool Institution)[] tiers =
        [
            (5, 11_990m, true, false), (10, 21_990m, true, false), (25, 49_990m, true, true),
            (50, 89_990m, false, true), (100, 159_990m, false, true), (200, 279_990m, false, true), (500, 599_990m, false, true)
        ];
        var index = 0x20;
        foreach (var buyer in new[] { Domain.BuyerType.Teacher, Domain.BuyerType.Institution })
        {
            foreach (var tier in tiers.Where(item => buyer == Domain.BuyerType.Teacher ? item.Teacher : item.Institution))
            {
                foreach (var (days, factor, label) in new[] { (365, 1m, "1 yıl"), (90, 0.375m, "3 ay") })
                {
                    var price = Math.Ceiling(tier.Year * factor);
                    var who = buyer == Domain.BuyerType.Teacher ? "Öğretmen" : "Kurs ve kurum";
                    plans.Add(new($"b1150005-0000-4000-8000-0000000000{index++:x2}", $"maxöğren {who} {tier.Seats} öğrenci ({label})",
                        $"{tier.Seats} öğrenci için {label} maxöğren: bütün sınavlar ve sınıflar, ödev ve sınıf raporu.",
                        buyer, price, days, tier.Seats, Math.Round(price / tier.Seats, 0, MidpointRounding.AwayFromZero), sort++,
                        [.. Common, "Ödev verme ve sınıf raporu", "Kendi içeriğinizi öğrencilerinize açma"], AllContent));
                }
            }
        }

        plans.Add(new("b1150005-0000-4000-8000-000000000040", "maxöğren kurum içeriği (öğrenci başına)",
            "Yalnız kurumun ve öğretmenlerinin kendi içeriği; platform içeriği yok. Öğrenci başına yıllık.",
            Domain.BuyerType.Institution, 399m, 365, 1, 399m, sort++,
            ["Kurum ve öğretmen içeriğini öğrencilere açma", "Ödev verme ve sınıf raporu"], ["learning.kurum-icerigi"]));
        return plans.ToArray();
    }

    /// <summary>A stable id for a plan's entitlement row, so the migration can be rolled back exactly.</summary>
    public static Guid PlanEntitlementId(PlanSeed plan, int index) =>
        Guid.Parse($"b1160005-{plan.Id[^4..]}-4000-8000-{index:x12}");
}
