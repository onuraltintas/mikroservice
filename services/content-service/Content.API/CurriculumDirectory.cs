using Content.Application;
using Content.Domain;
using EduPlatform.Shared.Curriculum;
using CurriculumNode = Content.Application.CurriculumNode;
using SharedNode = EduPlatform.Shared.Curriculum.CurriculumNode;
using SharedUnavailable = EduPlatform.Shared.Curriculum.CurriculumUnavailableException;

namespace Content.API;

/// <summary>
/// ADR-003 C (08.12.2026): the content service reads the curriculum only through the shared client
/// (<c>EduPlatform.Shared.Curriculum</c>), like every other service: one timeout, retry, circuit breaker and in-memory cache,
/// and the last known nodes while curriculum-service is briefly away. Nothing is stored here; the content service keeps ids.
/// </summary>
public sealed class CurriculumDirectory(ICurriculumClient curriculum) : ICurriculumDirectory
{
    public async Task<IReadOnlyDictionary<Guid, CurriculumNode>> ResolveAsync(IEnumerable<Guid> ids, CancellationToken cancellationToken)
    {
        var nodes = await Ask(() => curriculum.ResolveAsync(ids, cancellationToken));
        return nodes.ToDictionary(x => x.Key, x => Map(x.Value));
    }

    public async Task<PlacementCheck> CheckAsync(ContentClassification classification, CancellationToken cancellationToken)
    {
        // Always asked fresh by the client: a check decides what is stored.
        var check = await Ask(() => curriculum.CheckPlacementAsync(new CurriculumPlacement(classification.LessonId, classification.UnitId,
            classification.TopicId, classification.Outcomes.Select(outcome => outcome.NodeId).ToArray()), cancellationToken));
        return new PlacementCheck(check.Valid,
            check.Issues.Select(issue => new PlacementIssue(issue.Field, issue.Code, issue.Message, issue.Blocking)).ToArray(),
            check.Nodes.Select(Map).ToArray());
    }

    public async Task<IReadOnlyList<CurriculumExamOption>> ExamsAsync(CancellationToken cancellationToken) =>
        (await Ask(() => curriculum.ListExamsAsync(cancellationToken))).Where(x => x.IsActive).OrderBy(x => x.DisplayOrder)
            .Select(x => new CurriculumExamOption(x.Code, x.Name)).ToArray();

    public async Task<IReadOnlyList<CurriculumLessonOption>> LessonsAsync(string? examCode, int? grade, CancellationToken cancellationToken) =>
        (await Ask(() => curriculum.ListLessonsAsync(examCode, grade, cancellationToken))).Where(x => x.IsActive)
            .OrderBy(x => x.ExamCode).ThenBy(x => x.GradeNumber).ThenBy(x => x.Name, StringComparer.Create(new System.Globalization.CultureInfo("tr-TR"), true))
            .Select(x => new CurriculumLessonOption(x.Id, x.Name, x.GradeNumber, x.ExamCode)).ToArray();

    public async Task<CurriculumLessonTree?> LessonTreeAsync(Guid lessonId, CancellationToken cancellationToken)
    {
        var bundle = await Ask(() => curriculum.GetLessonBundleAsync(lessonId, cancellationToken));
        if (bundle is null) return null;
        var links = bundle.Links.GroupBy(x => x.OutcomeId).ToDictionary(g => g.Key, g => (IReadOnlyList<Guid>)g.Select(x => x.TopicId).ToArray());
        return new CurriculumLessonTree(
            new CurriculumLessonOption(bundle.Lesson.Id, bundle.Lesson.Name, bundle.Lesson.GradeNumber, bundle.Lesson.ExamCode),
            bundle.Units.Where(x => x.IsActive).OrderBy(x => x.DisplayOrder ?? int.MaxValue).Select(x => new CurriculumTreeUnit(x.Id, x.Name, x.DisplayOrder)).ToArray(),
            bundle.Topics.Where(x => x.IsActive).OrderBy(x => x.DisplayOrder ?? int.MaxValue)
                .Select(x => new CurriculumTreeTopic(x.Id, x.UnitId, x.ParentId, x.Name, x.DisplayOrder)).ToArray(),
            bundle.Outcomes.Where(x => !x.IsArchived).OrderBy(x => x.DisplayOrder)
                .Select(x => new CurriculumTreeOutcome(x.Id, x.Code, x.Name, x.ParentOutcomeId, links.GetValueOrDefault(x.Id) ?? [])).ToArray());
    }

    public async Task<IReadOnlyDictionary<string, Guid>> OutcomeCodesAsync(Guid lessonId, CancellationToken cancellationToken)
    {
        var bundle = await Ask(() => curriculum.GetLessonBundleAsync(lessonId, cancellationToken));
        if (bundle is null) return new Dictionary<string, Guid>();
        // Linked outcomes first: a code that appears in two programmes means the one linked to the lesson's topics.
        var linked = bundle.Links.Select(x => x.OutcomeId).ToHashSet();
        return bundle.Outcomes.Where(x => !x.IsArchived)
            .OrderBy(x => linked.Contains(x.Id) ? 0 : 1)
            .GroupBy(x => x.Code.Trim(), StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First().Id, StringComparer.OrdinalIgnoreCase);
    }

    private static CurriculumNode Map(SharedNode node) => new(node.Id, node.Kind, node.Code, node.Name, node.IsActive, node.Path,
        node.LessonId, node.GradeNumber, node.ExamCode, node.ParentOutcomeId);

    private static async Task<T> Ask<T>(Func<Task<T>> call)
    {
        try { return await call(); }
        catch (SharedUnavailable unavailable) { throw new Content.Application.CurriculumUnavailableException(unavailable); }
    }
}
