using System.Security.Claims;
using Coaching.Application.Authorization;
using Coaching.Application.Interfaces;
using Coaching.Domain.Entities;
using Coaching.Infrastructure.Data;
using EduPlatform.Shared.Security.Interfaces;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Npgsql;

namespace Coaching.Curriculum.IntegrationTests;

/// <summary>
/// Shared fixtures of the Koçluk tests (formerly nested in CurriculumManagementTests). ADR-003 B4a removed Koçluk's curriculum
/// administration and its tests; <see cref="Fixture.Seed"/> still writes a small catalog into the transitional tables that
/// <see cref="CurriculumMirror"/> serves through the test client (B4b moves the tests to the test client).
/// </summary>
public static class CoachingFixtures
{
    // Historical schema snapshots synthesize the fields absent from their original shape.
    internal static IQueryable<StudyPlanTask> LegacyStudyTasks(CoachingDbContext db) => db.StudyPlanTasks.FromSqlRaw(
        """SELECT task.*, NULL::uuid AS "CompletionSourceTaskId", NULL::uuid AS "OriginalTaskId", '[]'::jsonb AS "RealizationHistoryJson",NULL::integer AS "RemainingMinutes",NULL::integer AS "RemainingQuestions",NULL::uuid AS "PredecessorTaskId",NULL::integer AS "PredecessorVersion",NULL::jsonb AS "ActualWorkJson",CASE WHEN task."ActualMinutes" IS NOT NULL THEN task."PlannedDate" END AS "WorkFromDate",CASE WHEN task."ActualMinutes" IS NOT NULL THEN task."PlannedDate" END AS "WorkToDate",NULL::timestamptz AS "SkippedAt",NULL::varchar AS "PlanKind",NULL::varchar AS "PlanReason",NULL::uuid AS "ResourceId",NULL::integer AS "ResourceFrom",NULL::integer AS "ResourceTo",NULL::varchar AS "AdviceKey" FROM coaching.study_plan_tasks AS task""");

