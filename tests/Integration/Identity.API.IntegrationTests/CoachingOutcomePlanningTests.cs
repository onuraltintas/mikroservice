using Coaching.Curriculum.IntegrationTests;
using Coaching.API.Controllers;
using Coaching.Application.Authorization;
using Coaching.Application.StudyPlanning;
using Coaching.Domain.Entities;
using Coaching.Infrastructure.Data;
using Coaching.Infrastructure.Repositories;
using Coaching.Infrastructure.StudyPlanning;
using Microsoft.AspNetCore.Authorization;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Identity.API.IntegrationTests;

/// <summary>
/// Planning with published outcomes. ADR-003 B4a: the outcomes, their topic links and duration estimates are the curriculum
/// service's (its own tests cover their administration); here they are written straight into the transitional tables that
/// <c>CurriculumMirror</c> serves to Koçluk through the test client.
/// </summary>
public sealed class CoachingOutcomePlanningTests
{
    [Fact]
    public async Task OutcomePreviewUsesReviewedVersion_OverrideIsLocal_AndLegacyMinutesStillWork()
    {
        await using var inner = new CoachingOwnedProfilePersistenceTests.Fixture();
        var (topic, outcome, estimate) = await Seed(inner.Db);
        var student = Guid.NewGuid(); inner.Actor.UserId = student; inner.Actor.Roles = ["Student"];
        var hours = StudyAvailability.Create(student, "Europe/Istanbul"); hours.ReplaceWindows([new(DayOfWeek.Monday, 1020, 1140)]);
        inner.Db.Add(hours); await inner.Db.SaveChangesAsync();
        var preview = new CoachingAutomaticStudyPlanPreviewService(inner.Db, new CoachingAccessPolicy(inner.Actor),
            curriculum: Coaching.Curriculum.IntegrationTests.CurriculumMirror.ExamsOf(inner.Db));
        var r = new AutomaticStudyPreviewRequest(new(2026, 10, 19), 7, hours.Version, [new(topic.Id, null, [new(outcome.Id, estimate.Id)])]);
        var result = await preview.PreviewAsync(r);
        Assert.Equal(60, result.Schedule.ScheduledMinutes); Assert.Equal(estimate.Id, Assert.Single(result.Outcomes!).EstimateId);
        var overridden = await preview.PreviewAsync(r with { Topics = [new(topic.Id, null, [new(outcome.Id, estimate.Id, 35)])] });
        Assert.Equal(35, overridden.Schedule.ScheduledMinutes); Assert.Equal("StudentOverride", overridden.Outcomes![0].Origin);
        Assert.Equal(60, (inner.Db.Catalog<OutcomeDurationEstimate>().Single(x => x.Id == estimate.Id)).TotalMinutes);
        Assert.Equal(25, (await preview.PreviewAsync(r with { Topics = [new(topic.Id, 25)] })).Schedule.ScheduledMinutes);
        await Assert.ThrowsAsync<ArgumentException>(() => preview.PreviewAsync(r with { Topics = [new(topic.Id, null, [new(outcome.Id, Guid.NewGuid())])] }));
        await Assert.ThrowsAsync<ArgumentException>(() => preview.PreviewAsync(r with { Topics = [new(topic.Id, 30, [new(outcome.Id, estimate.Id)])] }));
    }

    [Fact]
    public void AllocationDeduplicatesAcrossTopics_AndSnapshotsOnlyScheduledMinutes()
    {
        var first = Guid.NewGuid(); var second = Guid.NewGuid(); var outcome = Guid.NewGuid(); var estimate = Guid.NewGuid();
        var resolved = StudyOutcomeAllocation.Deduplicate([
            new(first, outcome, estimate, 65, "Catalog"), new(second, outcome, estimate, 65, "Catalog")]);
        Assert.Single(resolved); Assert.Equal(first, resolved.Single().TopicId);
        var task = StudyPlanTask.Create(StudyPlanRevision.Create(Guid.NewGuid(), Guid.NewGuid(), 1, "Pilot"), new(2026, 10, 19), "Konu", 30, first);
        var snapshots = StudyOutcomeAllocation.Allocate([task], resolved);
        Assert.Equal(30, Assert.Single(snapshots).AllocatedMinutes); Assert.Equal(estimate, snapshots[0].EstimateId);
        Assert.Throws<ArgumentException>(() => StudyOutcomeAllocation.Deduplicate([
            new(first, outcome, estimate, 65, "Catalog"), new(second, outcome, estimate, 60, "StudentOverride")]));
    }

