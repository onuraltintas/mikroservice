using Coaching.Curriculum.IntegrationTests;
using System.Security.Claims;
using Coaching.Application.Authorization;
using Coaching.Application.StudyPlanning;
using Coaching.Application.Interfaces;
using Coaching.Application.Queries.GetExamResults;
using Coaching.Domain.Entities;
using Coaching.Domain.Enums;
using Coaching.Infrastructure.Data;
using Coaching.Infrastructure.StudyPlanning;
using Coaching.Infrastructure.Repositories;
using EduPlatform.Shared.Kernel.Exceptions;
using EduPlatform.Shared.Security.Interfaces;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Shared.IntegrationTests.Fixtures;

namespace Identity.API.IntegrationTests;

[Collection("Database")]
public sealed class CoachingStudentExamServiceTests(PostgresFixture postgres)
{
    [Fact]
    public async Task StudentExam_RoundTripsOwnDataRequiresVersionAndRejectsForeignCatalogAndOwnership()
    {
        await using var db = new CoachingDbContext(new DbContextOptionsBuilder<CoachingDbContext>()
            .UseNpgsql(postgres.ConnectionString).Options);
        await db.Database.EnsureDeletedAsync(); await db.Database.EnsureCreatedAsync();
        try
        {
            var actor = new Actor(); var access = new CoachingAccessPolicy(actor);
            var studyReports = new CoachingStudentStudyReportService(db, access, Coaching.Curriculum.IntegrationTests.CurriculumMirror.ExamsOf(db));
            Assert.Null((await studyReports.GetAsync(new(2026, 10, 1), new(2026, 10, 2))).CompletionPercentage);
            var ownPlan = StudyPlanRevision.Create(actor.UserId!.Value, Guid.NewGuid(), 1, "Own plan");
            ownPlan.Activate();
            var otherPlan = StudyPlanRevision.Create(Guid.NewGuid(), Guid.NewGuid(), 1, "Other plan");
            otherPlan.Activate();
            var task = StudyPlanTask.Create(ownPlan, new(2026, 10, 1), "Read", 30); task.Complete(25, workedOn: new(2026, 10, 1));
            db.AddRange(ownPlan, otherPlan, task, StudyPlanTask.Create(otherPlan, new(2026, 10, 1), "Private", 60));
            await db.SaveChangesAsync();
            var studyReport = await studyReports.GetAsync(new(2026, 10, 1), new(2026, 10, 2));
            Assert.Equal(1, studyReport.ScheduledTasks);
            Assert.Equal(100m, studyReport.CompletionPercentage);
            Assert.Equal(25, studyReport.ActualMinutes);
            var lesson = StudyCatalogLesson.Create("test", "l", "Math", 8, "LGS");
            var unit = StudyCatalogUnit.Create("test", "u", lesson.Id, "Unit", 0);
            var topic = StudyCatalogTopic.Create("test", "t", lesson.Id, unit.Id, "Topic", null, 0, 30);
            TestCatalog.For(db).AddRange(lesson, unit, topic);
            TestCatalog.Set(lesson, x => x.IsActive, true);
            TestCatalog.Set(unit, x => x.IsActive, true);
            TestCatalog.Set(topic, x => x.IsActive, true);
            await db.SaveChangesAsync(); db.ChangeTracker.Clear();
            var service = new CoachingStudentExamService(db, access, Coaching.Curriculum.IntegrationTests.CurriculumMirror.ExamsOf(db));
            var topicPage = await new CoachingTopicSearchService(Coaching.Curriculum.IntegrationTests.CurriculumMirror.ExamsOf(db)).SearchAsync(null, null, null, 1, 20);
            Assert.Equal(lesson.Id, topicPage.Items.Single().LessonId);
            var request = new StudentExamInput("My mock", ExamType.Mock, new(2026, 10, 1), 80, 100, 8, 1, 1,
                [new(lesson.Id, topic.Id, 10, 8, 1, 1)]);
            var created = await service.CreateAsync(request);
            db.ChangeTracker.Clear();
            var read = (await service.GetAsync(created.Id))!;
            Assert.Equal("StudentReported", read.Source);
            Assert.Equal(topic.Id, read.Lessons.Single().TopicId);
            Assert.Equal("Math", read.Lessons.Single().LessonName);
            Assert.Equal("Topic", read.Lessons.Single().TopicName);
            Assert.Equal(1, (await service.ListAsync(1, 10)).TotalCount);
            await Assert.ThrowsAsync<BusinessRuleException>(() => service.ReplaceAsync(created.Id,
                new(request with { Title = "Changed" }, read.Version + 1)));
            var replaced = await service.ReplaceAsync(created.Id, new(request with { Title = "Changed" }, read.Version));
            Assert.Equal("Changed", replaced.Title);
            await Assert.ThrowsAsync<ArgumentException>(() => service.CreateAsync(request with { CorrectAnswers = 9 }));
            await Assert.ThrowsAsync<ArgumentException>(() => service.CreateAsync(request with {
                Lessons = [new(lesson.Id, Guid.NewGuid(), 10, 8, 1, 1)] }));
            var otherActor = new Actor();
            var otherService = new CoachingStudentExamService(db, new CoachingAccessPolicy(otherActor), Coaching.Curriculum.IntegrationTests.CurriculumMirror.ExamsOf(db));
            Assert.Null(await otherService.GetAsync(created.Id));
            await Assert.ThrowsAsync<KeyNotFoundException>(() => otherService.ReplaceAsync(created.Id, new(request, replaced.Version)));
            var teacher = Exam.Create(Guid.NewGuid(), "Teacher result", ExamType.Mock, DateTime.UtcNow, 100);
            teacher.AddResult(ExamResult.Create(teacher.Id, actor.UserId!.Value, 70));
            db.Add(teacher); await db.SaveChangesAsync();
            var resultPeriod = await studyReports.GetAsync(new(2026, 1, 1), new(2026, 12, 31));
            Assert.Equal(80m, resultPeriod.ExamGroups.Single(x => x.Source == "StudentReported").AveragePercentage);
            Assert.Equal(70m, resultPeriod.ExamGroups.Single(x => x.Source == "TeacherRecorded").AveragePercentage);
            Assert.Equal(10, resultPeriod.LessonResults.Single().QuestionCount);
            Assert.Equal("Math", resultPeriod.LessonResults.Single().LessonName);
            var legacyResults = await new GetStudentExamResultsQueryHandler(new ExamRepository(db), access, new Identity(actor.UserId!.Value))
                .Handle(new(actor.UserId!.Value), CancellationToken.None);
            Assert.Equal("StudentReported", legacyResults.Items.Single(x => x.ExamId == created.Id).Source);
            Assert.Equal("TeacherRecorded", legacyResults.Items.Single(x => x.ExamId == teacher.Id).Source);
            Assert.Single(legacyResults.Items.Single(x => x.ExamId == created.Id).LessonAnswers!);
            var summary = await new CoachingStudentProgressRepository(db).GetStudentSummaryAsync(actor.UserId!.Value);
            Assert.Equal(70, summary.AverageExamPercentage);
            var admin = new CoachingAdminRepository(db);
            var detail = await admin.GetStudentDetailAsync(actor.UserId.Value);
            Assert.Equal("StudentReported", detail.Exams.Single(x => x.Id == created.Id).Source);
            var history = await admin.GetStudentHistoryAsync(actor.UserId.Value, CoachingStudentHistoryType.Exams, 1, 20);
            Assert.Equal("StudentReported", history.Items.Single(x => x.Id == created.Id).Source);
            Assert.Null(await service.GetAsync(teacher.Id));
            await Assert.ThrowsAsync<KeyNotFoundException>(() => service.DeleteAsync(teacher.Id, teacher.Version));
            await service.DeleteAsync(created.Id, replaced.Version);
            Assert.Null(await service.GetAsync(created.Id));
            Assert.True(await db.Exams.AnyAsync(x => x.Id == teacher.Id));
            actor.Roles = ["Teacher"];
            await Assert.ThrowsAsync<BusinessRuleException>(() => studyReports.GetAsync(new(2026, 10, 1), new(2026, 10, 2)));
            await Assert.ThrowsAsync<BusinessRuleException>(() => service.ListAsync(1, 10));
        }
        finally { await db.Database.EnsureDeletedAsync(); }
    }

