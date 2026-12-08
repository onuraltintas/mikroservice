using Coaching.Domain.Entities;
using Coaching.Infrastructure.Data;
using EduPlatform.Shared.Kernel.Exceptions;
using Microsoft.EntityFrameworkCore;

namespace Coaching.Infrastructure.StudyPlanning;

/// <param name="Id">A curriculum id (lesson, topic, outcome, curriculum version, exam session) or a target id (school, programme).</param>
/// <param name="Students">Students whose own data names it: course preferences, topic states, plan tasks, learning context, goals.</param>
/// <param name="Tasks">Study plan tasks on it (a topic's tasks, or tasks linked to an outcome).</param>
/// <param name="OpenTasks">Those tasks not completed yet.</param>
public sealed record CoachingCurriculumUsage(Guid Id, int Students, int Tasks, int OpenTasks);

/// <summary>
/// ADR-003 A4 (09.12.2026): how much Koçluk's student data uses a curriculum record. The curriculum belongs to the curriculum
/// service, the students' plans to Koçluk; the panel asks here before it deactivates or moves a record. Counts only: no
/// student is named.
/// </summary>
public sealed class CoachingCurriculumUsageReader(CoachingDbContext db)
{
    public const int MaxIds = 500;

    public async Task<IReadOnlyList<CoachingCurriculumUsage>> ReadAsync(IReadOnlyCollection<Guid>? ids, CancellationToken ct)
    {
        var wanted = (ids ?? []).Where(x => x != Guid.Empty).Distinct().ToArray();
        if (wanted.Length is 0 or > MaxIds) throw new BusinessRuleException("Usage.Ids", $"1–{MaxIds} kayıt kimliği gönderin.");

        var students = wanted.ToDictionary(x => x, _ => new HashSet<Guid>());
        var tasks = wanted.ToDictionary(x => x, _ => (Total: 0, Open: 0));

        foreach (var row in await (from p in db.StudentCoursePreferences.AsNoTracking()
                                   join c in db.StudentLearningContexts.AsNoTracking() on p.ContextId equals c.Id
                                   where wanted.Contains(p.LessonId)
                                   select new { Id = p.LessonId, Student = c.StudentUserId }).ToListAsync(ct))
            students[row.Id].Add(row.Student);

        foreach (var row in await (from s in db.StudentTopicStates.AsNoTracking()
                                   join c in db.StudentLearningContexts.AsNoTracking() on s.ContextId equals c.Id
                                   where wanted.Contains(s.TopicId)
                                   select new { Id = s.TopicId, Student = c.StudentUserId }).ToListAsync(ct))
            students[row.Id].Add(row.Student);

        foreach (var row in await db.StudentLearningContexts.AsNoTracking()
                     .Where(c => (c.CurriculumVersionId != null && wanted.Contains(c.CurriculumVersionId.Value))
                                 || (c.TargetExamSessionId != null && wanted.Contains(c.TargetExamSessionId.Value)))
                     .Select(c => new { c.CurriculumVersionId, c.TargetExamSessionId, c.StudentUserId }).ToListAsync(ct))
        {
            if (row.CurriculumVersionId is { } version && students.TryGetValue(version, out var byVersion)) byVersion.Add(row.StudentUserId);
            if (row.TargetExamSessionId is { } session && students.TryGetValue(session, out var bySession)) bySession.Add(row.StudentUserId);
        }

        foreach (var row in await db.AcademicGoals.AsNoTracking()
                     .Where(g => (g.TargetSchoolId != null && wanted.Contains(g.TargetSchoolId.Value))
                                 || (g.TargetUniversityProgramId != null && wanted.Contains(g.TargetUniversityProgramId.Value)))
                     .Select(g => new { g.TargetSchoolId, g.TargetUniversityProgramId, g.StudentId }).ToListAsync(ct))
        {
            if (row.TargetSchoolId is { } school && students.TryGetValue(school, out var bySchool)) bySchool.Add(row.StudentId);
            if (row.TargetUniversityProgramId is { } program && students.TryGetValue(program, out var byProgram)) byProgram.Add(row.StudentId);
        }

        foreach (var row in await db.StudyPlanTasks.AsNoTracking()
                     .Where(t => t.TopicId != null && wanted.Contains(t.TopicId.Value))
                     .Select(t => new { Id = t.TopicId!.Value, t.StudentId, t.IsCompleted }).ToListAsync(ct))
            Count(row.Id, row.StudentId, row.IsCompleted);

        foreach (var row in await (from o in db.Set<StudyPlanTaskOutcome>().AsNoTracking()
                                   join t in db.StudyPlanTasks.AsNoTracking() on o.TaskId equals t.Id
                                   where wanted.Contains(o.OutcomeId)
                                   select new { Id = o.OutcomeId, t.StudentId, t.IsCompleted }).ToListAsync(ct))
            Count(row.Id, row.StudentId, row.IsCompleted);

        return wanted.Select(id => new CoachingCurriculumUsage(id, students[id].Count, tasks[id].Total, tasks[id].Open)).ToArray();

        void Count(Guid id, Guid student, bool completed)
        {
            students[id].Add(student);
            var (total, open) = tasks[id];
            tasks[id] = (total + 1, open + (completed ? 0 : 1));
        }
    }
}
