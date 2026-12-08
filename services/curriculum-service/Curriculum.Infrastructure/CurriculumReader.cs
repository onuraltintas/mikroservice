using System.Data;
using Curriculum.Application;
using Microsoft.EntityFrameworkCore;

namespace Curriculum.Infrastructure;

public sealed class CurriculumReader(CurriculumDbContext db) : ICurriculumReader
{
    public const int MaxChangeSets = 100;

    public async Task<IReadOnlyList<ExamResponse>> ListExamsAsync(CancellationToken cancellationToken) =>
        await db.Exams.AsNoTracking().OrderBy(exam => exam.DisplayOrder).ThenBy(exam => exam.Code)
            .Select(exam => new ExamResponse(exam.Id, exam.Code, exam.Name, exam.DisplayOrder, exam.IsActive))
            .ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<LessonResponse>> ListLessonsAsync(string? examCode, int? gradeNumber, CancellationToken cancellationToken)
    {
        var lessons = db.Lessons.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(examCode))
        {
            var code = examCode.Trim().ToUpperInvariant();
            lessons = lessons.Where(lesson => lesson.ExamCode == code);
        }

        if (gradeNumber.HasValue) lessons = lessons.Where(lesson => lesson.GradeNumber == gradeNumber);
        return await lessons.OrderBy(lesson => lesson.ExamCode).ThenBy(lesson => lesson.GradeNumber).ThenBy(lesson => lesson.Name)
            .Select(lesson => new LessonResponse(lesson.Id, lesson.Name, lesson.GradeNumber, lesson.ExamCode, lesson.CurriculumVersionId, lesson.IsActive))
            .ToListAsync(cancellationToken);
    }

    public async Task<LessonTreeResponse?> GetLessonTreeAsync(Guid lessonId, CancellationToken cancellationToken)
    {
        var lesson = await db.Lessons.AsNoTracking().Where(item => item.Id == lessonId)
            .Select(item => new LessonResponse(item.Id, item.Name, item.GradeNumber, item.ExamCode, item.CurriculumVersionId, item.IsActive))
            .FirstOrDefaultAsync(cancellationToken);
        if (lesson is null) return null;

        var units = await db.Units.AsNoTracking().Where(unit => unit.LessonId == lessonId).ToListAsync(cancellationToken);
        var topics = await db.Topics.AsNoTracking().Where(topic => topic.LessonId == lessonId).ToListAsync(cancellationToken);
        var children = topics.Where(topic => topic.ParentId.HasValue).ToLookup(topic => topic.ParentId!.Value);

        TopicNode Node(Domain.CurriculumTopic topic) => new(topic.Id, topic.Name, topic.DisplayOrder, topic.IsActive,
            children[topic.Id].OrderBy(child => child.DisplayOrder ?? int.MaxValue).ThenBy(child => child.Name, StringComparer.Ordinal)
                .Select(Node).ToArray());

        var tree = units.OrderBy(unit => unit.DisplayOrder ?? int.MaxValue).ThenBy(unit => unit.Name, StringComparer.Ordinal)
            .Select(unit => new UnitNode(unit.Id, unit.Name, unit.DisplayOrder, unit.IsActive,
                topics.Where(topic => topic.UnitId == unit.Id && topic.ParentId is null)
                    .OrderBy(topic => topic.DisplayOrder ?? int.MaxValue).ThenBy(topic => topic.Name, StringComparer.Ordinal)
                    .Select(Node).ToArray()))
            .ToArray();
        return new LessonTreeResponse(lesson, tree);
    }

    public async Task<IReadOnlyList<OutcomeResponse>?> ListTopicOutcomesAsync(Guid topicId, CancellationToken cancellationToken)
    {
        if (!await db.Topics.AnyAsync(topic => topic.Id == topicId, cancellationToken)) return null;
        return await (from link in db.TopicOutcomes.AsNoTracking()
                      join outcome in db.Outcomes.AsNoTracking() on link.OutcomeId equals outcome.Id
                      where link.TopicId == topicId && link.IsApproved
                      orderby outcome.DisplayOrder, outcome.Code
                      select new OutcomeResponse(outcome.Id, outcome.Code, outcome.Name, outcome.ParentOutcomeId, outcome.SourceKind, outcome.IsArchived))
            .ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<ChangeSetResponse>> ListChangeSetsAsync(long afterSequence, int limit, CancellationToken cancellationToken) =>
        await db.ChangeSets.AsNoTracking().Where(set => set.Sequence > afterSequence).OrderBy(set => set.Sequence)
            .Take(Math.Clamp(limit, 1, MaxChangeSets))
            .Select(set => new ChangeSetResponse(set.Sequence, set.PublishedAt, set.Summary, set.Payload))
            .ToListAsync(cancellationToken);

    public async Task<string> GetSnapshotJsonAsync(CancellationToken cancellationToken)
    {
        // One consistent, read-only view: the lists and the sequence belong to the same moment.
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);
        await db.Database.ExecuteSqlRawAsync("SET TRANSACTION READ ONLY", cancellationToken);
        var snapshot = await db.Database.SqlQueryRaw<string>(CurriculumSnapshotSql.Query).SingleAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return snapshot;
    }
}