    [Fact]
    public async Task StudentExam_RepeatedCreateWithTheSameKeyReturnsTheFirstResult()
    {
        await using var db = new CoachingDbContext(new DbContextOptionsBuilder<CoachingDbContext>()
            .UseNpgsql(postgres.ConnectionString).Options);
        await db.Database.EnsureDeletedAsync(); await db.Database.EnsureCreatedAsync();
        try
        {
            var actor = new Actor(); var service = new CoachingStudentExamService(db, new CoachingAccessPolicy(actor), Coaching.Curriculum.IntegrationTests.CurriculumMirror.ExamsOf(db));
            var request = new StudentExamInput("Deneme", ExamType.Mock, new(2026, 10, 1), 80, 100, 8, 1, 1, []);

            var first = await service.CreateAsync(request, "student-exam-key-0001");
            db.ChangeTracker.Clear();
            var retry = await service.CreateAsync(request, "student-exam-key-0001");

            Assert.Equal(first.Id, retry.Id);
            Assert.Equal(1, await db.Exams.CountAsync(x => x.StudentOwnerId == actor.UserId));
            var reused = await Assert.ThrowsAsync<BusinessRuleException>(() =>
                service.CreateAsync(request with { Score = 70 }, "student-exam-key-0001"));
            Assert.Equal("Idempotency.Conflict", reused.Code);
            await service.CreateAsync(request, "student-exam-key-0002");
            await service.CreateAsync(request);
            Assert.Equal(3, await db.Exams.CountAsync(x => x.StudentOwnerId == actor.UserId));
        }
        finally { await db.Database.EnsureDeletedAsync(); }
    }

