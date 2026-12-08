using Coaching.Curriculum.IntegrationTests;
using Coaching.Application.Authorization;
using Coaching.Application.StudyPlanning;
using Coaching.Domain.Entities;
using Coaching.Domain.Profiles;
using Coaching.Infrastructure.StudyPlanning;
using EduPlatform.Shared.Kernel.Exceptions;
using Microsoft.EntityFrameworkCore;

namespace Identity.API.IntegrationTests;

public sealed class CoachingLearningSetupTests
{
    [Fact]
    public async Task ReadDoesNotCreateContext_AndIncompleteSetupKeepsExistingWork()
    {
        await using var f = await Fixture.Create();
        var revision = StudyPlanRevision.Create(f.Student, Guid.NewGuid(), 1, "Koçumun planı"); revision.Activate();
        var task = StudyPlanTask.Create(revision, new(2026, 10, 16), "Korunacak çalışma", 30); task.Complete(25);
        f.Db.AddRange(revision, task); await f.Db.SaveChangesAsync();
        var result = await f.Service.GetAsync(default);
        Assert.Null(result.Context); Assert.Equal("Purpose", result.NextStep);
        Assert.Empty(f.Db.StudentLearningContexts);
        Assert.Equal(25, (await f.Db.StudyPlanTasks.SingleAsync()).ActualMinutes);
        Assert.Equal(StudyPlanStatus.Active, (await f.Db.StudyPlanRevisions.SingleAsync()).Status);
    }

    [Fact]
    public async Task DraftResumesAcrossSessions_WithConditionalExamFieldsAndVersionConflicts()
    {
        await using var f = await Fixture.Create();
        var result = await f.Service.SaveAsync(new(null, 2026, LearningPurpose.Yks, 2027, "DIL", "English", [], [], false), default);
        Assert.Equal("Availability", result.NextStep);
        f.Db.ChangeTracker.Clear();
        var resumed = await f.Service.GetAsync(default);
        Assert.Equal("English", resumed.Context!.ForeignLanguage);
        await Assert.ThrowsAsync<BusinessRuleException>(() => f.Service.SaveAsync(new(null, 2026, LearningPurpose.Lgs, 2027, null, null, [], [], false), default));
        await Assert.ThrowsAsync<ArgumentException>(() => f.Service.SaveAsync(new(result.Context!.Version, 2026, LearningPurpose.Yks, 2027, "DIL", null, [], [], false), default));
        await Assert.ThrowsAsync<ArgumentException>(() => f.Service.SaveAsync(new(result.Context!.Version, 2026, LearningPurpose.Lgs, null, null, null, [], [], false), default));
        Assert.Single(f.Db.StudentLearningContexts);
    }

    [Fact]
    public async Task PublishedCatalogIsScoped_UnknownDurationsAreVisible_AndStatementsAreNotMastery()
    {
        await using var f = await Fixture.Create();
        await f.Grade(8);
        var catalog = CurriculumVersion.Create("test-2026", "Test programı", "v1", 2026, 2026, "Test kaynağı", null);
        catalog.SetPublished(true);
        // KM8: only exam lessons; a lesson of another exam is out of scope.
        var lesson = StudyCatalogLesson.Create("test", "math", "Matematik", 8, "LGS");
        lesson.AssignCurriculum(catalog.Id); lesson.SetActive(true);
        var wrongGrade = StudyCatalogLesson.Create("test", "wrong", "TYT Matematik", null, "TYT");
        wrongGrade.AssignCurriculum(catalog.Id); wrongGrade.SetActive(true);
        var unit = StudyCatalogUnit.Create("test", "unit", lesson.Id, "Sayılar", 1); unit.SetActive(true);
        var topic = StudyCatalogTopic.Create("test", "topic", lesson.Id, unit.Id, "Doğal sayılar", null, 1); topic.SetActive(true);
        TestCatalog.For(f.Db).AddRange(catalog, lesson, wrongGrade, unit, topic); await f.Db.SaveChangesAsync();
        var saved = await f.Service.SaveAsync(new(null, 2026, LearningPurpose.Lgs, 2027, null, null, [], [], false), default);
        var choices = await f.Service.GetCatalogAsync(lesson.Id, 1, default);
        Assert.Single(choices.Lessons); Assert.Equal(1, choices.MissingDurationCount);
        Assert.Null(Assert.Single(choices.Topics.Items).EstimatedMinutes);
        // PR #128 review M2: the refused course is named.
        Assert.Equal(wrongGrade.Id, (await Assert.ThrowsAsync<LearningCourseException>(() => f.Service.SaveAsync(new(saved.Context!.Version, 2026, LearningPurpose.Lgs, 2027, null, null,
            [new(wrongGrade.Id, 1, null)], [], false), default))).LessonId);
        var hours = StudyAvailability.Create(f.Student, "Europe/Istanbul");
        hours.ReplaceWindows([new(DayOfWeek.Monday, 1020, 1080)]); f.Db.Add(hours); await f.Db.SaveChangesAsync();
        var ready = await f.Service.SaveAsync(new(saved.Context!.Version, 2026, LearningPurpose.Lgs, 2027, null, null,
            [new(lesson.Id, 1, 3)], [new(topic.Id, DeclaredTopicStatus.Studied)], true), default);
        Assert.True(ready.IsReady); Assert.Equal("Preview", ready.NextStep);
        Assert.Equal("StudentDeclaration", Assert.Single(ready.Context!.TopicStates).Source);
        Assert.Equal(f.Student, Assert.Single(ready.Context.TopicStates).UpdatedBy);
        Assert.Contains(ready.Warnings, x => x.Contains("süre"));
        var profile = await f.Db.CoachingStudentProfiles.SingleAsync();
        profile.UpdateEducation(CoachingEducationStatus.Student, 11, null, null, null, null, null, null);
        await f.Db.SaveChangesAsync();
        Assert.False((await f.Service.GetAsync(default)).IsReady);
    }

