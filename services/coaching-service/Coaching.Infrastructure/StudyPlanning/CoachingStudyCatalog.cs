using System.Globalization;
using Coaching.Domain.Entities;
using EduPlatform.Shared.Curriculum;

namespace Coaching.Infrastructure.StudyPlanning;

/// <summary>
/// ADR-003 B3.4: the study catalog (programmes, lessons, units and topics) as Koçluk reads it from the curriculum service. One
/// instance answers one request: the client caches the lists and bundles; this keeps them for the request so a lesson's bundle is
/// asked once. The rules are the ones Koçluk's queries on its own copy had:
/// <list type="bullet">
/// <item>the lessons of a purpose (<see cref="LessonsAsync"/>): LGS by exam; YKS those with a topic in the student's score type
/// (and, for YDT, language); AGS, YDS by exam (an ÖABT field adds its own exam); YÖKDİL by exam and the student's field;</item>
/// <item>the topics a student studies (<see cref="TopicsAsync"/>): active, in an active unit of the lesson, with no topic under them
/// and an active upper topic if any; for YKS only those in the score type's scope;</item>
/// <item>the programme (<see cref="VersionAsync"/>): published, valid for the academic year, with lessons of the purpose; the newest.</item>
/// </list>
/// Orders use Turkish alphabetical order for names (the database's collation used to decide), and put a missing rank last.
/// </summary>
public sealed class CoachingStudyCatalog(ICurriculumClient curriculum)
{
    public static readonly StringComparer TurkishOrder = StringComparer.Create(CultureInfo.GetCultureInfo("tr-TR"), false);

    private IReadOnlyList<CurriculumLesson>? lessons;
    private IReadOnlyList<CurriculumVersionInfo>? versions;
    private readonly Dictionary<Guid, CurriculumLessonBundle?> bundles = [];

    /// <summary>A topic a student can study, with its lesson, unit and upper topic.</summary>
    public sealed record StudyTopic(CurriculumBundleTopic Topic, CurriculumLesson Lesson, CurriculumBundleUnit Unit, CurriculumBundleTopic? Parent,
        UnitRank Rank)
    {
        public Guid Id => Topic.Id;
        public Guid LessonId => Lesson.Id;
    }

    /// <summary>G5 (#42): a unit's place in the curriculum: its own rank, else its first active upper topic's; none comes last.</summary>
    public sealed record UnitRank(int Unranked, int? Rank, string Name);

    public async Task<IReadOnlyList<CurriculumLesson>> AllLessonsAsync(CancellationToken ct) =>
        lessons ??= await curriculum.ListLessonsAsync(null, null, ct);

    public async Task<CurriculumLessonBundle?> BundleAsync(Guid lessonId, CancellationToken ct)
    {
        if (!bundles.TryGetValue(lessonId, out var bundle)) bundles[lessonId] = bundle = await curriculum.GetLessonBundleAsync(lessonId, ct);
        return bundle;
    }

    /// <summary>The active lessons of the context's purpose (KM8: only exam purposes have lessons).</summary>
    public async Task<IReadOnlyList<CurriculumLesson>> LessonsAsync(StudentLearningContext c, CancellationToken ct)
    {
        var active = (await AllLessonsAsync(ct)).Where(x => x.IsActive).ToArray();
        switch (c.Purpose)
        {
            case LearningPurpose.Lgs: return active.Where(x => x.ExamCode == "LGS").ToArray();
            case LearningPurpose.Yks:
                var yks = new List<CurriculumLesson>();
                foreach (var lesson in active)
                {
                    var bundle = await BundleAsync(lesson.Id, ct);
                    if (bundle is not null && bundle.Topics.Any(t => t.IsActive && YksEligible(bundle, t.Id, c))) yks.Add(lesson);
                }
                return yks;
            case LearningPurpose.Ags or LearningPurpose.Yds: return ByExam(active, LearningPurposes.LessonExamCodes(c.Purpose, c.PrimaryScoreType));
            // KM6: a YÖKDİL student sees the lesson of their own field (source id = field code) and any shared lesson.
            case LearningPurpose.Yokdil:
                return ByExam(active, LearningPurposes.LessonExamCodes(c.Purpose)).Where(x => c.PrimaryScoreType == null
                    || x.SourceId == c.PrimaryScoreType || !(x.SourceId ?? "").StartsWith("YOKDIL_", StringComparison.Ordinal)).ToArray();
            default: return [];
        }
    }

    /// <summary>The lessons of <see cref="LessonsAsync"/> that belong to the programme (none without one).</summary>
    public async Task<IReadOnlyList<CurriculumLesson>> LessonsAsync(StudentLearningContext c, Guid? versionId, CancellationToken ct) =>
        versionId is null ? [] : (await LessonsAsync(c, ct)).Where(x => x.CurriculumVersionId == versionId).ToArray();

    private static CurriculumLesson[] ByExam(IEnumerable<CurriculumLesson> lessons, IReadOnlyList<string> codes) =>
        lessons.Where(x => x.ExamCode != null && codes.Contains(x.ExamCode)).ToArray();