    // Paket I4 (user decision 14.11.2026): a practice exam solved at home has no result document, so no score.
    [Fact]
    public async Task StudentExam_IsSavedWithoutAScoreAndIsNotCountedAsOne()
    {
        await using var db = new CoachingDbContext(new DbContextOptionsBuilder<CoachingDbContext>()
            .UseNpgsql(postgres.ConnectionString).Options);
        await db.Database.EnsureDeletedAsync(); await db.Database.EnsureCreatedAsync();
        try
        {
            var actor = new Actor(); var access = new CoachingAccessPolicy(actor);
            var service = new CoachingStudentExamService(db, access, Coaching.Curriculum.IntegrationTests.CurriculumMirror.ExamsOf(db));

            var created = await service.CreateAsync(new StudentExamInput("Evde çözdüm", ExamType.Mock, new(2026, 10, 1), null, 100, 8, 1, 1, []));
            Assert.Null(created.Score);
            db.ChangeTracker.Clear();
            var row = await db.ExamResults.AsNoTracking().SingleAsync();
            Assert.True(row.HasNoScore); Assert.Equal(0m, row.Score); Assert.Null(row.DeclaredScore);
            Assert.Null((await service.ListAsync(1, 10)).Items.Single().Score);
            // No score to average: the study report has no exam group for it.
            var report = await new CoachingStudentStudyReportService(db, access, Coaching.Curriculum.IntegrationTests.CurriculumMirror.ExamsOf(db)).GetAsync(new(2026, 10, 1), new(2026, 10, 2));
            Assert.Empty(report.ExamGroups);

            // A score added later is a score; taking it away again is not a zero.
            var withScore = await service.ReplaceAsync(created.Id, new(new StudentExamInput("Evde çözdüm", ExamType.Mock, new(2026, 10, 1), 70, 100, 8, 1, 1, []), created.Version));
            Assert.Equal(70m, withScore.Score);
            db.ChangeTracker.Clear();
            Assert.False((await db.ExamResults.AsNoTracking().SingleAsync()).HasNoScore);
            var without = await service.ReplaceAsync(created.Id, new(new StudentExamInput("Evde çözdüm", ExamType.Mock, new(2026, 10, 1), null, 100, 8, 1, 1, []), withScore.Version));
            Assert.Null(without.Score);
            await Assert.ThrowsAsync<ArgumentException>(() => service.CreateAsync(new StudentExamInput("Hatalı", ExamType.Mock, new(2026, 10, 1), 120, 100, 8, 1, 1, [])));
        }
        finally { await db.Database.EnsureDeletedAsync(); }
    }

