using System.Text.Json;
using EduPlatform.Shared.Kernel.Exceptions;
using Learning.Application;
using Learning.Domain;
using Microsoft.EntityFrameworkCore;

namespace Learning.Infrastructure;

/// <summary>
/// ADR-004 L1.5: tests on a topic. A test form's questions, or every single question of the same role on the topic, become a
/// session; answers are saved as the student goes and scored on the content service on submit; the key is shown afterwards.
/// </summary>
public sealed class TestService(LearningDbContext db, PackageItemAccess items, IContentCatalog content, StudyService study, TimeProvider clock) : ITests
{
    private DateTime Now => clock.GetUtcNow().UtcDateTime;

    public Task<TestSessionView?> StartAsync(Guid studentId, Guid itemId, CancellationToken cancellationToken) =>
        StartAsync(studentId, itemId, null, cancellationToken);

    /// <summary>A test for an assignment is its own session, kept apart from the student's own practice on the same item.</summary>
    public async Task<TestSessionView?> StartAsync(Guid studentId, Guid itemId, Guid? assignmentId, CancellationToken cancellationToken)
    {
        if (await items.FindAsync(studentId, itemId, cancellationToken) is not { } found) return null;
        var kind = found.Item.Role switch
        {
            PackageItemRole.TopicTest => TestKind.TopicTest,
            PackageItemRole.Practice => TestKind.Practice,
            PackageItemRole.PastQuestions => TestKind.PastQuestions,
            _ => throw new BusinessRuleException("Learning.NotATest", "Bu içerik bir test değil.")
        };
        var open = await db.TestSessions.AsNoTracking().Include(session => session.Answers)
            .FirstOrDefaultAsync(session => session.StudentId == studentId && session.PackageItemId == itemId && session.AssignmentId == assignmentId
                && session.Status == TestStatus.InProgress, cancellationToken);
        if (open is not null) return await ViewAsync(open, cancellationToken);

        List<(Guid, int, double?)> questions;
        int? timeLimit = null;
        double penalty = 0;
        if (found.Item.ContentType == "AssessmentForm")
        {
            var form = await content.GetAsync(found.Item.ContentId, found.Item.VersionNo, cancellationToken)
                ?? throw new BusinessRuleException("Learning.TestGone", "Bu test şu anda açılamıyor.");
            (questions, timeLimit, penalty) = ReadForm(form.Body);
        }
        else
        {
            // Single questions of the same role on the topic are solved together, in the editor's order.
            questions = (await db.PackageItems.AsNoTracking()
                    .Where(item => item.PackageId == found.Item.PackageId && item.Role == found.Item.Role && item.ContentType == "Question")
                    .OrderBy(item => item.SortOrder).Select(item => new { item.ContentId, item.VersionNo }).ToListAsync(cancellationToken))
                .Select(item => (item.ContentId, item.VersionNo, (double?)null)).ToList();
        }

        var created = TestSession.Start(studentId, found.TopicId, found.LessonId, itemId, kind, questions, timeLimit, penalty, Now, assignmentId);
        db.TestSessions.Add(created);
        await study.ProgressAsync(studentId, found.TopicId, found.LessonId, cancellationToken);
        await db.SaveChangesAsync(cancellationToken);
        return await ViewAsync(created, cancellationToken);
    }

    public const int AdaptiveQuestions = 10;

