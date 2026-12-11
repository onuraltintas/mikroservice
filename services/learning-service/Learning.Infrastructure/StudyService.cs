using Learning.Application;
using Learning.Domain;
using Microsoft.EntityFrameworkCore;

namespace Learning.Infrastructure;

/// <summary>ADR-004 L1.5 and 6: what a student studied, when a topic is complete, and the reports.</summary>
public sealed class StudyService(LearningDbContext db, PackageItemAccess items, ICurriculumTree curriculum, TimeProvider clock) : IStudy
{
    private DateTime Now => clock.GetUtcNow().UtcDateTime;

    public async Task<StudyRecordView?> ReportAsync(Guid studentId, Guid itemId, StudyReportRequest request, CancellationToken cancellationToken)
    {
        if (await items.FindAsync(studentId, itemId, cancellationToken) is not { } found) return null;
        var record = await db.StudyRecords.FirstOrDefaultAsync(row => row.StudentId == studentId && row.PackageItemId == itemId, cancellationToken);
        if (record is null)
        {
            record = StudyRecord.Open(studentId, itemId, found.Item.ContentId, found.TopicId, Now);
            db.StudyRecords.Add(record);
        }
        record.Report(request.PositionSeconds, request.SecondsSpent, request.Completed, Now);
        var progress = await ProgressAsync(studentId, found.TopicId, found.LessonId, cancellationToken);
        if (request.Completed && progress.Status != TopicStatus.Completed && await CompletesTopicAsync(studentId, found, record, cancellationToken))
            progress.Complete(Now);
        await db.SaveChangesAsync(cancellationToken);
        return View(record);
    }

    public async Task<TopicProgressView?> TopicProgressAsync(Guid studentId, Guid topicId, CancellationToken cancellationToken)
    {
        var package = await db.Packages.AsNoTracking().Include(item => item.Items)
            .FirstOrDefaultAsync(item => item.TopicId == topicId && item.Status == PackageStatus.Published, cancellationToken);
        if (package is null || !await items.AllowsLessonAsync(studentId, package.LessonId, cancellationToken)) return null;
        var progress = await db.TopicProgress.AsNoTracking().FirstOrDefaultAsync(row => row.StudentId == studentId && row.TopicId == topicId, cancellationToken);
        var ids = package.Items.Select(item => item.Id).ToArray();
        var records = await db.StudyRecords.AsNoTracking().Where(row => row.StudentId == studentId && ids.Contains(row.PackageItemId)).ToListAsync(cancellationToken);
        return new TopicProgressView(topicId, progress?.Status ?? TopicStatus.NotStarted, progress?.CompletedAt, progress?.BestScorePercent,
            progress?.LastScorePercent, records.Count(row => row.CompletedAt is not null), package.Items.Count, records.Select(View).ToArray());
    }

    public async Task<IReadOnlyList<LessonProgressRow>> LessonProgressAsync(Guid studentId, Guid lessonId, CancellationToken cancellationToken)
    {
        if (!await items.AllowsLessonAsync(studentId, lessonId, cancellationToken)) return [];
        return await db.TopicProgress.AsNoTracking().Where(row => row.StudentId == studentId && row.LessonId == lessonId)
            .Select(row => new LessonProgressRow(row.TopicId, row.Status, row.BestScorePercent)).ToListAsync(cancellationToken);
    }

