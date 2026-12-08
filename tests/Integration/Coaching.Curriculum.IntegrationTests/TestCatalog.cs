using System.Runtime.CompilerServices;
using Coaching.Domain.Entities;
using Coaching.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Shared.Curriculum.Testing;

namespace Coaching.Curriculum.IntegrationTests;

/// <summary>
/// ADR-003 B4b: the curriculum a Koçluk test works with. The curriculum belongs to the curriculum service; Koçluk keeps only
/// student data that names its ids. A test builds its lessons, units, topics, outcomes, estimates and exams here (the same
/// objects as before, never saved into Koçluk's database) and Koçluk reads them through <see cref="Client"/>.
/// <para>
/// Transition: a catalog attached to a database (<see cref="For"/>) is also read by <see cref="CurriculumMirror.ExamsOf"/> together
/// with the rows still in Koçluk's old tables, so tests move one by one. B4c removes the old tables.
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
        if (db is not null) Attached.AddOrUpdate(db, this);
    }

    /// <summary>The in-memory curriculum service; every list read sees the catalog as it is now.</summary>
    public InMemoryCurriculumClient Client { get; }

    /// <summary>The database whose old catalog tables are read too (transition only).</summary>
    public CoachingDbContext? Db { get; }

    /// <summary>The catalog attached to <paramref name="db"/>, created on first use.</summary>
    public static TestCatalog For(CoachingDbContext db) => Attached.TryGetValue(db, out var catalog) ? catalog : new TestCatalog(db);

    public T Add<T>(T item) where T : class { items.Add(item); return item; }

    public void AddRange(params object[] values) => items.AddRange(values);

    public void AddRange(IEnumerable<object> values) => items.AddRange(values);

    public bool Remove(object item) => items.Remove(item);

    /// <summary>Changes a field of a catalog record the way the curriculum service would (records keep private setters).</summary>
    public static void Set<T, TValue>(T item, System.Linq.Expressions.Expression<Func<T, TValue>> property, TValue value) where T : class =>
        typeof(T).GetProperty(((System.Linq.Expressions.MemberExpression)property.Body).Member.Name)!.SetValue(item, value);

    public IEnumerable<T> All<T>() => items.OfType<T>();

    public T Single<T>(Func<T, bool>? predicate = null) => predicate is null ? items.OfType<T>().Single() : items.OfType<T>().Single(predicate);

    /// <summary>
    /// The records of one kind: the catalog's own and (transition) those still in the database's old tables, tracked so a test
    /// can change them and save as before.
    /// </summary>
    public IReadOnlyList<T> Of<T>() where T : class
    {
        IQueryable<T>? stored = Db?.Set<T>();
        if (stored is IQueryable<StudyCatalogExam> exams) stored = (IQueryable<T>)(object)exams.Include(x => x.Sessions);
        return items.OfType<T>().Concat(stored?.ToList() ?? []).ToList();
    }

    /// <summary>Writes the catalog into <see cref="Client"/>; also runs before every list read.</summary>
    public void Refresh() => CurriculumMirror.Project(Client, Collect(Db, this));

    /// <summary>The rows of a curriculum, as Koçluk's old catalog types.</summary>
    public sealed record Rows(
        IReadOnlyList<StudyCatalogExam> Exams, IReadOnlyList<CurriculumVersion> Versions, IReadOnlyList<StudyCatalogLesson> Lessons,
        IReadOnlyList<StudyCatalogUnit> Units, IReadOnlyList<StudyCatalogTopic> Topics, IReadOnlyList<StudyCatalogYksScope> YksScopes,
        IReadOnlyList<StudyCatalogTopicOutcome> Links, IReadOnlyList<StudyCatalogOutcome> Outcomes, IReadOnlyList<OfficialCurriculumEdition> Editions,
        IReadOnlyList<OfficialCurriculumLessonBinding> Bindings, IReadOnlyList<OutcomeDurationEstimate> Estimates,
        IReadOnlyList<StudyCatalogTopicOutcomeShare> Shares, IReadOnlyList<OfficialCurriculumTopic> OfficialTopics);

    /// <summary>The old tables of <paramref name="db"/> together with the catalog attached to it (an attached record wins).</summary>
    public static Rows RowsOf(CoachingDbContext db) => Collect(db, Attached.TryGetValue(db, out var catalog) ? catalog : null);

    private static Rows Collect(CoachingDbContext? db, TestCatalog? catalog)
    {
        IReadOnlyList<T> Merge<T, TKey>(IQueryable<T>? stored, Func<T, TKey> key) where T : class where TKey : notnull
        {
            var own = catalog?.All<T>().ToList() ?? [];
            var keys = own.Select(key).ToHashSet();
            return (stored?.AsNoTracking().ToList() ?? []).Where(x => !keys.Contains(key(x))).Concat(own).ToList();
        }
        return new Rows(
            Merge(db?.Set<StudyCatalogExam>().Include(x => x.Sessions), x => x.Id),
            Merge(db?.CurriculumVersions, x => x.Id),
            Merge(db?.StudyCatalogLessons, x => x.Id),
            Merge(db?.StudyCatalogUnits, x => x.Id),
            Merge(db?.StudyCatalogTopics, x => x.Id),
            Merge(db?.Set<StudyCatalogYksScope>(), x => (x.TopicId, x.ScoreType, x.TestCode)),
            Merge(db?.Set<StudyCatalogTopicOutcome>(), x => (x.TopicId, x.OutcomeId)),
            Merge(db?.Set<StudyCatalogOutcome>(), x => x.Id),
            Merge(db?.Set<OfficialCurriculumEdition>(), x => x.Id),
            Merge(db?.Set<OfficialCurriculumLessonBinding>(), x => (x.EditionId, x.LessonId)),
            Merge(db?.Set<OutcomeDurationEstimate>(), x => x.Id),
            Merge(db?.Set<StudyCatalogTopicOutcomeShare>(), x => (x.TopicId, x.OutcomeId, x.EstimateId)),
            Merge(db?.Set<OfficialCurriculumTopic>(), x => x.Id));
    }
}

/// <summary>ADR-003 B4b: a test reads the curriculum it built (and, during the move, the old tables) through its database.</summary>
public static class TestCatalogReads
{
    public static IReadOnlyList<T> Catalog<T>(this CoachingDbContext db) where T : class => TestCatalog.For(db).Of<T>();
}