    /// <summary>
    /// ADR-004 L5.2: the student's level on the topic decides the band: under %45 the lower group (difficulty 1–2), %75 and
    /// over the upper group (4–5), otherwise the middle (3); a student without answers starts in the middle. Questions not
    /// answered before come first, then the nearest difficulties fill the test.
    /// </summary>
    public async Task<TestSessionView?> StartAdaptiveAsync(Guid studentId, Guid topicId, CancellationToken cancellationToken)
    {
        var package = await db.Packages.AsNoTracking().FirstOrDefaultAsync(row => row.TopicId == topicId && row.Status == PackageStatus.Published, cancellationToken);
        if (package is null || !await items.AllowsLessonAsync(studentId, package.LessonId, cancellationToken)) return null;
        var open = await db.TestSessions.AsNoTracking().Include(session => session.Answers)
            .FirstOrDefaultAsync(session => session.StudentId == studentId && session.TopicId == topicId && session.Kind == TestKind.Adaptive
                && session.Status == TestStatus.InProgress, cancellationToken);
        if (open is not null) return await ViewAsync(open, cancellationToken);

        var pool = await db.PackageItems.AsNoTracking()
            .Where(item => item.PackageId == package.Id && item.ContentType == "Question"
                && (item.Role == PackageItemRole.Practice || item.Role == PackageItemRole.TopicTest || item.Role == PackageItemRole.PastQuestions))
            .Select(item => new { item.Id, item.ContentId, item.VersionNo }).ToListAsync(cancellationToken);
        if (pool.Count == 0) throw new BusinessRuleException("Learning.NoQuestions", "Bu konuda henüz soru yok.");
        var ids = pool.Select(item => item.ContentId).Distinct().ToArray();
        var difficulty = (await content.OutcomesAsync(ids, cancellationToken)).ToDictionary(row => row.ContentId, row => row.Difficulty ?? 3);
        var answered = await (from answer in db.TestAnswers.AsNoTracking()
                              join session in db.TestSessions.AsNoTracking() on answer.SessionId equals session.Id
                              where session.StudentId == studentId && session.Status == TestStatus.Submitted && ids.Contains(answer.ContentId) && answer.Max > 0
                              select new { answer.ContentId, Score = answer.Score ?? 0, Max = answer.Max!.Value }).ToListAsync(cancellationToken);
        var level = answered.Count == 0 ? 50 : 100 * answered.Sum(row => row.Score) / answered.Sum(row => row.Max);
        var target = level < 45 ? 1.5 : level >= 75 ? 4.5 : 3;
        var seen = answered.Select(row => row.ContentId).ToHashSet();
        var picked = pool.DistinctBy(item => item.ContentId)
            .OrderBy(item => seen.Contains(item.ContentId))
            .ThenBy(item => Math.Abs(difficulty.GetValueOrDefault(item.ContentId, 3) - target))
            .ThenBy(item => item.ContentId)
            .Take(AdaptiveQuestions).ToList();
        var created = TestSession.Start(studentId, topicId, package.LessonId, picked[0].Id, TestKind.Adaptive,
            picked.Select(item => (item.ContentId, item.VersionNo, (double?)null)).ToList(), null, 0, Now, null);
        db.TestSessions.Add(created);
        await study.ProgressAsync(studentId, topicId, package.LessonId, cancellationToken);
        await db.SaveChangesAsync(cancellationToken);
        return await ViewAsync(created, cancellationToken);
    }

    public async Task<TestSessionView?> GetAsync(Guid studentId, Guid sessionId, CancellationToken cancellationToken)
    {
        var session = await Load(studentId, sessionId, tracking: false, cancellationToken);
        return session is null ? null : await ViewAsync(session, cancellationToken);
    }

    public async Task<bool> AnswerAsync(Guid studentId, Guid sessionId, int index, AnswerRequest request, CancellationToken cancellationToken)
    {
        if (await Load(studentId, sessionId, tracking: true, cancellationToken) is not { } session) return false;
        var answer = session.Answers.FirstOrDefault(item => item.Index == index)
            ?? throw new BusinessRuleException("Learning.TestQuestion", "Soru bulunamadı.");
        if (request.Flagged is { } flagged) answer.SetFlag(flagged);
        // A request with only the flag leaves the answer as it is (marking works after submitting too).
        if (request.Response is not null || request.Flagged is null)
            session.Answer(index, request.Response is { ValueKind: not JsonValueKind.Null } response ? response.GetRawText() : null, request.DurationMs, Now);
        await db.SaveChangesAsync(cancellationToken);
        return true;
    }

