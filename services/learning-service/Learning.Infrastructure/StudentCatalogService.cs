using Learning.Application;
using Learning.Domain;
using Microsoft.EntityFrameworkCore;

namespace Learning.Infrastructure;

/// <summary>
/// ADR-004 L1.4: what a student may study. Lessons come from the curriculum, filtered by the student's entitlements; a
/// topic is shown only with a published package, and a lesson only with at least one such topic.
/// </summary>
public sealed class StudentCatalogService(LearningDbContext db, IContentCatalog content, ICurriculumTree curriculum, ILearningAccess access)
    : IStudentCatalog
{
    public async Task<StudentCatalog> GetCatalogAsync(Guid studentId, CancellationToken cancellationToken)
    {
        var scope = await access.GetScopeAsync(studentId, cancellationToken);
        var published = await db.Packages.AsNoTracking().Where(package => package.Status == PackageStatus.Published)
            .GroupBy(package => package.LessonId).Select(group => new { LessonId = group.Key, Count = group.Count() })
            .ToDictionaryAsync(row => row.LessonId, row => row.Count, cancellationToken);
        StudentLesson[] lessons = scope.IsEmpty ? [] : (await curriculum.ListLessonsAsync(cancellationToken))
            .Where(lesson => lesson.IsActive && published.ContainsKey(lesson.Id) && scope.AllowsLesson(lesson.ExamCode, lesson.Grade))
            .OrderBy(lesson => lesson.Grade ?? 99).ThenBy(lesson => lesson.ExamCode ?? "").ThenBy(lesson => lesson.Name, StringComparer.Create(new("tr-TR"), true))
            .Select(lesson => Lesson(lesson, published[lesson.Id])).ToArray();
        return new StudentCatalog(!scope.IsEmpty, scope.Exams.OrderBy(exam => exam).ToArray(), scope.Grades.OrderBy(grade => grade).ToArray(), lessons);
    }

    public async Task<StudentLessonPage?> GetLessonAsync(Guid studentId, Guid lessonId, CancellationToken cancellationToken)
    {
        if (await AllowedLessonAsync(studentId, lessonId, cancellationToken) is not { } tree) return null;
        var packages = await db.Packages.AsNoTracking()
            .Where(package => package.LessonId == lessonId && package.Status == PackageStatus.Published)
            .Select(package => new { package.TopicId, Items = package.Items.Count, Minutes = package.Items.Sum(item => item.EstimatedMinutes) })
            .ToDictionaryAsync(row => row.TopicId, cancellationToken);
        var units = tree.Units.Where(unit => unit.IsActive).OrderBy(unit => unit.Order)
            .Select(unit => new StudentUnit(unit.Id, unit.Name, unit.Order, tree.Topics
                .Where(topic => topic.UnitId == unit.Id && topic.IsActive && packages.ContainsKey(topic.Id))
                .OrderBy(topic => topic.Order)
                .Select(topic => new StudentTopic(topic.Id, topic.Name, topic.Order, packages[topic.Id].Items, packages[topic.Id].Minutes))
                .ToArray()))
            .Where(unit => unit.Topics.Count > 0).ToArray();
        return new StudentLessonPage(Lesson(tree.Lesson, packages.Count), units);
    }

    public async Task<StudentTopicPage?> GetTopicAsync(Guid studentId, Guid topicId, CancellationToken cancellationToken)
    {
        var package = await db.Packages.AsNoTracking().Include(item => item.Items)
            .FirstOrDefaultAsync(item => item.TopicId == topicId && item.Status == PackageStatus.Published, cancellationToken);
        if (package is null || await AllowedLessonAsync(studentId, package.LessonId, cancellationToken) is not { } tree) return null;
        var topic = tree.Topics.FirstOrDefault(node => node.Id == topicId);
        if (topic is null || !topic.IsActive) return null;
        var unit = tree.Units.FirstOrDefault(node => node.Id == topic.UnitId);
        var sections = package.Items.OrderBy(item => item.SortOrder).GroupBy(item => item.Role)
            .OrderBy(group => (int)group.Key)
            .Select(group => new StudentTopicSection(group.Key, PackageRules.RoleName(group.Key), group.Select(item => new StudentTopicItem(item.Id,
                item.ContentId, item.ContentType, item.Title, item.Role, PackageRules.RoleName(item.Role), item.SortOrder,
                item.RequiredForCompletion, item.EstimatedMinutes)).ToArray()))
            .ToArray();
        return new StudentTopicPage(topicId, topic.Name, tree.Lesson.Id, tree.Lesson.Name, unit?.Name ?? "", sections);
    }

    public async Task<StudentItemDelivery?> OpenItemAsync(Guid studentId, Guid itemId, CancellationToken cancellationToken)
    {
        var row = await (from item in db.PackageItems.AsNoTracking()
                         join package in db.Packages.AsNoTracking() on item.PackageId equals package.Id
                         where item.Id == itemId && package.Status == PackageStatus.Published
                         select new { item.ContentId, item.VersionNo, package.TopicId, package.LessonId }).FirstOrDefaultAsync(cancellationToken);
        if (row is null || await AllowedLessonAsync(studentId, row.LessonId, cancellationToken) is null) return null;
        var delivered = await content.GetAsync(row.ContentId, row.VersionNo, cancellationToken);
        if (delivered is null) return null;
        var media = await content.MediaAsync(row.ContentId, row.VersionNo, cancellationToken);
        return new StudentItemDelivery(itemId, row.TopicId, delivered, media?.Assets ?? Array.Empty<ContentMediaLink>());
    }

    /// <summary>The lesson's tree when the student may study it; null otherwise (the same answer as a lesson that is not there).</summary>
    internal async Task<CurriculumLessonTree?> AllowedLessonAsync(Guid studentId, Guid lessonId, CancellationToken cancellationToken)
    {
        var tree = await curriculum.GetLessonAsync(lessonId, cancellationToken);
        if (tree is null || !tree.Lesson.IsActive) return null;
        var scope = await access.GetScopeAsync(studentId, cancellationToken);
        return scope.AllowsLesson(tree.Lesson.ExamCode, tree.Lesson.Grade) ? tree : null;
    }

    private static StudentLesson Lesson(CurriculumLessonInfo lesson, int topics) =>
        new(lesson.Id, lesson.Name, lesson.ExamCode, lesson.Grade, topics);
}