    [Fact]
    public async Task ProductAccessRevokedOrTeacher_CannotReadOrWriteStudentSetup()
    {
        await using var f = await Fixture.Create();
        f.Actor.Roles = ["Teacher"];
        await Assert.ThrowsAsync<BusinessRuleException>(() => f.Service.GetAsync(default));
        f.Actor.Roles = ["Student"];
        f.Accounts.Users[f.Student] = f.Accounts.Users[f.Student] with { HasCoachingAccess = false };
        await Assert.ThrowsAsync<BusinessRuleException>(() => f.Service.GetAsync(default));
    }

    [Fact]
    public void CurriculumAndContext_RejectInvalidValues()
    {
        Assert.Throws<ArgumentException>(() => CurriculumVersion.Create("x", "x", "v1", 2027, 2026, "test", null));
        Assert.Throws<ArgumentException>(() => StudentLearningContext.Create(Guid.Empty, 2026, LearningPurpose.School, null, null, null));
        Assert.Throws<ArgumentException>(() => StudentLearningContext.Create(Guid.NewGuid(), 2026, LearningPurpose.Yks, 2027, "UNKNOWN", null));
    }

    [Fact]
    public async Task UnitsComeInCurriculumOrderEvenWithoutTheirOwnRank()
    {
        // G5 (#42): the approved catalog's units have no DisplayOrder; their upper topics carry lesson-wide ranks (snapshot of
        // 01.11.2026, TYT Matematik). Before, the units came in id order ("Veri, Uzay Geometri, Kümeler, Üçgenler, …").
        await using var f = await Fixture.Create();
        await f.Grade(8);
        var catalog = CurriculumVersion.Create("test-2026", "Test programı", "v1", 2026, 2026, "Test kaynağı", null); catalog.SetPublished(true);
        var lesson = StudyCatalogLesson.Create("test", "math", "Matematik", 8, "LGS"); lesson.AssignCurriculum(catalog.Id); lesson.SetActive(true);
        TestCatalog.For(f.Db).AddRange(catalog, lesson);
        // (unit, the unit's own rank, its upper topics' ranks): only an admin-made unit has its own rank.
        foreach (var (name, own, ranks) in new (string, int?, int[])[] { ("Veri", null, [16, 17]), ("Uzay Geometri", null, [26]),
                     ("Kümeler", null, [7, 8]), ("Üçgenler", null, [18, 22]), ("Mantık", 6, [99]), ("Denklem ve Eşitsizlikler", null, [1, 5]) })
        {
            var unit = StudyCatalogUnit.Create("test", name, lesson.Id, name, own); unit.SetActive(true); TestCatalog.For(f.Db).Add(unit);
            foreach (var rank in ranks.Reverse())
            {
                var parent = StudyCatalogTopic.Create("test", $"{name}-{rank}", lesson.Id, unit.Id, $"{name} {rank}", null, rank); parent.SetActive(true);
                var child = StudyCatalogTopic.Create("test", $"{name}-{rank}-1", lesson.Id, unit.Id, $"{name} {rank}.1", parent.Id, 1, 20); child.SetActive(true);
                TestCatalog.For(f.Db).AddRange(parent, child);
            }
        }
        // Review L4: a passive upper topic does not move its unit (Uzay Geometri stays last).
        var uzay = f.Db.Catalog<StudyCatalogUnit>().Single(x => x.Name == "Uzay Geometri");
        TestCatalog.For(f.Db).Add(StudyCatalogTopic.Create("test", "passive", lesson.Id, uzay.Id, "Pasif üst konu", null, 0));
        await f.Db.SaveChangesAsync();
        await f.Service.SaveAsync(new(null, 2026, LearningPurpose.Lgs, 2027, null, null, [], [], false), default);
        var topics = (await f.Service.GetCatalogAsync(lesson.Id, 1, default)).Topics.Items;
        Assert.Equal(new[] { "Denklem ve Eşitsizlikler", "Mantık", "Kümeler", "Veri", "Üçgenler", "Uzay Geometri" }, topics.Select(x => x.UnitName).Distinct().ToArray());
        Assert.Equal(new[] { "Denklem ve Eşitsizlikler 1.1", "Denklem ve Eşitsizlikler 5.1", "Mantık 99.1", "Kümeler 7.1", "Kümeler 8.1" },
            topics.Take(5).Select(x => x.Name).ToArray());
    }

