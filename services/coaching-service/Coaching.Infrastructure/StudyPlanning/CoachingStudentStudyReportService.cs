using EduPlatform.Shared.Curriculum;
using Coaching.Application.Authorization;
using Coaching.Application.StudyPlanning;
using Coaching.Domain.Entities;
using Coaching.Domain.Enums;
using Coaching.Infrastructure.Data;
using EduPlatform.Shared.Kernel.Exceptions;
using Microsoft.EntityFrameworkCore;

namespace Coaching.Infrastructure.StudyPlanning;

public sealed class CoachingStudentStudyReportService(CoachingDbContext db, ICoachingAccessPolicy access,
    ICurriculumClient curriculum, CoachingStudyPlanAccess? staffAccess = null) : IStudentStudyReportService
{
    public async Task<StudentStudyReport> GetForStudentAsync(Guid studentId, DateOnly fromDate, DateOnly toDate,
        CancellationToken cancellationToken = default)
    {
        if (staffAccess is null) throw new BusinessRuleException("Authorization.Forbidden", "Personel erişimi doğrulanamadı.");
        await staffAccess.RequireAsync(studentId, cancellationToken);
        return await ReadAsync(db, curriculum, studentId, fromDate, toDate, cancellationToken);
    }
    public async Task<StudentStudyReport> GetAsync(DateOnly fromDate, DateOnly toDate, CancellationToken cancellationToken = default)
    {
        if (access.CurrentUserId is not { } student || !access.IsCurrentStudent(student))
            throw new BusinessRuleException("Authorization.Forbidden", "Bu rapor yalnız öğrencinin kendi hesabında kullanılabilir.");
        return await ReadAsync(db, curriculum, student, fromDate, toDate, cancellationToken);
    }

    public const int MaxWeeks = 12;
    public async Task<IReadOnlyList<StudyWeekTotals>> GetWeeksAsync(DateOnly fromDate, int weeks, CancellationToken cancellationToken = default)
    {
        if (access.CurrentUserId is not { } student || !access.IsCurrentStudent(student))
            throw new BusinessRuleException("Authorization.Forbidden", "Bu rapor yalnız öğrencinin kendi hesabında kullanılabilir.");
        return await WeeksAsync(db, student, fromDate, weeks, cancellationToken);
    }

    /// <summary>
    /// T7 week totals of one student; shared by the student's own report and (V3) the parent child page, whose callers
    /// authorize the reader first.
    /// </summary>
    internal static async Task<IReadOnlyList<StudyWeekTotals>> WeeksAsync(CoachingDbContext db, Guid student, DateOnly fromDate, int weeks,
        CancellationToken cancellationToken)
    {
        if (weeks is < 1 or > MaxWeeks) throw new ArgumentOutOfRangeException(nameof(weeks));
        var toDate = fromDate.AddDays(weeks * 7 - 1);
        // One read for the whole span; each week is calculated exactly like a single-week report of the same rows.
        var rows = await CoachingStudyWorkReports.ReadAsync(db, student, fromDate, toDate, cancellationToken);
        return Enumerable.Range(0, weeks).Select(index =>
        {
            var from = fromDate.AddDays(index * 7); var to = from.AddDays(6);
            var report = CoachingStudyWorkReports.Calculate(from, to, rows);
            return new StudyWeekTotals(from, to, report.ScheduledTasks, report.CompletedTasks, report.ActualMinutes);
        }).ToArray();
    }

    internal static async Task<StudentStudyReport> ReadAsync(CoachingDbContext db, ICurriculumClient? curriculum, Guid student,
        DateOnly fromDate, DateOnly toDate, CancellationToken cancellationToken)
    {
        StudyReportCalculator.ValidatePeriod(fromDate, toDate);
        // Goals are a current snapshot, not historical progress in the selected task/exam period.
        var goals = await db.AcademicGoals.AsNoTracking().Where(x => x.StudentId == student)
            .OrderBy(x => x.IsCompleted).ThenBy(x => x.TargetDate).ThenBy(x => x.Id)
            .Select(x => new StudyGoalReport(x.Id, x.Title, x.SetByTeacherId.HasValue ? "TeacherSet" : "Unspecified",
                x.CurrentProgress, x.IsCompleted, x.TargetDate, x.TargetScore, x.TargetExamType, x.TargetSubject, x.TargetMaxScore))
            .Take(1001).ToListAsync(cancellationToken);
        if (goals.Count > 1000) throw new BusinessRuleException("StudyPlanning.GoalReportLimit",
            "Hedef sayısı rapor sınırını aşıyor. Hedefleri Hedefler ekranından inceleyebilirsiniz.");
        var rows = await CoachingStudyWorkReports.ReadAsync(db,student,fromDate,toDate,cancellationToken);
        var report = CoachingStudyWorkReports.Calculate(fromDate,toDate,rows);
        var topicIds = report.Topics.Where(x => x.TopicId.HasValue).Select(x => x.TopicId!.Value).ToArray();
        // ADR-003 B3.4b: topic names are the curriculum service's (a reader built without the client shows the topics unnamed).
        var names = curriculum is null ? new Dictionary<Guid, string>() : await CoachingStudyCatalog.TopicNamesAsync(curriculum, topicIds, cancellationToken);
        var start = fromDate.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
        var end = toDate.ToDateTime(TimeOnly.MaxValue, DateTimeKind.Utc);
        var exams = await db.ExamResults.AsNoTracking()
            // Paket I4: a result saved without a score has none to average or to count as score evidence; its lesson answers still count.
            .Where(x => x.StudentId == student && x.Exam.ExamDate >= start && x.Exam.ExamDate <= end)
            .OrderBy(x => x.Exam.ExamDate).ThenBy(x => x.Id)
            .Select(x => new { ResultId = x.Id, x.ExamId, x.Exam.ExamDate, x.Exam.StudentOwnerId, x.Exam.ExamType, x.Exam.MaxScore, x.Score, x.HasNoScore, x.LessonAnswersJson })
            .Take(1001).ToListAsync(cancellationToken);
        if (exams.Count > 1000) throw ReportLimit();
        var evidence = exams.Where(x => !x.HasNoScore).Select(x => new GoalScoreEvidence(x.ResultId, x.ExamId,
            x.StudentOwnerId.HasValue ? "StudentReported" : "TeacherRecorded", x.ExamType,
            x.MaxScore, x.Score, x.ExamDate)).ToArray();
        var groups = exams.Where(x => x.MaxScore > 0 && !x.HasNoScore).GroupBy(x => new { Source = x.StudentOwnerId.HasValue ? "StudentReported" : "TeacherRecorded", x.ExamType, x.MaxScore })
            .Select(g => new StudyExamGroup(g.Key.Source, g.Key.ExamType, g.Key.MaxScore, g.Count(),
                decimal.Round(g.Average(x => 100m * x.Score / x.MaxScore), 1)))
            .OrderBy(x => x.Source).ThenBy(x => x.ExamType).ThenBy(x => x.MaxScore).ToArray();
        var lessons = exams.Where(x => x.LessonAnswersJson is not null).SelectMany(x =>
            (System.Text.Json.JsonSerializer.Deserialize<LessonAnswerStatistics[]>(x.LessonAnswersJson!) ?? [])
                .Select(l => new { Source = x.StudentOwnerId.HasValue ? "StudentReported" : "TeacherRecorded", x.ExamType, Lesson = l }))
            .GroupBy(x => new { x.Source, x.ExamType, x.Lesson.LessonId, x.Lesson.TopicId })
            .Select(g => new StudyLessonResult(g.Key.Source, g.Key.ExamType, g.Key.LessonId, g.Key.TopicId,
                g.Last().Lesson.LessonName, g.Last().Lesson.TopicName, g.Sum(x => (long)x.Lesson.QuestionCount),
                g.Sum(x => (long)x.Lesson.Correct), g.Sum(x => (long)x.Lesson.Wrong), g.Sum(x => (long)x.Lesson.Empty)))
            .OrderBy(x => x.LessonId).ThenBy(x => x.TopicId).ThenBy(x => x.ExamType).ToArray();
        return report with { Topics = report.Topics.Select(x => x with {
            TopicName = x.TopicId.HasValue ? names.GetValueOrDefault(x.TopicId.Value) : null }).ToArray(),
            ExamGroups = groups, LessonResults = lessons, Goals = goals.Select(goal => goal with {
                ScoreAssessment = GoalScoreCalculator.Calculate(goal.TargetScore, goal.TargetMaxScore,
                    goal.TargetExamType, goal.TargetSubject, evidence) }).ToArray() };
    }
    private static BusinessRuleException ReportLimit() => new("StudyPlanning.ReportLimit",
        "Bu dönem çok fazla kayıt içeriyor. Tam rapor için daha kısa bir tarih aralığı seçin.");
}