    /// <summary>YKS: the topic is in the scope of the student's score type (YDT: and of their language).</summary>
    public static bool YksEligible(CurriculumLessonBundle bundle, Guid topicId, StudentLearningContext? c) =>
        c?.Purpose != LearningPurpose.Yks || bundle.YksScopes.Any(s => s.TopicId == topicId && s.ScoreType == c.PrimaryScoreType
            && (s.ExamCode != "YDT" || s.ForeignLanguage == c.ForeignLanguage));

    /// <summary>The topics a student studies in these lessons.</summary>
    public async Task<IReadOnlyList<StudyTopic>> TopicsAsync(IEnumerable<CurriculumLesson> lessons, StudentLearningContext? c, CancellationToken ct)
    {
        var result = new List<StudyTopic>();
        foreach (var lesson in lessons)
        {
            var bundle = await BundleAsync(lesson.Id, ct);
            if (bundle is null) continue;
            var units = bundle.Units.ToDictionary(x => x.Id);
            var topics = bundle.Topics.ToDictionary(x => x.Id);
            var parents = bundle.Topics.Where(x => x.ParentId != null).Select(x => x.ParentId!.Value).ToHashSet();
            var ranks = Ranks(bundle);
            foreach (var t in bundle.Topics)
            {
                if (!t.IsActive || parents.Contains(t.Id) || !units.TryGetValue(t.UnitId, out var unit) || !unit.IsActive) continue;
                CurriculumBundleTopic? parent = null;
                if (t.ParentId is { } parentId && (!topics.TryGetValue(parentId, out parent) || !parent.IsActive)) continue;
                if (!YksEligible(bundle, t.Id, c)) continue;
                result.Add(new(t, lesson, unit, parent, ranks[unit.Id]));
            }
        }
        return result;
    }

    /// <summary>G5 (#42): the curriculum order of the lesson's units (see <see cref="UnitRank"/>).</summary>
    public static IReadOnlyDictionary<Guid, UnitRank> Ranks(CurriculumLessonBundle bundle) => bundle.Units.ToDictionary(u => u.Id, u =>
    {
        var rank = u.DisplayOrder ?? bundle.Topics.Where(x => x.UnitId == u.Id && x.ParentId == null && x.IsActive && x.DisplayOrder != null)
            .Select(x => x.DisplayOrder).Min();
        return new UnitRank(rank is null ? 1 : 0, rank, u.Name);
    });

    /// <summary>
    /// F2 #28, G5 (#42): curriculum order: units by rank (then name), topics by their place, a sub-topic in its upper topic's place
    /// first; a missing order comes last.
    /// </summary>
    /// <param name="parentFirst">The catalog and the practice advice keep a sub-topic with its upper topic (the upper topic's id
    /// before the sub-topic's own place); the weekly plan, as before, does not.</param>
    public static IOrderedEnumerable<StudyTopic> InCurriculumOrder(IEnumerable<StudyTopic> topics, bool parentFirst = true) =>
        ThenInCurriculumOrder(topics.OrderBy(_ => 0), parentFirst);

    /// <summary><see cref="InCurriculumOrder"/> after an order already given (e.g. by lesson name).</summary>
    public static IOrderedEnumerable<StudyTopic> ThenInCurriculumOrder(IOrderedEnumerable<StudyTopic> topics, bool parentFirst = true)
    {
        var ordered = topics.ThenBy(x => x.Rank.Unranked).ThenBy(x => x.Rank.Rank ?? int.MaxValue).ThenBy(x => x.Rank.Name, TurkishOrder)
            .ThenBy(x => x.Unit.Id).ThenBy(x => (x.Parent ?? x.Topic).DisplayOrder ?? int.MaxValue);
        if (parentFirst) ordered = ordered.ThenBy(x => (x.Parent ?? x.Topic).Id);
        return ordered.ThenBy(x => x.Topic.DisplayOrder ?? int.MaxValue).ThenBy(x => x.Topic.Id);
    }

    /// <summary>
    /// An approved topic–outcome link with the outcome's programme, its latest published estimate (if any) and the topic's share of
    /// it (if any). <see cref="RequiresShare"/>: the estimate is split over topics, so a topic without its share cannot use it.
    /// </summary>
    public sealed record OutcomeRow(Guid TopicId, CurriculumBundleOutcome Outcome, CurriculumBundleEdition Edition, CurriculumBundleEstimate? Estimate,
        CurriculumBundleShare? Share, bool RequiresShare);

