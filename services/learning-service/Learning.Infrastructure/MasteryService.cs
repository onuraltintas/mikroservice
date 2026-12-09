using Learning.Application;
using Learning.Domain;
using Microsoft.EntityFrameworkCore;

namespace Learning.Infrastructure;

/// <summary>
/// ADR-004 L5.1 and L5.3: outcome mastery and "Eksiklerim" from the student's scored answers (the outcome comes from the
/// content service, the names from the curriculum), and the discrimination index of a question across all students.
/// </summary>
public sealed class MasteryService(LearningDbContext db, IContentCatalog content, ICurriculumTree curriculum) : IMastery
{
    public const int MinAnswers = 3;
    private const int MaxAnswers = 5_000;

    public async Task<IReadOnlyList<OutcomeMastery>> OutcomesAsync(Guid studentId, CancellationToken cancellationToken)
    {
        var answers = await (from answer in db.TestAnswers.AsNoTracking()
                             join session in db.TestSessions.AsNoTracking() on answer.SessionId equals session.Id
                             where session.StudentId == studentId && session.Status == TestStatus.Submitted && answer.Max > 0 && answer.Score != null
                             orderby session.SubmittedAt descending
                             select new { answer.ContentId, Score = answer.Score!.Value, Max = answer.Max!.Value, session.LessonId, session.TopicId,
                                 At = session.SubmittedAt ?? session.StartedAt })
            .Take(MaxAnswers).ToListAsync(cancellationToken);
        if (answers.Count == 0) return [];
        var places = (await content.OutcomesAsync(answers.Select(row => row.ContentId).Distinct().ToArray(), cancellationToken))
            .Where(row => row.OutcomeId is not null).ToDictionary(row => row.ContentId);
        var groups = answers.Where(row => places.ContainsKey(row.ContentId)).GroupBy(row => places[row.ContentId].OutcomeId!.Value).ToArray();
        if (groups.Length == 0) return [];
        var names = (await curriculum.OutcomeNamesAsync(groups.Select(group => group.Key).ToArray(), cancellationToken)).ToDictionary(row => row.Id);
        var lessons = new Dictionary<Guid, CurriculumLessonTree?>();
        foreach (var lessonId in answers.Select(row => row.LessonId).Distinct())
            lessons[lessonId] = await curriculum.GetLessonAsync(lessonId, cancellationToken);
        return groups.Select(group =>
            {
                var first = group.First();
                var topicId = places[first.ContentId].TopicId ?? first.TopicId;
                var tree = lessons.GetValueOrDefault(first.LessonId);
                var percent = Math.Round(100 * group.Sum(row => row.Score) / group.Sum(row => row.Max), 1);
                var answered = group.Count();
                var level = answered < MinAnswers ? "TooFew" : percent >= 80 ? "Mastered" : percent >= 60 ? "Developing" : "Gap";
                names.TryGetValue(group.Key, out var name);
                return new OutcomeMastery(group.Key, name?.Code ?? "", name?.Name ?? "Kazanım", topicId,
                    tree?.Topics.FirstOrDefault(topic => topic.Id == topicId)?.Name ?? "", tree?.Lesson.Name ?? "", answered, percent, level,
                    group.Max(row => row.At));
            })
            .OrderBy(row => row.LessonName, StringComparer.Create(new("tr-TR"), true)).ThenBy(row => row.Code, StringComparer.Ordinal).ToArray();
    }

    public async Task<IReadOnlyList<OutcomeMastery>> GapsAsync(Guid studentId, CancellationToken cancellationToken) =>
        (await OutcomesAsync(studentId, cancellationToken)).Where(row => row.Level == "Gap").OrderBy(row => row.Percent).ThenByDescending(row => row.Answered).ToArray();

    public async Task<ItemDiscrimination> DiscriminationAsync(Guid contentId, CancellationToken cancellationToken)
    {
        // Every submitted session that holds the question, with the student's test percent and their result on this question.
        var rows = await (from answer in db.TestAnswers.AsNoTracking()
                          join session in db.TestSessions.AsNoTracking() on answer.SessionId equals session.Id
                          where answer.ContentId == contentId && session.Status == TestStatus.Submitted && answer.Max > 0 && session.Max > 0
                          select new { Total = session.Score / session.Max, Item = (answer.Score ?? 0) / answer.Max!.Value })
            .Take(MaxAnswers).ToListAsync(cancellationToken);
        var group = (int)Math.Floor(rows.Count * 0.27);
        if (group < 5) return new ItemDiscrimination(contentId, rows.Count, group, null, null, null, "Henüz yeterli cevap yok (en az 20 öğrenci)");
        var ordered = rows.OrderByDescending(row => row.Total).ToArray();
        var upper = Math.Round(ordered.Take(group).Average(row => row.Item), 3);
        var lower = Math.Round(ordered.TakeLast(group).Average(row => row.Item), 3);
        var index = Math.Round(upper - lower, 2);
        var label = index >= 0.40 ? "Çok iyi ayırt ediyor" : index >= 0.30 ? "İyi ayırt ediyor" : index >= 0.20 ? "Düzeltilmeli"
            : "Ayırt etmiyor; soru gözden geçirilmeli";
        return new ItemDiscrimination(contentId, rows.Count, group, upper, lower, index, label);
    }
}