    [Fact]
    public void StudentOutcomeReadIsStudentOnly()
    {
        Assert.Equal("Student", ((AuthorizeAttribute)typeof(StudyOutcomeCatalogController).GetCustomAttributes(typeof(AuthorizeAttribute), true).Single()).Roles);
    }

    [CoachingProfilePostgresFact]
    public async Task PlannedOutcomeSnapshotPersists_AndPersonalExportIncludesOnlyOwnAllocations()
    {
        var connection = new NpgsqlConnectionStringBuilder(Environment.GetEnvironmentVariable("COACHING_PROFILE_TEST_POSTGRES")) { Pooling = false };
        Assert.Contains(connection.Host, new[] { "127.0.0.1", "localhost" });
        var database = "test_coaching_outcomes_" + Guid.NewGuid().ToString("N");
        await using var admin = new NpgsqlConnection(connection.ConnectionString); await admin.OpenAsync();
        await using (var create = new NpgsqlCommand($"CREATE DATABASE \"{database}\"", admin)) await create.ExecuteNonQueryAsync();
        try
        {
            connection.Database = database;
            await using var db = new CoachingDbContext(new DbContextOptionsBuilder<CoachingDbContext>().UseNpgsql(connection.ConnectionString,
                x => x.MigrationsHistoryTable("__ef_migrations_history", "coaching")).Options);
            await db.Database.MigrateAsync();
            var student = Guid.NewGuid();
            var oldPlan = StudyPlanRevision.Create(student, Guid.NewGuid(), 1, "Eski plan"); oldPlan.Activate();
            var oldWork = StudyPlanTask.Create(oldPlan, new(2026, 10, 19), "Tamamlanan çalışma", 30); oldWork.Complete(25, 8);
            db.AddRange(oldPlan, oldWork); await db.SaveChangesAsync();
            var (topic, outcome, estimate) = await Seed(db);
            db.ChangeTracker.Clear();
            await using var inner = new CoachingOwnedProfilePersistenceTests.Fixture(); inner.Actor.UserId = student; inner.Actor.Roles = ["Student"];
            var hours = StudyAvailability.Create(student, "Europe/Istanbul"); hours.ReplaceWindows([new(DayOfWeek.Monday, 1020, 1140)]);
            db.Add(hours); await db.SaveChangesAsync();
            var access = new CoachingAccessPolicy(inner.Actor);
            var curriculum = Coaching.Curriculum.IntegrationTests.CurriculumMirror.ExamsOf(db);
            var previews = new CoachingAutomaticStudyPlanPreviewService(db, access, curriculum: curriculum);
            var plans = new CoachingManualStudyPlanService(db, access, previews, new NoopCoachingEventPublisher(), curriculum: curriculum);
            var r = new AutomaticStudyPreviewRequest(new(2026, 10, 19), 7, hours.Version, [new(topic.Id, null, [new(outcome.Id, estimate.Id)])]);
            var preview = await previews.PreviewAsync(r);
            var plan = await plans.CreateAutomaticDraftAsync(new("Kazanım planı", r, preview.ActiveRevisionId, preview.ActiveRevisionVersion));
            Assert.Equal(60, Assert.Single(await db.Set<StudyPlanTaskOutcome>().ToArrayAsync()).AllocatedMinutes);
            Assert.Equal(estimate.Id, Assert.Single(plan.Tasks.Single().Outcomes!).EstimateId);
            var export = await new CoachingDataExportRepository(db).ExportStudentDataAsync(student, DateTimeOffset.UtcNow, default);
            Assert.Contains(export.StudyPlans!, x => x.Tasks.Any(t => t.Outcomes!.Any(o => o.EstimateId == estimate.Id)));
            Assert.Empty((await new CoachingDataExportRepository(db).ExportStudentDataAsync(Guid.NewGuid(), DateTimeOffset.UtcNow, default)).StudyPlans ?? []);
            var preserved = await db.StudyPlanTasks.SingleAsync(x => x.Id == oldWork.Id);
            Assert.Equal(25, preserved.ActualMinutes); Assert.Equal(8, preserved.ActualQuestions);
            Assert.Equal(StudyPlanStatus.Active, (await db.StudyPlanRevisions.SingleAsync(x => x.Id == oldPlan.Id)).Status);
            // ADR-003 B3.5: the outcome and estimate ids are the curriculum service's; the database does not check them.
            db.Add(StudyPlanTaskOutcome.Create(plan.Tasks[0].Id, Guid.NewGuid(), estimate.Id, 5, "Catalog")); await db.SaveChangesAsync();
            db.ChangeTracker.Clear();
            await db.StudyPlanTasks.Where(x => x.RevisionId == plan.Id).ExecuteDeleteAsync();
            Assert.Empty(await db.Set<StudyPlanTaskOutcome>().ToArrayAsync());
        }
        finally
        { await using var drop = new NpgsqlCommand($"DROP DATABASE \"{database}\" WITH (FORCE)", admin); await drop.ExecuteNonQueryAsync(); }
    }