    /// <summary>
    /// The outcomes of these topics for the academic year, as the plan and the student's outcome list read them: approved links to
    /// outcomes not archived, whose programme covers the year and is the lesson's (bound to it, or same exam, subject and grade);
    /// for YKS only in the score type's scope and not excluded from it.
    /// </summary>
    public async Task<IReadOnlyList<OutcomeRow>> OutcomeRowsAsync(IEnumerable<StudyTopic> topics, StudentLearningContext? c, int year, CancellationToken ct)
    {
        var rows = new List<OutcomeRow>();
        foreach (var group in topics.GroupBy(x => x.LessonId))
        {
            var bundle = await BundleAsync(group.Key, ct);
            if (bundle is null) continue;
            var lesson = group.First().Lesson;
            var wanted = group.Select(x => x.Id).ToHashSet();
            var outcomes = bundle.Outcomes.DistinctBy(x => x.Id).ToDictionary(x => x.Id);
            var editions = bundle.Editions.DistinctBy(x => x.Id).ToDictionary(x => x.Id);
            var latest = bundle.Estimates.Where(x => x.IsPublished).GroupBy(x => x.OutcomeId).ToDictionary(x => x.Key, x => x.MaxBy(e => e.Number)!);
            var split = bundle.Shares.Select(x => x.EstimateId).ToHashSet();
            foreach (var link in bundle.Links.Where(x => wanted.Contains(x.TopicId)))
            {
                if (!outcomes.TryGetValue(link.OutcomeId, out var outcome) || outcome.IsArchived
                    || !editions.TryGetValue(outcome.EditionId, out var edition) || edition.AcademicYearStart > year || edition.AcademicYearEnd < year)
                    continue;
                if (c?.Purpose == LearningPurpose.Yks && !bundle.YksScopes.Any(s => s.TopicId == link.TopicId && s.ScoreType == c.PrimaryScoreType
                        && (s.ExamCode != "YDT" || s.ForeignLanguage == c.ForeignLanguage) && !s.ExcludedOutcomeIds.Contains(outcome.Id)))
                    continue;
                if (!edition.IsBound && !(edition.ExamCode == lesson.ExamCode && edition.SubjectName == lesson.Name
                        && (edition.GradeNumber == null || lesson.GradeNumber == null || edition.GradeNumber == lesson.GradeNumber)))
                    continue;
                var estimate = latest.GetValueOrDefault(outcome.Id);
                var share = estimate is null ? null
                    : bundle.Shares.FirstOrDefault(x => x.TopicId == link.TopicId && x.OutcomeId == outcome.Id && x.EstimateId == estimate.Id);
                rows.Add(new(link.TopicId, outcome, edition, estimate, share, estimate is not null && split.Contains(estimate.Id)));
            }
        }
        return rows;
    }

    /// <summary>The yield weights of these topics (in these lessons).</summary>
    public async Task<Dictionary<Guid, int>> YieldWeightsAsync(IEnumerable<Guid> lessonIds, IReadOnlyCollection<Guid> topicIds, CancellationToken ct)
    {
        var weights = new Dictionary<Guid, int>();
        foreach (var lessonId in lessonIds.Distinct())
            if (await BundleAsync(lessonId, ct) is { } bundle)
                foreach (var topic in bundle.Topics.Where(x => topicIds.Contains(x.Id))) weights[topic.Id] = topic.YieldWeight;
        return weights;
    }

    /// <summary>The estimates among these that are split over topics (from these lessons' bundles).</summary>
    public async Task<HashSet<Guid>> SplitEstimatesAsync(IEnumerable<Guid> lessonIds, IReadOnlyCollection<Guid> estimateIds, CancellationToken ct)
    {
        var split = new HashSet<Guid>();
        foreach (var lessonId in lessonIds.Distinct())
            if (await BundleAsync(lessonId, ct) is { } bundle)
                split.UnionWith(bundle.Shares.Select(x => x.EstimateId).Where(estimateIds.Contains));
        return split;
    }

    /// <summary>The names of these topics (a topic the curriculum service no longer has is left out).</summary>
    public static async Task<Dictionary<Guid, string>> TopicNamesAsync(ICurriculumClient curriculum, IReadOnlyCollection<Guid> ids, CancellationToken ct) =>
        ids.Count == 0 ? new Dictionary<Guid, string>() : (await curriculum.ResolveAsync(ids.Distinct(), ct)).Values.Where(x => x.Kind == "topic").ToDictionary(x => x.Id, x => x.Name);

    /// <summary>The active lessons with these ids.</summary>
    public async Task<IReadOnlyList<CurriculumLesson>> ActiveLessonsAsync(IReadOnlyCollection<Guid> ids, CancellationToken ct) =>
        (await AllLessonsAsync(ct)).Where(x => x.IsActive && ids.Contains(x.Id)).ToArray();

    /// <summary>The published programme valid for the academic year that has lessons of the purpose; the newest one.</summary>
    public async Task<CurriculumVersionInfo?> VersionAsync(StudentLearningContext c, CancellationToken ct)
    {
        versions ??= await curriculum.ListCurriculumVersionsAsync(ct);
        var used = (await LessonsAsync(c, ct)).Select(x => x.CurriculumVersionId).OfType<Guid>().ToHashSet();
        return versions.Where(x => x.IsPublished && x.ValidFromYear <= c.AcademicYearStart && x.ValidToYear >= c.AcademicYearStart && used.Contains(x.Id))
            .OrderByDescending(x => x.ValidFromYear).ThenBy(x => x.Code, StringComparer.Ordinal).FirstOrDefault();
    }
}
