using System.Runtime.CompilerServices;
using Coaching.Domain.Entities;
using Coaching.Infrastructure.Data;
using Shared.Curriculum.Testing;

namespace Coaching.Curriculum.IntegrationTests;

/// <summary>
/// ADR-003 B4b: the curriculum a Koçluk test works with. The curriculum belongs to the curriculum service; Koçluk keeps only
/// student data that names its ids. A test builds its lessons, units, topics, outcomes, estimates and exams here (the same
/// objects as before, never saved into Koçluk's database) and Koçluk reads them through <see cref="Client"/>.
/// <para>
/// A catalog attached to a database (<see cref="For"/>) is what <see cref="CurriculumMirror.ExamsOf"/> serves for that database.
/// B4c moved Koçluk's old tables out of its schema; only tests of old migrations write them (<see cref="LegacyRows"/>).
/// </para>
/// </summary>
public sealed class TestCatalog
{
    private static readonly ConditionalWeakTable<CoachingDbContext, TestCatalog> Attached = new();
    private readonly List<object> items = [];

    public TestCatalog(CoachingDbContext? db = null)
    {
        Db = db;
        Client = new InMemoryCurriculumClient();
        Client.BeforeRead = Refresh;
        if (db is null) return;
        Attached.AddOrUpdate(db, this);
        // The curriculum service's seeded exams (B4c: a Postgres test no longer finds them in Koçluk's tables).
        // A test that adds its own exam with one of these codes replaces the seeded one.
        foreach (var code in new[] { "LGS", "TYT", "AYT", "YDT", "TDP" })
        {
            var exam = StudyCatalogExam.Create(code, code); seeded.Add(exam); items.Add(exam);
        }
    }

    private readonly List<StudyCatalogExam> seeded = [];

    private void Put(object item)
    {
        if (item is StudyCatalogExam exam && seeded.Find(x => x.Code == exam.Code) is { } replaced && !ReferenceEquals(replaced, exam))
        {
            seeded.Remove(replaced); items.Remove(replaced);
        }
        items.Add(item);
    }

    /// <summary>The in-memory curriculum service; every list read sees the catalog as it is now.</summary>
    public InMemoryCurriculumClient Client { get; }

    /// <summary>The database the catalog belongs to (its student data names the catalog's ids).</summary>
    public CoachingDbContext? Db { get; }

    /// <summary>The catalog attached to <paramref name="db"/>, created on first use.</summary>
    public static TestCatalog For(CoachingDbContext db) => Attached.TryGetValue(db, out var catalog) ? catalog : new TestCatalog(db);

    public T Add<T>(T item) where T : class { Put(item); return item; }

    public void AddRange(params object[] values) { foreach (var value in values) Put(value); }

    public void AddRange(IEnumerable<object> values) { foreach (var value in values) Put(value); }

    public bool Remove(object item) => items.Remove(item);

    /// <summary>Changes a field of a catalog record the way the curriculum service would (records keep private setters).</summary>
    public static void Set<T, TValue>(T item, System.Linq.Expressions.Expression<Func<T, TValue>> property, TValue value) where T : class =>
        typeof(T).GetProperty(((System.Linq.Expressions.MemberExpression)property.Body).Member.Name)!.SetValue(item, value);

    public IEnumerable<T> All<T>() => items.OfType<T>();

    public T Single<T>(Func<T, bool>? predicate = null) => predicate is null ? items.OfType<T>().Single() : items.OfType<T>().Single(predicate);

    /// <summary>The records of one kind (the same objects: a test changes them and Koçluk reads the change).</summary>
    public IReadOnlyList<T> Of<T>() where T : class => items.OfType<T>().ToList();

    /// <summary>Writes the catalog into <see cref="Client"/>; also runs before every list read.</summary>
    public void Refresh() => CurriculumMirror.Project(Client, Collect(this));

    /// <summary>The rows of a curriculum, as Koçluk's old catalog types.</summary>
    public sealed record Rows(
        IReadOnlyList<StudyCatalogExam> Exams, IReadOnlyList<CurriculumVersion> Versions, IReadOnlyList<StudyCatalogLesson> Lessons,
        IReadOnlyList<StudyCatalogUnit> Units, IReadOnlyList<StudyCatalogTopic> Topics, IReadOnlyList<StudyCatalogYksScope> YksScopes,
        IReadOnlyList<StudyCatalogTopicOutcome> Links, IReadOnlyList<StudyCatalogOutcome> Outcomes, IReadOnlyList<OfficialCurriculumEdition> Editions,
        IReadOnlyList<OfficialCurriculumLessonBinding> Bindings, IReadOnlyList<OutcomeDurationEstimate> Estimates,
        IReadOnlyList<StudyCatalogTopicOutcomeShare> Shares, IReadOnlyList<OfficialCurriculumTopic> OfficialTopics);

    /// <summary>The catalog attached to <paramref name="db"/> (empty when none is).</summary>
    public static Rows RowsOf(CoachingDbContext db) => Collect(Attached.TryGetValue(db, out var catalog) ? catalog : null);

    private static Rows Collect(TestCatalog? catalog)
    {
        IReadOnlyList<T> All<T>() => catalog?.All<T>().ToList() ?? [];
        return new Rows(All<StudyCatalogExam>(), All<CurriculumVersion>(), All<StudyCatalogLesson>(), All<StudyCatalogUnit>(),
            All<StudyCatalogTopic>(), All<StudyCatalogYksScope>(), All<StudyCatalogTopicOutcome>(), All<StudyCatalogOutcome>(),
            All<OfficialCurriculumEdition>(), All<OfficialCurriculumLessonBinding>(), All<OutcomeDurationEstimate>(),
            All<StudyCatalogTopicOutcomeShare>(), All<OfficialCurriculumTopic>());
    }
}

/// <summary>ADR-003 B4b: a test reads the curriculum it built through its database.</summary>
public static class TestCatalogReads
{
    public static IReadOnlyList<T> Catalog<T>(this CoachingDbContext db) where T : class => TestCatalog.For(db).Of<T>();
}