    public async Task<StudentReport> GetReportAsync(Guid studentId, CancellationToken cancellationToken)
    {
        var progress = await db.TopicProgress.AsNoTracking().Where(row => row.StudentId == studentId).ToListAsync(cancellationToken);
        var seconds = await (from record in db.StudyRecords.AsNoTracking()
                             join package in db.Packages.AsNoTracking() on record.TopicId equals package.TopicId
                             where record.StudentId == studentId
                             group record by package.LessonId into lesson
                             select new { LessonId = lesson.Key, Seconds = lesson.Sum(row => row.SecondsSpent) }).ToDictionaryAsync(row => row.LessonId, row => row.Seconds, cancellationToken);
        var tests = await db.TestSessions.AsNoTracking().Where(row => row.StudentId == studentId && row.Status == TestStatus.Submitted)
            .OrderByDescending(row => row.SubmittedAt).ToListAsync(cancellationToken);
        var names = (await curriculum.ListLessonsAsync(cancellationToken)).ToDictionary(lesson => lesson.Id, lesson => lesson.Name);
        var lessonIds = progress.Select(row => row.LessonId).Concat(tests.Select(row => row.LessonId)).Concat(seconds.Keys).Distinct();
        var lessons = lessonIds.Select(id =>
            {
                var lessonTests = tests.Where(row => row.LessonId == id).ToArray();
                return new LessonReportRow(id, names.TryGetValue(id, out var name) ? name : "", progress.Count(row => row.LessonId == id && row.Status == TopicStatus.Completed),
                    progress.Count(row => row.LessonId == id), lessonTests.Length, lessonTests.Length == 0 ? (double?)null : Math.Round(lessonTests.Average(row => row.Percent), 1),
                    (seconds.TryGetValue(id, out var spent) ? spent : 0) / 60);
            })
            .OrderBy(row => row.LessonName, StringComparer.Create(new("tr-TR"), true)).ToArray();
        return new StudentReport(progress.Count(row => row.Status == TopicStatus.Completed), progress.Count, seconds.Values.Sum() / 60, tests.Count,
            tests.Count == 0 ? (double?)null : Math.Round(tests.Average(row => row.Percent), 1), tests.Sum(row => row.CorrectCount), tests.Sum(row => row.WrongCount),
            tests.Sum(row => row.EmptyCount), lessons, tests.Take(20).Select(TestService.History).ToArray(),
            progress.Where(row => row.Status == TopicStatus.InProgress).OrderByDescending(row => row.LastActivityAt).Take(3)
                .Select(row => new RecentTopicRow(row.TopicId, row.LessonId, row.LastActivityAt)).ToArray());
    }

    /// <summary>
    /// 11.12.2026 live test: a submitted test finishes its item, as a watched video or a finished activity does, so a practice
    /// test counts toward the topic (it showed "1 / 3" after the test). The caller saves.
    /// </summary>
    internal async Task CompleteItemAsync(Guid studentId, Guid itemId, CancellationToken cancellationToken)
    {
        if (itemId == Guid.Empty || await items.FindAsync(studentId, itemId, cancellationToken) is not { } found) return;
        var record = db.StudyRecords.Local.FirstOrDefault(row => row.StudentId == studentId && row.PackageItemId == itemId)
            ?? await db.StudyRecords.FirstOrDefaultAsync(row => row.StudentId == studentId && row.PackageItemId == itemId, cancellationToken);
        if (record is null)
        {
            record = StudyRecord.Open(studentId, itemId, found.Item.ContentId, found.TopicId, Now);
            db.StudyRecords.Add(record);
        }
        record.Report(null, 0, completed: true, Now);
        var progress = await ProgressAsync(studentId, found.TopicId, found.LessonId, cancellationToken);
        if (progress.Status != TopicStatus.Completed && await CompletesTopicAsync(studentId, found, record, cancellationToken))
            progress.Complete(Now);
    }

    /// <summary>The student's progress row on the topic, made when they first study it.</summary>
    internal async Task<TopicProgress> ProgressAsync(Guid studentId, Guid topicId, Guid lessonId, CancellationToken cancellationToken)
    {
        var progress = db.TopicProgress.Local.FirstOrDefault(row => row.StudentId == studentId && row.TopicId == topicId)
            ?? await db.TopicProgress.FirstOrDefaultAsync(row => row.StudentId == studentId && row.TopicId == topicId, cancellationToken);
        if (progress is null)
        {
            progress = TopicProgress.Start(studentId, topicId, lessonId, Now);
            db.TopicProgress.Add(progress);
        }
        progress.Touch(Now);
        return progress;
    }

    /// <summary>
    /// ADR-004 6: a topic with a topic test is completed by the test. Without one, by finishing every required item (every item when
    /// none is marked required).
    /// </summary>
    private async Task<bool> CompletesTopicAsync(Guid studentId, AccessibleItem found, StudyRecord current, CancellationToken cancellationToken)
    {
        var siblings = await db.PackageItems.AsNoTracking().Where(item => item.PackageId == found.Item.PackageId).ToListAsync(cancellationToken);
        if (siblings.Any(item => item.Role == PackageItemRole.TopicTest)) return false;
        var needed = siblings.Where(item => item.RequiredForCompletion).Select(item => item.Id).ToArray();
        if (needed.Length == 0) needed = siblings.Select(item => item.Id).ToArray();
        var done = await db.StudyRecords.AsNoTracking()
            .Where(row => row.StudentId == studentId && needed.Contains(row.PackageItemId) && row.CompletedAt != null)
            .Select(row => row.PackageItemId).ToListAsync(cancellationToken);
        return needed.All(id => id == current.PackageItemId || done.Contains(id));
    }

    private static StudyRecordView View(StudyRecord record) =>
        new(record.PackageItemId, record.PositionSeconds, record.SecondsSpent, record.CompletedAt);
}