    internal sealed class Fixture : IAsyncDisposable
    {
        public CoachingDbContext Db { get; }
        public Fixture(CoachingDbContext? database = null)
        {
            Db = database ?? new(new DbContextOptionsBuilder<CoachingDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).ConfigureWarnings(x => x.Ignore(InMemoryEventId.TransactionIgnoredWarning)).Options);
            Catalog = new TestCatalog(Db);
            if (database == null)
                foreach (var code in new[] { "LGS", "TYT", "AYT", "YDT", "TDP" }) Catalog.Add(StudyCatalogExam.Create(code,code));
        }
        /// <summary>ADR-003 B4b: the curriculum of the test (never saved into Koçluk's database); Koçluk reads it through the client.</summary>
        public TestCatalog Catalog { get; }
        /// <summary>The in-memory curriculum service reading <see cref="Catalog"/>.</summary>
        public Shared.Curriculum.Testing.InMemoryCurriculumClient Curriculum => Catalog.Client;
        public Scope Scope { get; } = new(); public Actor User { get; } = new();
        /// <param name="catalogInDatabase">Also writes the catalog into Koçluk's old tables (tests of those tables' own rules; B4c removes them).</param>
        public async Task<StudyCatalogTopic> Seed(bool legacyPlanSchema = false, bool catalogInDatabase = false)
        {
            var lesson = StudyCatalogLesson.Create("approved-catalog", "math", "Matematik", 8, "LGS"); lesson.SetActive(true);
            var unit = StudyCatalogUnit.Create("test", "unit", lesson.Id, "Sayılar", 1); unit.SetActive(true);
            var topic = StudyCatalogTopic.Create("approved-catalog", "topic:math", lesson.Id, unit.Id, "Çarpanlar", null, 1, 60); topic.SetActive(true);
            var edition = OfficialCurriculumEdition.Create("test-2026", "LGS", 8, "Matematik", 2026, 2026, "https://meb.gov.tr/program", new string('a',64), "https://meb.gov.tr/scope");
            var official = OfficialCurriculumTopic.Create(edition.Id, "M.8.1.1", "Çarpanlar", 1, 10);
            var outcome = StudyCatalogOutcome.Create(edition.Id, official.Id, "M.8.1.1.1", "İlk kazanım metni", "", 73, 1);
            var estimate = OutcomeDurationEstimate.Create(outcome.Id, 1, 20, 30, 10, "ReviewedStudy", "Medium", "İlk süre dayanağı", User.UserId); estimate.Publish();
            var mapping = StudyCatalogTopicOutcome.Create(topic.Id, outcome.Id, "Onaylı eşleştirme"); mapping.Review(true, "Onaylı eşleştirme", User.UserId!.Value);
            var plan = StudyPlanRevision.Create(Guid.NewGuid(), Guid.NewGuid(), 1, "Eski plan"); plan.Activate();
            var task = StudyPlanTask.Create(plan, new(2026,10,19), "Çarpanlar", 30, topic.Id); task.Complete(25,8,new(2026,10,19));
            var link = StudyPlanTaskOutcome.Create(task.Id, outcome.Id, estimate.Id, 30, "StudentOverride");
            // Historical migration tests keep the catalog in the tables that existed then.
            if (legacyPlanSchema || catalogInDatabase) Db.AddRange(lesson,unit,topic,edition,official,outcome,estimate,mapping);
            else Catalog.AddRange(lesson,unit,topic,edition,official,outcome,estimate,mapping);
            if (legacyPlanSchema)
            {
                // Historical migration tests must insert the historical shape, rather than
                // ask the current model to write columns introduced by later migrations.
                // Catalog rows go through the model, so a later catalog column (O7 YieldWeight) exists only while they are written.
                var addedYield = !await Db.Database.SqlQueryRaw<bool>("SELECT EXISTS (SELECT 1 FROM information_schema.columns WHERE table_schema='coaching' AND table_name='study_catalog_topics' AND column_name='YieldWeight') AS \"Value\"").SingleAsync();
                if (addedYield) await Db.Database.ExecuteSqlRawAsync("ALTER TABLE coaching.study_catalog_topics ADD COLUMN \"YieldWeight\" integer NOT NULL DEFAULT 3");
                // KM7: the same for the rejected state of topic–outcome links.
                var addedRejected = !await Db.Database.SqlQueryRaw<bool>("SELECT EXISTS (SELECT 1 FROM information_schema.columns WHERE table_schema='coaching' AND table_name='study_catalog_topic_outcomes' AND column_name='IsRejected') AS \"Value\"").SingleAsync();
                if (addedRejected) await Db.Database.ExecuteSqlRawAsync("ALTER TABLE coaching.study_catalog_topic_outcomes ADD COLUMN \"IsRejected\" boolean NOT NULL DEFAULT false");
                await Db.SaveChangesAsync();
                if (addedYield) await Db.Database.ExecuteSqlRawAsync("ALTER TABLE coaching.study_catalog_topics DROP COLUMN \"YieldWeight\"");
                if (addedRejected) await Db.Database.ExecuteSqlRawAsync("ALTER TABLE coaching.study_catalog_topic_outcomes DROP COLUMN \"IsRejected\"");
                await Db.Database.ExecuteSqlInterpolatedAsync($"""
                    INSERT INTO coaching.study_plan_revisions ("Id","StudentId","PlanId","RevisionNumber","Title","Status","IsActive","Version","CreatedAt")
                    VALUES ({plan.Id},{plan.StudentId},{plan.PlanId},1,{plan.Title},1,true,0,{plan.CreatedAt})
                    """);
            }
            else Db.Add(plan);
            if (legacyPlanSchema)
                await Db.Database.ExecuteSqlInterpolatedAsync($"""
                    INSERT INTO coaching.study_plan_tasks ("Id","RevisionId","StudentId","TopicId","PlannedDate","Title","PlannedMinutes","ActualMinutes","ActualQuestions","IsPinned","IsCompleted","CompletedAt","Version","CreatedAt")
                    VALUES ({task.Id},{task.RevisionId},{task.StudentId},{task.TopicId},{task.PlannedDate},{task.Title},{task.PlannedMinutes},{task.ActualMinutes},{task.ActualQuestions},false,true,{task.CompletedAt},0,{task.CreatedAt})
                    """);
            else Db.Add(task);
            Db.Add(link); await Db.SaveChangesAsync(); return topic;
        }
        public ValueTask DisposeAsync() => Db.DisposeAsync();
    }
    internal sealed class Scope : ICoachingAdminScopeAuthorization
    { public bool Global = true; public Task<CoachingAdminScope> RequireReadScopeAsync(CancellationToken ct) => Task.FromResult(Global ? CoachingAdminScope.Global : new CoachingAdminScope(false,Guid.NewGuid())); }
    internal sealed class Actor : ICurrentUserService
    { public Guid? UserId { get; set; } = Guid.NewGuid(); public IEnumerable<string> Roles { get; set; } = ["SystemAdmin"]; public string? Email => null; public string? FullName => "Test"; public bool IsAuthenticated { get; set; } = true; public ClaimsPrincipal? User => null; }
    internal sealed class NoopPublisher : ICoachingEventPublisher
    { public Task PublishAsync<T>(T message, CancellationToken ct = default) where T : class => Task.CompletedTask; }
}

