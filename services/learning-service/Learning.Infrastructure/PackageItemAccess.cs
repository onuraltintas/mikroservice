using Learning.Application;
using Learning.Domain;
using Microsoft.EntityFrameworkCore;

namespace Learning.Infrastructure;

public sealed record AccessibleItem(TopicPackageItem Item, Guid TopicId, Guid LessonId);

/// <summary>Whether a student may open an item or a lesson now: the package is published and an entitlement covers the lesson.</summary>
public sealed class PackageItemAccess(LearningDbContext db, ICurriculumTree curriculum, ILearningAccess access, TeacherSeatService seats)
{
    public async Task<AccessibleItem?> FindAsync(Guid studentId, Guid itemId, CancellationToken cancellationToken)
    {
        var row = await (from item in db.PackageItems.AsNoTracking()
                         join package in db.Packages.AsNoTracking() on item.PackageId equals package.Id
                         where item.Id == itemId && package.Status == PackageStatus.Published
                         select new { Item = item, package.TopicId, package.LessonId }).FirstOrDefaultAsync(cancellationToken);
        if (row is null) return null;
        if (!await AssignedAsync(studentId, itemId, cancellationToken) && !await AllowsLessonAsync(studentId, row.LessonId, cancellationToken)) return null;
        return new AccessibleItem(row.Item, row.TopicId, row.LessonId);
    }

    /// <summary>
    /// ADR-004 L2.1: an item a teacher gave the student in a published assignment opens without the student's own package;
    /// L3.3: only while the student holds a seat of that teacher's (or their kurum's) maxöğren package.
    /// </summary>
    public async Task<bool> AssignedAsync(Guid studentId, Guid packageItemId, CancellationToken cancellationToken)
    {
        var teachers = await (from item in db.AssignmentItems
                              join assignment in db.Assignments on item.AssignmentId equals assignment.Id
                              join recipient in db.AssignmentRecipients on assignment.Id equals recipient.AssignmentId
                              where item.PackageItemId == packageItemId && recipient.StudentId == studentId && assignment.Status != AssignmentStatus.Draft
                              select assignment.OwnerId).Distinct().ToListAsync(cancellationToken);
        foreach (var teacher in teachers)
            if (await seats.CoversAsync(teacher, studentId, cancellationToken)) return true;
        return false;
    }

    public async Task<bool> AllowsLessonAsync(Guid studentId, Guid lessonId, CancellationToken cancellationToken)
    {
        var tree = await curriculum.GetLessonAsync(lessonId, cancellationToken);
        if (tree is null || !tree.Lesson.IsActive) return false;
        return (await access.GetScopeAsync(studentId, cancellationToken)).AllowsLesson(tree.Lesson.ExamCode, tree.Lesson.Grade);
    }
}
