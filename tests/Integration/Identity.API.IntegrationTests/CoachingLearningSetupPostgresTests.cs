using Coaching.Application.Authorization;
using Coaching.Application.StudyPlanning;
using Coaching.Domain.Entities;
using Coaching.Domain.Profiles;
using Coaching.Infrastructure.Data;
using Coaching.Infrastructure.StudyPlanning;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql;

namespace Identity.API.IntegrationTests;

public sealed class CoachingLearningSetupPostgresTests
{
    [CoachingProfilePostgresFact]
    public async Task UpgradeAndResumePreserveOldPlans_AndEnforceDatabaseRelationships()
    {
        var connection = new NpgsqlConnectionStringBuilder(Environment.GetEnvironmentVariable("COACHING_PROFILE_TEST_POSTGRES")) { Pooling = false };
        Assert.Contains(connection.Host, new[] { "127.0.0.1", "localhost" });
        var database = "test_coaching_setup_" + Guid.NewGuid().ToString("N");
        await using var admin = new NpgsqlConnection(connection.ConnectionString); await admin.OpenAsync();
        await using (var create = new NpgsqlCommand($"CREATE DATABASE \"{database}\"", admin)) await create.ExecuteNonQueryAsync();
        try
        {
            connection.Database = database;
            var options = new DbContextOptionsBuilder<CoachingDbContext>().UseNpgsql(connection.ConnectionString,
                x => x.MigrationsHistoryTable("__ef_migrations_history", "coaching")).Options;
            await using var db = new CoachingDbContext(options);
            await db.GetService<IMigrator>().MigrateAsync("20261016134530_OwnedCoachingInvitations");
            var student = Guid.NewGuid();
            var plan = StudyPlanRevision.Create(student, Guid.NewGuid(), 1, "Mevcut plan"); plan.Activate();
            var task = StudyPlanTask.Create(plan, new(2026, 10, 19), "Tamamlandı", 30); task.Complete(25);
            // The pre-upgrade catalog has no curriculum column yet.
            // Paket C: the profile is written with the old columns; the current model has columns this schema lacks.
            await Coaching.Curriculum.IntegrationTests.LegacyRows.StudentProfileAsync(db, student, (int)CoachingEducationStatus.Student, 8); // Paket D: LGS fits up to 8th grade
            await CoachingLegacyPlanSeed.InsertAsync(db,plan,task); db.ChangeTracker.Clear();
            await db.Database.MigrateAsync();
            var curriculum = CurriculumVersion.Create("test-2026", "Test", "v1", 2026, 2026, "Test", null); curriculum.SetPublished(true);
            var lesson = StudyCatalogLesson.Create("test", "math", "Matematik", 8, "LGS"); lesson.AssignCurriculum(curriculum.Id); lesson.SetActive(true);
            var unit = StudyCatalogUnit.Create("test", "unit", lesson.Id, "Sayılar", 1); unit.SetActive(true);
            var topic = StudyCatalogTopic.Create("test", "topic", lesson.Id, unit.Id, "Sayılar", null, 1, 30); topic.SetActive(true);
            var hours = StudyAvailability.Create(student, "Europe/Istanbul"); hours.ReplaceWindows([new(DayOfWeek.Monday, 1020, 1080)]);
            db.AddRange(curriculum, lesson, unit, topic, hours); await db.SaveChangesAsync();
            var actor = new CoachingOwnedProfilePersistenceTests.Actor { UserId = student, Roles = ["Student"] };
            var accounts = new CoachingOwnedProfilePersistenceTests.FakeAccounts();
            accounts.Users[student] = new(student, "Test", "Student", "test@example.test", true, true, ["Student"], null);
            var service = new CoachingLearningSetupService(db, new CoachingAccessPolicy(actor), accounts, curriculum: Coaching.Curriculum.IntegrationTests.CurriculumMirror.ExamsOf(db));
            var saved = await service.SaveAsync(new(null, 2026, LearningPurpose.Lgs, 2027, null, null,
                [new(lesson.Id, 1, 3)], [new(topic.Id, DeclaredTopicStatus.NeedsReview)], true), default);
            Assert.True(saved.IsReady); db.ChangeTracker.Clear();
            var catalog = await service.GetCatalogAsync(lesson.Id, 1, default); Assert.Single(catalog.Topics.Items);
            // F2 #28: topics come in curriculum order; a sub-topic's rank counts within its parent (A1, A2, B1, B2 — not A1, B1, A2, B2).
            var other = StudyCatalogLesson.Create("test", "math-2", "Matematik 2", 8, "LGS"); other.AssignCurriculum(curriculum.Id); other.SetActive(true);
            var otherUnit = StudyCatalogUnit.Create("test", "unit-2", other.Id, "Cebir", 1); otherUnit.SetActive(true);
            var parentA = StudyCatalogTopic.Create("test", "a", other.Id, otherUnit.Id, "A", null, 1, null); parentA.SetActive(true);
            var parentB = StudyCatalogTopic.Create("test", "b", other.Id, otherUnit.Id, "B", null, 2, null); parentB.SetActive(true);
            db.AddRange(other, otherUnit, parentA, parentB); await db.SaveChangesAsync();
            foreach (var (name, parent, rank) in new[] { ("B2", parentB, 2), ("A2", parentA, 2), ("B1", parentB, 1), ("A1", parentA, 1) })
            { var child = StudyCatalogTopic.Create("test", name, other.Id, otherUnit.Id, name, parent.Id, rank, 20); child.SetActive(true); db.Add(child); }
            await db.SaveChangesAsync(); db.ChangeTracker.Clear();
            Assert.Equal(new[] { "A1", "A2", "B1", "B2" }, (await service.GetCatalogAsync(other.Id, 1, default)).Topics.Items.Select(x => x.Name).ToArray());
            // G5 (#42): units without their own rank (the approved catalog's) follow their first upper topic's rank.
            var third = StudyCatalogLesson.Create("test", "math-3", "Matematik 3", 8, "LGS"); third.AssignCurriculum(curriculum.Id); third.SetActive(true);
            db.Add(third);
            foreach (var (name, rank) in new[] { ("Veri", 16), ("Uzay Geometri", 26), ("Kümeler", 7) })
            {
                var rankless = StudyCatalogUnit.Create("test", "u-" + name, third.Id, name, null); rankless.SetActive(true);
                var upper = StudyCatalogTopic.Create("test", "p-" + name, third.Id, rankless.Id, name, null, rank, null); upper.SetActive(true);
                var leaf = StudyCatalogTopic.Create("test", "t-" + name, third.Id, rankless.Id, name + " 1", upper.Id, 1, 20); leaf.SetActive(true);
                db.AddRange(rankless, upper, leaf);
            }
            await db.SaveChangesAsync(); db.ChangeTracker.Clear();
            Assert.Equal(new[] { "Kümeler", "Veri", "Uzay Geometri" }, (await service.GetCatalogAsync(third.Id, 1, default)).Topics.Items.Select(x => x.UnitName).ToArray());
            await using var second = new CoachingDbContext(options);
            var resumedService = new CoachingLearningSetupService(second, new CoachingAccessPolicy(actor), accounts, curriculum: Coaching.Curriculum.IntegrationTests.CurriculumMirror.ExamsOf(second));
            var resumed = await resumedService.GetAsync(default); Assert.True(resumed.IsReady);
            var updated = await resumedService.SaveAsync(new(resumed.Context!.Version, 2026, LearningPurpose.Lgs, 2027, null, null,
                [new(lesson.Id, 2, null)], [new(topic.Id, DeclaredTopicStatus.Studied)], true), default);
            Assert.True(updated.Context!.Version > resumed.Context.Version);
            second.ChangeTracker.Clear();
            Assert.Equal(2, (await second.StudentCoursePreferences.SingleAsync()).Priority);
            var preview = await new CoachingAutomaticStudyPlanPreviewService(second, new CoachingAccessPolicy(actor), resumedService, curriculum: Coaching.Curriculum.IntegrationTests.CurriculumMirror.ExamsOf(second))
                .PreviewAsync(new(new(2026, 10, 19), 7, hours.Version, [new(topic.Id, 30)], updated.Context.Version));
            Assert.Equal(30, preview.Schedule.ScheduledMinutes);
            var preserved = await second.StudyPlanTasks.SingleAsync(); Assert.Equal(task.Id, preserved.Id); Assert.Equal(25, preserved.ActualMinutes);
            Assert.Equal(StudyPlanStatus.Active, (await second.StudyPlanRevisions.SingleAsync()).Status);
            Assert.Equal("StudentDeclaration", (await second.StudentTopicStates.SingleAsync()).Source);
            var deletion = new Coaching.Infrastructure.Catalogs.CoachingCatalogDeletionService(second, new GlobalScope(), actor);
            Assert.False((await deletion.GetUsageAsync(Coaching.Application.CatalogAdministration.CatalogKind.Topics, topic.Id, default)).CanDelete);
            second.StudentLearningContexts.Add(StudentLearningContext.Create(student, 2026, LearningPurpose.General, null, null, null));
            var duplicate = await Assert.ThrowsAsync<DbUpdateException>(() => second.SaveChangesAsync());
            Assert.Equal(PostgresErrorCodes.UniqueViolation, ((PostgresException)duplicate.GetBaseException()).SqlState);
        }
        finally
        { await using var drop = new NpgsqlCommand($"DROP DATABASE \"{database}\" WITH (FORCE)", admin); await drop.ExecuteNonQueryAsync(); }
    }
    private sealed class GlobalScope : ICoachingAdminScopeAuthorization
    { public Task<CoachingAdminScope> RequireReadScopeAsync(CancellationToken ct) => Task.FromResult(CoachingAdminScope.Global); }
}