/// <summary>A disposable PostgreSQL database with Koçluk's migrations (formerly nested in CurriculumPostgresTests).</summary>
public static class CoachingPostgres
{
    internal sealed class LocalPostgresFactAttribute : FactAttribute
    { public LocalPostgresFactAttribute() { if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("COACHING_CURRICULUM_TEST_POSTGRES"))) Skip = "Set localhost-only COACHING_CURRICULUM_TEST_POSTGRES to run migration tests."; } }
    internal sealed class Pg : IAsyncDisposable
    {
        private readonly NpgsqlConnection admin; private readonly string database;
        public DbContextOptions<CoachingDbContext> Options { get; }
        public CoachingDbContext Db { get; }
        public CoachingFixtures.Fixture Data { get; }
        private Pg(NpgsqlConnection admin,string database,DbContextOptions<CoachingDbContext> options)
        { this.admin=admin;this.database=database;Options=options;Db=new(options);Data=new(Db); }
        public static async Task<Pg> Create(string? targetMigration = null)
        {
            var connection = new NpgsqlConnectionStringBuilder(Environment.GetEnvironmentVariable("COACHING_CURRICULUM_TEST_POSTGRES")) { Pooling=false };
            Assert.Contains(connection.Host,new[]{"127.0.0.1","localhost"});
            var database="test_coaching_curriculum_"+Guid.NewGuid().ToString("N");
            var admin=new NpgsqlConnection(connection.ConnectionString);await admin.OpenAsync();
            await using(var cmd=new NpgsqlCommand($"CREATE DATABASE \"{database}\"",admin)) await cmd.ExecuteNonQueryAsync();
            connection.Database=database;
            var f=new Pg(admin,database,new DbContextOptionsBuilder<CoachingDbContext>().UseNpgsql(connection.ConnectionString,x => x.MigrationsHistoryTable("__ef_migrations_history","coaching")
                // Same retry strategy as production (Coaching.Infrastructure DependencyInjection): a service that opens its own
                // transaction outside the execution strategy fails here as it would live.
                .EnableRetryOnFailure(3,TimeSpan.FromSeconds(5),null)).Options);
            if (targetMigration is null) await f.Db.Database.MigrateAsync();
            else await f.Db.GetService<Microsoft.EntityFrameworkCore.Migrations.IMigrator>().MigrateAsync(targetMigration);
            return f;
        }
        public async ValueTask DisposeAsync()
        { await Db.DisposeAsync(); await using(var cmd=new NpgsqlCommand($"DROP DATABASE \"{database}\" WITH (FORCE)",admin)) await cmd.ExecuteNonQueryAsync();await admin.DisposeAsync(); }
    }
}