    // K4 (31.10.2026): changing an LGS deneme into a plain mock removes its deneme scope instead of keeping the old one.
    [Fact]
    public async Task StudentExam_ChangingAnLgsDenemeToAMockDropsTheDenemeScope()
    {
        await using var db = new CoachingDbContext(new DbContextOptionsBuilder<CoachingDbContext>()
            .UseNpgsql(postgres.ConnectionString).Options);
        await db.Database.EnsureDeletedAsync(); await db.Database.EnsureCreatedAsync();
        try
        {
            var actor = new Actor(); var service = new CoachingStudentExamService(db, new CoachingAccessPolicy(actor), Coaching.Curriculum.IntegrationTests.CurriculumMirror.ExamsOf(db));
            var profile = PracticeExamRules.Profiles.Single(x => x.Code == "LGS");
            var sections = profile.Sections.Select(x => new PracticeSectionAnswers(x.Code, 0, 0, x.QuestionCount)).ToArray();
            var total = sections.Sum(x => x.Empty);
            var lgs = new StudentExamInput("LGS denemesi", ExamType.LGS, new(2026, 10, 1), 0, 500, 0, 0, total, [], new("LGS", sections));
            var created = await service.CreateAsync(lgs);
            created.PracticeExam.Should().NotBeNull();
            db.ChangeTracker.Clear();

            var mock = new StudentExamInput("Serbest deneme", ExamType.Mock, new(2026, 10, 1), 60, 100, 6, 2, 2, []);
            var replaced = await service.ReplaceAsync(created.Id, new(mock, created.Version));

            replaced.ExamType.Should().Be(ExamType.Mock);
            replaced.PracticeExam.Should().BeNull();
            replaced.NetSummary.Should().BeNull();
        }
        finally { await db.Database.EnsureDeletedAsync(); }
    }

    private sealed class Actor : ICurrentUserService
    {
        public Guid? UserId { get; } = Guid.NewGuid();
        public string? Email => null;
        public string? UserName => null;
        public string? FullName => null;
        public ClaimsPrincipal? User => null;
        public IEnumerable<string> Roles { get; set; } = ["Student"];
        public bool IsAuthenticated => true;
        public IEnumerable<Claim> Claims => [];
        public string? GetClaimValue(string type) => null;
    }

    private sealed class Identity(Guid student) : ICoachingIdentityAuthorizationClient
    {
        public Task<IReadOnlyCollection<Guid>> AuthorizeStudentReadAsync(Guid viewerUserId, IReadOnlyCollection<Guid> studentIds, CancellationToken cancellationToken)
            => Task.FromResult<IReadOnlyCollection<Guid>>([student]);
        public Task<CoachingAdminAccessScope?> AuthorizeCoachingAdminAsync(Guid viewerUserId, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<Guid?> AuthorizeTeacherTargetsAsync(Guid teacherId, IReadOnlyCollection<Guid> studentIds, Guid? requestedInstitutionId, bool isSystemAdministrator, CancellationToken cancellationToken)
            => throw new NotSupportedException();
    }
}
