using System.Globalization;
using Coaching.Application.StudyPlanning;
using EduPlatform.Shared.Curriculum;

namespace Coaching.Infrastructure.StudyPlanning;

/// <summary>
/// The study topic search (teachers' topic picker). ADR-003 B3.4b: the lessons, units and topics are the curriculum service's
/// (<see cref="CoachingStudyCatalog"/>); the rules are the old ones: active leaf topics in active units and lessons of an active
/// exam, searched in the topic, lesson and unit names (case and Turkish letters as the student writes them).
/// </summary>
public sealed class CoachingTopicSearchService(ICurriculumClient curriculum) : IStudyTopicSearchService
{
    private static readonly CompareInfo Turkish = CultureInfo.GetCultureInfo("tr-TR").CompareInfo;

    public async Task<TargetSearchPage<StudyTopicView>> SearchAsync(string? search, int? gradeNumber, string? examCode,
        int pageNumber, int pageSize, CancellationToken cancellationToken = default)
    {
        search = search?.Trim();
        examCode = string.IsNullOrWhiteSpace(examCode) ? null : examCode.Trim().ToUpperInvariant();
        var exams = await curriculum.ListExamsAsync(cancellationToken);
        if (pageNumber is < 1 or > 10000 || pageSize is < 1 or > 50 || search?.Length > 200
            || gradeNumber is < 1 or > 12 || (examCode != null && !exams.Any(x => x.Code == examCode)))
            throw new ArgumentException("Arama filtrelerini kontrol edin.");
        var activeExams = exams.Where(x => x.IsActive).Select(x => x.Code).ToHashSet(StringComparer.Ordinal);
        var catalog = new CoachingStudyCatalog(curriculum);
        var lessons = (await catalog.AllLessonsAsync(cancellationToken)).Where(x => x.IsActive
            && (x.ExamCode == null || activeExams.Contains(x.ExamCode))
            && (gradeNumber == null || x.GradeNumber == gradeNumber) && (examCode == null || x.ExamCode == examCode)).ToArray();
        var query = (await catalog.TopicsAsync(lessons, null, cancellationToken)).AsEnumerable();
        if (!string.IsNullOrEmpty(search))
            query = query.Where(x => Contains(x.Topic.Name, search) || Contains(x.Lesson.Name, search) || Contains(x.Unit.Name, search));
        var found = query.ToArray();
        var items = found.OrderBy(x => x.Lesson.Name, CoachingStudyCatalog.TurkishOrder).ThenBy(x => x.Unit.Name, CoachingStudyCatalog.TurkishOrder)
            .ThenBy(x => x.Topic.Name, CoachingStudyCatalog.TurkishOrder).ThenBy(x => x.Id)
            .Skip((pageNumber - 1) * pageSize).Take(pageSize)
            .Select(x => new StudyTopicView(x.Id, x.Topic.Name, x.Lesson.Name, x.Unit.Name, x.Lesson.GradeNumber, x.Lesson.ExamCode,
                x.Topic.EstimatedMinutes, x.LessonId))
            .ToList();
        return new(items, found.Length, pageNumber, pageSize);
    }

    private static bool Contains(string text, string search) =>
        Turkish.IndexOf(text, search, CompareOptions.IgnoreCase) >= 0;
}