    public async Task<TestResultView?> SubmitAsync(Guid studentId, Guid sessionId, CancellationToken cancellationToken)
    {
        if (await Load(studentId, sessionId, tracking: true, cancellationToken) is not { } session) return null;
        if (session.Status != TestStatus.InProgress) return await ResultAsync(studentId, sessionId, cancellationToken);
        var record = session.Kind != TestKind.Practice;
        foreach (var answer in session.Answers.OrderBy(item => item.Index))
        {
            if (answer.ResponseJson is null)
            {
                answer.LeftEmpty(1);
                continue;
            }
            using var response = JsonDocument.Parse(answer.ResponseJson);
            var score = await content.ScoreAsync(answer.ContentId, answer.VersionNo, response.RootElement, answer.DurationMs, record, cancellationToken);
            if (score is null) answer.LeftEmpty(1);
            else answer.Scored(score.Score, score.Max, score.NeedsManual, score.Parts.Count > 0 && score.Parts.All(part => part.Correct == true));
        }
        session.Submit(Now);
        var progress = await study.ProgressAsync(studentId, session.TopicId, session.LessonId, cancellationToken);
        if (session.Kind == TestKind.TopicTest) progress.RecordTest(session.Percent, Now);
        // An adaptive test borrows its first question's item; it finishes no item of the package.
        if (session.Kind != TestKind.Adaptive) await study.CompleteItemAsync(studentId, session.PackageItemId, cancellationToken);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            throw new BusinessRuleException("Learning.TestSubmitted", "Test zaten teslim edildi.");
        }
        return await ResultAsync(studentId, sessionId, cancellationToken);
    }

    public async Task<TestResultView?> ResultAsync(Guid studentId, Guid sessionId, CancellationToken cancellationToken)
    {
        var session = await Load(studentId, sessionId, tracking: false, cancellationToken);
        if (session is null || session.Status != TestStatus.Submitted) return null;
        var answers = session.Answers.OrderBy(item => item.Index).ToArray();
        var solutions = await Task.WhenAll(answers.Select(answer => content.SolutionAsync(answer.ContentId, answer.VersionNo, cancellationToken)));
        var media = await Task.WhenAll(answers.Select(answer => content.MediaAsync(answer.ContentId, answer.VersionNo, cancellationToken)));
        return new TestResultView(session.Id, session.TopicId, session.Kind, session.StartedAt, session.SubmittedAt!.Value, session.Score, session.Max,
            session.Percent, session.CorrectCount, session.WrongCount, session.EmptyCount, session.Net, session.NeedsManual,
            answers.Select((answer, i) => new TestResultQuestion(answer.Index, answer.ContentId, answer.VersionNo, answer.Outcome,
                answer.Score ?? 0, answer.Max ?? 0, Parse(answer.ResponseJson), solutions[i]?.Body, answer.Flagged,
                media[i]?.Assets ?? Array.Empty<ContentMediaLink>())).ToArray());
    }

    public async Task<IReadOnlyList<TestHistoryRow>> HistoryAsync(Guid studentId, Guid? topicId, CancellationToken cancellationToken)
    {
        var query = db.TestSessions.AsNoTracking().Where(session => session.StudentId == studentId && session.Status == TestStatus.Submitted);
        if (topicId is { } topic) query = query.Where(session => session.TopicId == topic);
        return (await query.OrderByDescending(session => session.SubmittedAt).Take(200).ToListAsync(cancellationToken)).Select(History).ToArray();
    }

    internal static TestHistoryRow History(TestSession session) => new(session.Id, session.TopicId, session.LessonId, session.Kind,
        session.SubmittedAt ?? session.StartedAt, session.Percent, session.CorrectCount, session.WrongCount, session.EmptyCount);

    private Task<TestSession?> Load(Guid studentId, Guid sessionId, bool tracking, CancellationToken cancellationToken)
    {
        var query = db.TestSessions.Include(session => session.Answers).Where(session => session.Id == sessionId && session.StudentId == studentId);
        return (tracking ? query : query.AsNoTracking()).FirstOrDefaultAsync(cancellationToken);
    }

    private async Task<TestSessionView> ViewAsync(TestSession session, CancellationToken cancellationToken)
    {
        var answers = session.Answers.OrderBy(item => item.Index).ToArray();
        var bodies = await Task.WhenAll(answers.Select(answer => content.GetAsync(answer.ContentId, answer.VersionNo, cancellationToken)));
        var media = await Task.WhenAll(answers.Select(answer => content.MediaAsync(answer.ContentId, answer.VersionNo, cancellationToken)));
        var questions = answers.Select((answer, i) => new TestQuestionView(answer.Index, answer.ContentId, answer.VersionNo, answer.Points,
                bodies[i]?.Body ?? JsonDocument.Parse("{}").RootElement.Clone(), media[i]?.Assets ?? Array.Empty<ContentMediaLink>(),
                Parse(answer.ResponseJson), answer.Flagged))
            .ToArray();
        return new TestSessionView(session.Id, session.TopicId, session.PackageItemId, session.Kind, session.Status, session.StartedAt,
            session.TimeLimitMinutes is { } minutes ? (DateTime?)session.StartedAt.AddMinutes(minutes) : null, questions);
    }

    private static JsonElement? Parse(string? json)
    {
        if (json is null) return null;
        using var document = JsonDocument.Parse(json);
        return document.RootElement.Clone();
    }

    /// <summary>A test form's questions in order, its time limit and its wrong-answer penalty (assessment/1).</summary>
    internal static (List<(Guid, int, double?)> Questions, int? TimeLimit, double Penalty) ReadForm(JsonElement body)
    {
        var questions = new List<(Guid, int, double?)>();
        if (body.TryGetProperty("sections", out var sections) && sections.ValueKind == JsonValueKind.Array)
            foreach (var section in sections.EnumerateArray())
                if (section.TryGetProperty("items", out var list) && list.ValueKind == JsonValueKind.Array)
                    foreach (var item in list.EnumerateArray())
                        if (item.TryGetProperty("contentId", out var id) && id.TryGetGuid(out var contentId)
                            && item.TryGetProperty("versionNo", out var version) && version.TryGetInt32(out var versionNo))
                            questions.Add((contentId, versionNo,
                                item.TryGetProperty("points", out var points) && points.ValueKind == JsonValueKind.Number ? (double?)points.GetDouble() : null));
        int? limit = body.TryGetProperty("timeLimitMinutes", out var minutes) && minutes.ValueKind == JsonValueKind.Number ? minutes.GetInt32() : null;
        var penalty = body.TryGetProperty("settings", out var settings) && settings.ValueKind == JsonValueKind.Object
            && settings.TryGetProperty("wrongPenalty", out var wrong) && wrong.ValueKind == JsonValueKind.Number ? wrong.GetDouble() : 0;
        return (questions, limit, penalty);
    }
}