    /// <summary>An active LGS mathematics topic with one outcome: approved link, reviewed and published 20 + 30 + 10 minutes.</summary>
    private static async Task<(StudyCatalogTopic Topic, StudyCatalogOutcome Outcome, OutcomeDurationEstimate Estimate)> Seed(CoachingDbContext db)
    {
        var reviewer = Guid.NewGuid();
        var lesson = StudyCatalogLesson.Create("approved-catalog", "math-lgs", "Matematik", null, "LGS"); lesson.SetActive(true);
        var unit = StudyCatalogUnit.Create("approved-catalog", "math-unit", lesson.Id, "Matematik (LGS)", 1); unit.SetActive(true);
        var topic = StudyCatalogTopic.Create("approved-catalog", "topic:factors", lesson.Id, unit.Id, "Çarpanlar ve Katlar", null, 1); topic.SetActive(true);
        var edition = OfficialCurriculumEdition.Create("meb-2018-lgs-math-test", "LGS", 8, "Matematik", 2026, 2026,
            "https://mufredat.meb.gov.tr/program.pdf", new string('a', 64), "https://tegm.meb.gov.tr/scope");
        var official = OfficialCurriculumTopic.Create(edition.Id, "M.8.1.1", "Çarpanlar ve Katlar", 2, 10);
        var outcome = StudyCatalogOutcome.Create(edition.Id, official.Id, "M.8.1.1.1", "Çarpanları bulur.", "", 73, 1);
        var link = StudyCatalogTopicOutcome.Create(topic.Id, outcome.Id, "İçerik kapsamı incelendi"); link.Review(true, "Kapsam incelendi ve doğrulandı", reviewer);
        var estimate = OutcomeDurationEstimate.Create(outcome.Id, 1, 20, 30, 10, "ReviewedStudy", "Medium", "İlk öğrenme için öğretmen süre incelemesi", reviewer);
        estimate.Publish();
        if (!db.Catalog<StudyCatalogExam>().Any(x => x.Code == "LGS")) TestCatalog.For(db).Add(StudyCatalogExam.Create("LGS", "Liselere Geçiş Sistemi"));
        TestCatalog.For(db).AddRange(lesson, unit, topic, edition, official, outcome, link, estimate);
        await db.SaveChangesAsync();
        return (topic, outcome, estimate);
    }
}