    // PR #128 review M2: a refused course is named, so Derslerim can open its row.
    [Fact]
    public async Task ARefusedCourseIsNamed()
    {
        await using var f = await Fixture.Create();
        await f.Grade(8);
        var catalog = CurriculumVersion.Create("test-2026", "Test programı", "v1", 2026, 2026, "Test kaynağı", null); catalog.SetPublished(true);
        var lesson = StudyCatalogLesson.Create("test", "math", "Matematik", 8, "LGS"); lesson.AssignCurriculum(catalog.Id); lesson.SetActive(true);
        var other = StudyCatalogLesson.Create("test", "turkish", "Türkçe", 8, "LGS"); other.AssignCurriculum(catalog.Id); other.SetActive(true);
        TestCatalog.For(f.Db).AddRange(catalog, lesson, other); await f.Db.SaveChangesAsync();
        var saved = await f.Service.SaveAsync(new(null, 2026, LearningPurpose.Lgs, 2027, null, null, [], [], false), default);
        var priority = await Assert.ThrowsAsync<LearningCourseException>(() => f.Service.SaveAsync(new(saved.Context!.Version, 2026, LearningPurpose.Lgs, 2027,
            null, null, [new(lesson.Id, 1, null), new(other.Id, 9, null)], [], false), default));
        Assert.Equal(other.Id, priority.LessonId);
        var unknown = Guid.NewGuid();
        var missing = await Assert.ThrowsAsync<LearningCourseException>(() => f.Service.SaveAsync(new(saved.Context!.Version, 2026, LearningPurpose.Lgs, 2027,
            null, null, [new(lesson.Id, 1, null), new(unknown, 1, null)], [], false), default));
        Assert.Equal(unknown, missing.LessonId);
        var result = await new Coaching.API.Controllers.LearningSetupController(f.Service).Save(new(saved.Context!.Version, 2026, LearningPurpose.Lgs, 2027,
            null, null, [new(other.Id, 0, null)], [], false), default);
        var body = System.Text.Json.JsonSerializer.Serialize(Assert.IsType<Microsoft.AspNetCore.Mvc.BadRequestObjectResult>(result).Value);
        Assert.Contains("\"field\":\"courses\"", body); Assert.Contains(other.Id.ToString(), body);
    }

    internal sealed class Fixture : IAsyncDisposable
    {
        public CoachingOwnedProfilePersistenceTests.Fixture Inner { get; } = new();
        public Coaching.Infrastructure.Data.CoachingDbContext Db => Inner.Db;
        public CoachingOwnedProfilePersistenceTests.Actor Actor => Inner.Actor;
        public CoachingOwnedProfilePersistenceTests.FakeAccounts Accounts => Inner.Accounts;
        public Guid Student { get; private set; }
        public CoachingLearningSetupService Service => new(Db, new CoachingAccessPolicy(Actor), Accounts,
            curriculum: Coaching.Curriculum.IntegrationTests.CurriculumMirror.ExamsOf(Db));
        public static async Task<Fixture> Create()
        {
            var f = new Fixture(); f.Student = f.Inner.AddAccount("Student");
            f.Actor.UserId = f.Student; f.Actor.Roles = ["Student"];
            await f.Inner.Store.ProvisionAsync(f.Student, "Student", default);
            var profile = await f.Db.CoachingStudentProfiles.SingleAsync();
            profile.UpdateEducation(CoachingEducationStatus.Student, 12, null, null, null, null, null, null);
            await f.Db.SaveChangesAsync(); return f;
        }
        /// <summary>Paket D: the exam must fit the grade (LGS up to 8th grade), so an LGS test sets a middle-school grade first.</summary>
        public async Task Grade(int grade)
        {
            var profile = await Db.CoachingStudentProfiles.SingleAsync();
            profile.UpdateEducation(CoachingEducationStatus.Student, grade, null, null, null, null, null, null);
            await Db.SaveChangesAsync(); Db.ChangeTracker.Clear();
        }
        public ValueTask DisposeAsync() => Inner.DisposeAsync();
    }
}
