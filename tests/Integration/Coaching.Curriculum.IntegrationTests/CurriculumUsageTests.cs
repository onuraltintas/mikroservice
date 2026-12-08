using Coaching.Domain.Entities;
using Coaching.Infrastructure.StudyPlanning;
using EduPlatform.Shared.Kernel.Exceptions;

namespace Coaching.Curriculum.IntegrationTests;

/// <summary>ADR-003 A4: the panel asks Koçluk how many students' data uses a curriculum record (counts only).</summary>
public sealed class CurriculumUsageTests
{
    [Fact]
    public async Task Topics_and_outcomes_count_the_students_and_tasks_that_use_them()
    {
        await using var f = new CoachingFixtures.Fixture();
        var topic = await f.Seed();
        var outcome = f.Catalog.Single<StudyCatalogOutcome>();
        var task = f.Db.StudyPlanTasks.Single();
        var open = StudyPlanTask.Create(f.Db.StudyPlanRevisions.Single(), new(2026, 10, 21), "Çarpanlar tekrar", 20, topic.Id);
        f.Db.Add(open); await f.Db.SaveChangesAsync();
        var unused = Guid.NewGuid();

        var usage = (await new CoachingCurriculumUsageReader(f.Db).ReadAsync([topic.Id, outcome.Id, unused, topic.Id], default)).ToDictionary(x => x.Id);

        Assert.Equal(3, usage.Count);
        Assert.Equal(new CoachingCurriculumUsage(topic.Id, 1, 2, 1), usage[topic.Id]);
        Assert.Equal(new CoachingCurriculumUsage(outcome.Id, 1, 1, 0), usage[outcome.Id]);
        Assert.Equal(new CoachingCurriculumUsage(unused, 0, 0, 0), usage[unused]);
        Assert.Equal(task.StudentId, open.StudentId);
    }

    [Fact]
    public async Task Lessons_versions_sessions_and_targets_count_students_from_their_own_records()
    {
        await using var f = new CoachingFixtures.Fixture();
        var student = Guid.NewGuid();
        var lesson = Guid.NewGuid(); var topic = Guid.NewGuid(); var school = Guid.NewGuid();
        var context = StudentLearningContext.Create(student, 2026, LearningPurpose.Lgs, 2027, null, null);
        f.Db.Add(context); await f.Db.SaveChangesAsync();
        f.Db.Add(StudentCoursePreference.Create(context.Id, lesson, 1, 3));
        f.Db.Add(StudentTopicState.Create(context.Id, topic, DeclaredTopicStatus.Studied, student));
        var goal = AcademicGoal.Create(student, "Fen lisesi", Coaching.Domain.Enums.GoalCategory.ExamPreparation);
        goal.SetCatalogTarget(null, school);
        f.Db.Add(goal); await f.Db.SaveChangesAsync();

        var usage = (await new CoachingCurriculumUsageReader(f.Db).ReadAsync([lesson, topic, school], default)).ToDictionary(x => x.Id);

        Assert.Equal(1, usage[lesson].Students);
        Assert.Equal(1, usage[topic].Students);
        Assert.Equal(0, usage[topic].Tasks);
        Assert.Equal(1, usage[school].Students);
    }

    [Fact]
    public async Task No_ids_or_too_many_are_refused()
    {
        await using var f = new CoachingFixtures.Fixture();
        var reader = new CoachingCurriculumUsageReader(f.Db);
        await Assert.ThrowsAsync<BusinessRuleException>(() => reader.ReadAsync([], default));
        await Assert.ThrowsAsync<BusinessRuleException>(() => reader.ReadAsync(Enumerable.Range(0, 501).Select(_ => Guid.NewGuid()).ToArray(), default));
    }
}
