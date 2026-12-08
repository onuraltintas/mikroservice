using Coaching.Domain.Entities;
using Coaching.Infrastructure.Data;
using EduPlatform.Shared.Curriculum;
using Microsoft.EntityFrameworkCore;

namespace Coaching.Infrastructure.StudyPlanning;

/// <summary>An outcome a student can plan, with the minutes of its latest published estimate (or of the topic's share of it).</summary>
public sealed record PublishedStudyOutcome(Guid OutcomeId, string Code, string Name, Guid EstimateId, int EstimateNumber,
    int LearningMinutes, int PracticeMinutes, int CheckMinutes, int TotalMinutes, string EditionCode, int? OfficialLessonPeriods,
    bool IsTopicShare = false, string? ScopeDescription = null,string SourceKind="Official");

/// <summary>
/// ADR-003 B4a: the student's outcome list and the automatic plan read a topic's published outcomes from the curriculum service.
/// Koçluk's own outcome catalog service (administration, imports) was removed; the curriculum service manages the outcomes.
/// </summary>
public static class StudyOutcomeReader
{
    public static async Task<int> AcademicYearAsync(CoachingDbContext db, Guid student, CancellationToken ct)
        => await db.StudentLearningContexts.Where(x => x.StudentUserId == student).Select(x => (int?)x.AcademicYearStart).SingleOrDefaultAsync(ct)
            ?? (DateTime.UtcNow.Month >= 9 ? DateTime.UtcNow.Year : DateTime.UtcNow.Year - 1);

    /// <summary>
    /// ADR-003 B3.4c: a topic's published outcomes for the year, from the curriculum service (the student's outcome list and the
    /// automatic plan): an active
    /// leaf topic of an active lesson, approved links, the latest published estimate, a split estimate only with the topic's share.
    /// </summary>
    public static async Task<IReadOnlyList<PublishedStudyOutcome>> ReadPublishedAsync(ICurriculumClient curriculum, Guid topicId, int academicYear,
        CancellationToken ct, StudentLearningContext? context = null)
    {
        if (academicYear is < 2000 or > 2200) throw new ArgumentException("Geçerli eğitim yılı seçin.");
        var node = (await curriculum.ResolveAsync([topicId], ct)).GetValueOrDefault(topicId);
        if (node is not { Kind: "topic", LessonId: { } lessonId }) return [];
        var catalog = new Coaching.Infrastructure.StudyPlanning.CoachingStudyCatalog(curriculum);
        var lessons = await catalog.ActiveLessonsAsync([lessonId], ct);
        var topic = (await catalog.TopicsAsync(lessons, null, ct)).Where(x => x.Id == topicId).ToArray();
        return (await catalog.OutcomeRowsAsync(topic, context, academicYear, ct))
            .Where(x => x.Estimate is not null && (x.Share is not null || !x.RequiresShare))
            .OrderBy(x => x.Outcome.DisplayOrder)
            .Select(x => new PublishedStudyOutcome(x.Outcome.Id, x.Outcome.Code, x.Outcome.Name, x.Estimate!.Id, x.Estimate.Number,
                x.Share?.LearningMinutes ?? x.Estimate.LearningMinutes, x.Share?.PracticeMinutes ?? x.Estimate.PracticeMinutes,
                x.Share?.CheckMinutes ?? x.Estimate.CheckMinutes, x.Share?.TotalMinutes ?? x.Estimate.TotalMinutes,
                x.Edition.Code, x.Outcome.LessonPeriods, x.Share is not null, x.Share?.ScopeDescription, x.Outcome.SourceKind))
            .ToArray();
    }

}
