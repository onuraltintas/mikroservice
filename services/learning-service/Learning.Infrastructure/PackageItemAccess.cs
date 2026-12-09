using Learning.Application;
using Learning.Domain;
using Microsoft.EntityFrameworkCore;

namespace Learning.Infrastructure;

public sealed record AccessibleItem(TopicPackageItem Item, Guid TopicId, Guid LessonId);

/// <summary>Whether a student may open an item or a lesson now: the package is published and an entitlement covers the lesson.</summary>
public sealed class PackageItemAccess(LearningDbContext db, ICurriculumTree curriculum, ILearningAccess access)
{
    public async Task<AccessibleItem?> FindAsync(Guid studentId, Guid itemId, CancellationToken cancellationToken)
    {
        var row = await (from item in db.PackageItems.AsNoTracking()
                         join package in db.Packages.AsNoTracking() on item.PackageId equals package.Id
                         where item.Id == itemId && package.Status == PackageStatus.Published
                         select new { Item = item, package.TopicId, package.LessonId }).FirstOrDefaultAsync(cancellationToken);
        if (row is null || !await AllowsLessonAsync(studentId, row.LessonId, cancellationToken)) return null;
        return new AccessibleItem(row.Item, row.TopicId, row.LessonId);
    }

    public async Task<bool> AllowsLessonAsync(Guid studentId, Guid lessonId, CancellationToken cancellationToken)
    {
        var tree = await curriculum.GetLessonAsync(lessonId, cancellationToken);
        if (tree is null || !tree.Lesson.IsActive) return false;
        return (await access.GetScopeAsync(studentId, cancellationToken)).AllowsLesson(tree.Lesson.ExamCode, tree.Lesson.Grade);
    }
}
