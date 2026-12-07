using Coaching.Domain.Entities;
using Coaching.Infrastructure.Data;
using EduPlatform.Shared.Curriculum;
using Microsoft.EntityFrameworkCore;
using Shared.Curriculum.Testing;

namespace Coaching.Curriculum.IntegrationTests;

/// <summary>
/// ADR-003 B3.3 (transition): Koçluk reads exams and their sessions from the curriculum service. Tests written against
/// Koçluk's own exam table seed it as before; <see cref="ExamsOf"/> copies it into the in-memory curriculum service at every
/// read, <see cref="SyncExamsFrom"/> once (ids, codes, names, active flags and sessions as they are). B4 removes Koçluk's table; the tests then seed the client only.
/// </summary>
public static class CurriculumMirror
{
    public static InMemoryCurriculumClient SyncExamsFrom(this InMemoryCurriculumClient curriculum, CoachingDbContext db)
    {
        var exams = db.Set<StudyCatalogExam>().AsNoTracking().Include(x => x.Sessions).ToList();
        curriculum.Exams.Clear();
        curriculum.ExamSessions.Clear();
        foreach (var exam in exams)
        {
            curriculum.Exams.Add(new CurriculumExam(exam.Id, exam.Code, exam.Name, exam.DisplayOrder, exam.IsActive));
            curriculum.ExamSessions.AddRange(exam.Sessions.Select(x =>
                new CurriculumExamSession(x.Id, exam.Id, exam.Code, x.Date, x.Label, x.ApplicationStart, x.ApplicationEnd)));
        }
        return curriculum;
    }

    /// <summary>A client that reads Koçluk's exams and sessions as they are at each call (tests change them as they go).</summary>
    public static InMemoryCurriculumClient ExamsOf(CoachingDbContext db)
    {
        var curriculum = new InMemoryCurriculumClient();
        curriculum.BeforeRead = () => curriculum.SyncExamsFrom(db);
        return curriculum;
    }
}
