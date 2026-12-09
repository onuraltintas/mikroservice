using System.Text.Json;
using Learning.Application;
using Learning.Domain;
using Microsoft.EntityFrameworkCore;

namespace Learning.Infrastructure;

/// <summary>
/// ADR-004 L4.3: what the student's teachers wrote for a topic, shown on the topic page as "Öğretmeninden", and the "Bildir"
/// reports with the editors' queue. A teacher's item opens only to the students of their classes who hold a seat of the
/// teacher's package (where billing is on).
/// </summary>
public sealed class TeacherContentService(LearningDbContext db, IContentCatalog content, TeacherSeatService seats, ILearningNotifier notifier,
    TimeProvider clock) : ITeacherContent
{
    public async Task<IReadOnlyList<TeacherWrittenItem>> TopicItemsAsync(Guid studentId, Guid topicId, CancellationToken cancellationToken) =>
        (await ItemsAsync(studentId, topicId, cancellationToken)).Select(row => row.View).ToArray();

    public async Task<TeacherItemDelivery?> OpenAsync(Guid studentId, Guid topicId, Guid contentId, CancellationToken cancellationToken)
    {
        var item = (await TopicItemsAsync(studentId, topicId, cancellationToken)).FirstOrDefault(row => row.ContentId == contentId);
        if (item is null) return null;
        var delivered = await content.GetAsync(item.ContentId, item.VersionNo, cancellationToken);
        if (delivered is null) return null;
        var media = await content.MediaAsync(item.ContentId, item.VersionNo, cancellationToken);
        var answer = await db.TeacherAnswers.AsNoTracking().FirstOrDefaultAsync(row => row.StudentId == studentId && row.ContentId == contentId, cancellationToken);
        return new TeacherItemDelivery(topicId, delivered, media?.Assets ?? Array.Empty<ContentMediaLink>(), answer is null ? null : Mine(answer));
    }

    public async Task<TeacherAnswerCheck?> CheckAsync(Guid studentId, Guid topicId, Guid contentId, TeacherAnswerRequest request, CancellationToken cancellationToken)
    {
        var found = (await ItemsAsync(studentId, topicId, cancellationToken)).FirstOrDefault(row => row.View.ContentId == contentId);
        if (found.View is not { } item || item.Type != "Question" || request.Response.ValueKind != JsonValueKind.Object) return null;
        var answer = await db.TeacherAnswers.FirstOrDefaultAsync(row => row.StudentId == studentId && row.ContentId == contentId, cancellationToken);
        if (answer?.GradedAt is not null)
            throw new EduPlatform.Shared.Kernel.Exceptions.BusinessRuleException("Learning.AnswerGraded", "Öğretmenin bu cevabı değerlendirdi; artık değiştirilemez.");
        var score = await content.ScoreAsync(item.ContentId, item.VersionNo, request.Response, null, record: false, cancellationToken);
        if (score is null) return null;
        if (answer is null) db.TeacherAnswers.Add(answer = TeacherItemAnswer.Start(studentId, found.TeacherId, topicId, contentId));
        answer.Answer(item.VersionNo, item.Title, request.Response.GetRawText(), score.Score, score.Max, score.NeedsManual, clock.GetUtcNow().UtcDateTime);
        await db.SaveChangesAsync(cancellationToken);
        return new TeacherAnswerCheck(score.Score, score.Max, score.NeedsManual, answer.Correct);
    }

    public async Task<Paged<TeacherAnswerRow>> AnswersAsync(Guid teacherId, TeacherAnswerQuery filter, CancellationToken cancellationToken)
    {
        var query = OfClass(db.TeacherAnswers.AsNoTracking().Where(row => row.TeacherId == teacherId), teacherId, filter.ClassId);
        if (filter.ContentId is { } contentId) query = query.Where(row => row.ContentId == contentId);
        query = filter.Status switch
        {
            null or "" => query,
            "pending" => query.Where(row => row.NeedsManual && row.GradedAt == null),
            "graded" => query.Where(row => row.NeedsManual && row.GradedAt != null),
            "correct" => query.Where(row => !row.NeedsManual && row.Max > 0 && row.Score >= row.Max),
            "wrong" => query.Where(row => !row.NeedsManual && !(row.Max > 0 && row.Score >= row.Max)),
            _ => throw new EduPlatform.Shared.Kernel.Exceptions.BusinessRuleException("Learning.AnswerStatus", "Durum süzgeci tanınmadı.")
        };
        if (Paging.Pattern(filter.Search) is { } pattern)
            query = query.Where(row => (from member in db.ClassMembers join klass in db.Classes on member.ClassId equals klass.Id
                                        where klass.OwnerId == teacherId && member.StudentId == row.StudentId && EF.Functions.ILike(member.DisplayName.Replace("İ", "i").Replace("I", "i").Replace("ı", "i"), pattern, "\\")
                                        select member.StudentId).Any());
        var (page, size) = Paging.Clamp(filter.Page, filter.PageSize);
        var total = await query.CountAsync(cancellationToken);
        // The queue of answers to grade is read oldest first; everything else newest first.
        var ordered = filter.Status == "pending" ? query.OrderBy(row => row.AnsweredAt).ThenBy(row => row.Id) : query.OrderByDescending(row => row.AnsweredAt).ThenBy(row => row.Id);
        var rows = await ordered.Skip((page - 1) * size).Take(size).ToListAsync(cancellationToken);
        var names = await NamesAsync(teacherId, rows.Select(row => row.StudentId).Distinct().ToArray(), cancellationToken);
        return new Paged<TeacherAnswerRow>(rows.Select(row => Row(row, names)).ToArray(), total, page, size);
    }

    public async Task<IReadOnlyList<TeacherQuestionSummary>> AnswerSummaryAsync(Guid teacherId, Guid? classId, CancellationToken cancellationToken)
    {
        var groups = await OfClass(db.TeacherAnswers.AsNoTracking().Where(row => row.TeacherId == teacherId), teacherId, classId)
            .GroupBy(row => row.ContentId)
            .Select(group => new
            {
                ContentId = group.Key, Title = group.Max(row => row.Title), Manual = group.Count(row => row.NeedsManual), Answered = group.Count(),
                FirstCorrect = group.Count(row => row.FirstCorrect), Correct = group.Count(row => !row.NeedsManual && row.Max > 0 && row.Score >= row.Max),
                Waiting = group.Count(row => row.NeedsManual && row.GradedAt == null), Last = group.Max(row => row.AnsweredAt)
            }).OrderByDescending(group => group.Last).Take(500).ToListAsync(cancellationToken);
        return groups.Select(group => new TeacherQuestionSummary(group.ContentId, group.Title ?? "", group.Manual > 0, group.Answered, group.FirstCorrect,
            group.Correct, group.Waiting, group.Last)).ToArray();
    }

    /// <summary>Only the answers of the students of one class of the teacher (every answer when no class is given).</summary>
    private IQueryable<TeacherItemAnswer> OfClass(IQueryable<TeacherItemAnswer> query, Guid teacherId, Guid? classId) => classId is not { } id ? query
        : query.Where(row => db.ClassMembers.Any(member => member.ClassId == id && member.StudentId == row.StudentId)
            && db.Classes.Any(klass => klass.Id == id && klass.OwnerId == teacherId));

    public async Task<TeacherAnswerRow?> GradeAsync(Guid teacherId, Guid answerId, GradeAnswerRequest request, CancellationToken cancellationToken)
    {
        var answer = await db.TeacherAnswers.FirstOrDefaultAsync(row => row.Id == answerId && row.TeacherId == teacherId, cancellationToken);
        if (answer is null) return null;
        // The teacher may correct a grade later; the answer itself stays closed.
        var again = answer.GradedAt is not null;
        answer.Grade(request.Percent, request.Note, clock.GetUtcNow().UtcDateTime);
        await db.SaveChangesAsync(cancellationToken);
        await notifier.NotifyAsync([answer.StudentId], "teacher-answer-graded", (again ? "Öğretmenin puanını güncelledi: " : "Öğretmenin cevabını değerlendirdi: ") + answer.Title,
            $"Puanın %{request.Percent}.", $"/icerik/{answer.ContentId}?ogretmen={answer.TopicId}", cancellationToken);
        return Row(answer, await NamesAsync(teacherId, [answer.StudentId], cancellationToken));
    }

    private async Task<IReadOnlyList<(TeacherWrittenItem View, Guid TeacherId)>> ItemsAsync(Guid studentId, Guid topicId, CancellationToken cancellationToken)
    {
        var teachers = await TeachersAsync(studentId, cancellationToken);
        if (teachers.Count == 0) return [];
        var items = await content.TeacherItemsAsync(topicId, teachers.Keys.ToArray(), cancellationToken);
        return items.Where(item => teachers.ContainsKey(item.TeacherId))
            .Select(item => (new TeacherWrittenItem(item.ContentId, item.VersionNo, item.Type, item.Title, teachers[item.TeacherId]), item.TeacherId)).ToArray();
    }

    /// <summary>The students' names as they joined the teacher's classes.</summary>
    private async Task<Dictionary<Guid, string>> NamesAsync(Guid teacherId, Guid[] studentIds, CancellationToken cancellationToken)
    {
        var members = await (from member in db.ClassMembers.AsNoTracking() join klass in db.Classes.AsNoTracking() on member.ClassId equals klass.Id
                             where klass.OwnerId == teacherId && studentIds.Contains(member.StudentId)
                             select new { member.StudentId, member.DisplayName }).ToListAsync(cancellationToken);
        return members.GroupBy(row => row.StudentId).ToDictionary(group => group.Key, group => group.First().DisplayName);
    }

    private static MyTeacherAnswer Mine(TeacherItemAnswer answer)
    {
        using var document = JsonDocument.Parse(answer.Response);
        return new MyTeacherAnswer(document.RootElement.Clone(), answer.NeedsManual, answer.Correct, answer.Attempts, answer.AnsweredAt,
            answer.GradePercent, answer.GradeNote, answer.GradedAt);
    }

    private static TeacherAnswerRow Row(TeacherItemAnswer answer, Dictionary<Guid, string> names) => new(answer.Id, answer.ContentId, answer.Title,
        answer.StudentId, names.GetValueOrDefault(answer.StudentId, "Öğrenci"), answer.NeedsManual, answer.Correct, answer.FirstCorrect, answer.Attempts,
        answer.AnsweredAt, answer.NeedsManual ? Written(answer.Response) : null, answer.GradePercent, answer.GradeNote, answer.GradedAt);

    /// <summary>The words of an open-ended answer (the text of each part).</summary>
    private static string Written(string response)
    {
        using var document = JsonDocument.Parse(response);
        return document.RootElement.TryGetProperty("parts", out var parts) && parts.ValueKind == JsonValueKind.Object
            ? string.Join("\n\n", parts.EnumerateObject().Where(part => part.Value.ValueKind == JsonValueKind.String).Select(part => part.Value.GetString()))
            : "";
    }

    public async Task<ReportView> ReportAsync(Guid studentId, ReportRequest request, CancellationToken cancellationToken)
    {
        if (request.ContentId == Guid.Empty || request.VersionNo < 1)
            throw new EduPlatform.Shared.Kernel.Exceptions.BusinessRuleException("Learning.ReportTarget", "Bildirilen içerik bulunamadı.");
        var open = await db.Reports.FirstOrDefaultAsync(row => row.StudentId == studentId && row.ContentId == request.ContentId
            && row.Status == ContentReportStatus.Open, cancellationToken);
        if (open is not null) return View(open);
        var report = ContentReport.Create(studentId, request.ContentId, request.VersionNo, request.Reason, request.Note, clock.GetUtcNow().UtcDateTime);
        db.Reports.Add(report);
        await db.SaveChangesAsync(cancellationToken);
        return View(report);
    }

    public async Task<Paged<ReportView>> ReportsAsync(ReportQuery filter, CancellationToken cancellationToken)
    {
        var status = filter.Closed ? ContentReportStatus.Closed : ContentReportStatus.Open;
        var query = db.Reports.AsNoTracking().Where(row => row.Status == status);
        if (!string.IsNullOrWhiteSpace(filter.Reason)) { var reason = filter.Reason.Trim(); query = query.Where(row => row.Reason == reason); }
        if (Paging.Pattern(filter.Search) is { } pattern) query = query.Where(row => row.Note != null && EF.Functions.ILike(row.Note.Replace("İ", "i").Replace("I", "i").Replace("ı", "i"), pattern, "\\"));
        var (page, size) = Paging.Clamp(filter.Page, filter.PageSize);
        var total = await query.CountAsync(cancellationToken);
        var ordered = filter.Closed ? query.OrderByDescending(row => row.ClosedAt).ThenBy(row => row.Id) : query.OrderBy(row => row.CreatedAt).ThenBy(row => row.Id);
        var rows = await ordered.Skip((page - 1) * size).Take(size).ToListAsync(cancellationToken);
        return new Paged<ReportView>(rows.Select(View).ToArray(), total, page, size);
    }

    public async Task<ReportView?> CloseAsync(Guid reportId, Guid by, CloseReportRequest request, CancellationToken cancellationToken)
    {
        var report = await db.Reports.FirstOrDefaultAsync(row => row.Id == reportId, cancellationToken);
        if (report is null) return null;
        if (report.Status == ContentReportStatus.Open)
        {
            report.Close(by, request.Resolution, clock.GetUtcNow().UtcDateTime);
            await db.SaveChangesAsync(cancellationToken);
        }
        return View(report);
    }

    /// <summary>The student's teachers (owners of the classes they are in) whose seat covers them, with a class name each.</summary>
    private async Task<Dictionary<Guid, string>> TeachersAsync(Guid studentId, CancellationToken cancellationToken)
    {
        var classes = await (from member in db.ClassMembers.AsNoTracking() join klass in db.Classes.AsNoTracking() on member.ClassId equals klass.Id
                             where member.StudentId == studentId && klass.ArchivedAt == null orderby klass.CreatedAt
                             select new { klass.OwnerId, klass.Name }).ToListAsync(cancellationToken);
        var teachers = new Dictionary<Guid, string>();
        foreach (var row in classes.GroupBy(row => row.OwnerId))
            if (await seats.CoversAsync(row.Key, studentId, cancellationToken)) teachers[row.Key] = row.First().Name;
        return teachers;
    }

    private static ReportView View(ContentReport report) => new(report.Id, report.ContentId, report.VersionNo, report.Reason, report.Note,
        report.Status.ToString(), report.CreatedAt, report.ClosedAt, report.Resolution);
}
