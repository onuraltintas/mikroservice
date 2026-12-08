using Curriculum.Domain;
using Curriculum.Infrastructure;
using EduPlatform.Shared.Curriculum;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Shared.IntegrationTests.Fixtures;
using CurriculumExamSession = Curriculum.Domain.CurriculumExamSession;
using CurriculumLesson = Curriculum.Domain.CurriculumLesson;

namespace Curriculum.IntegrationTests;

/// <summary>
/// The shared client every service uses (Koçluk, İçerik), pointed at the real curriculum-service host on a migrated PostgreSQL.
/// Each read goes over HTTP with the service key and is read into the shared models, so a renamed field or route on either side
/// fails here instead of in production (the consumers' own tests use an in-memory curriculum).
/// </summary>
[Collection("CurriculumClient")] // the client's failure counter is process-wide
public sealed class CurriculumClientWireTests : IAsyncLifetime
{
    private const string ServiceKey = "curriculum-wire-tests-internal-service-key-0123456789";
    private static readonly Guid Version = Guid.Parse("30000000-0000-4000-8000-000000000001");
    private static readonly Guid Lesson = Guid.Parse("30000000-0000-4000-8000-000000000002");
    private static readonly Guid Unit = Guid.Parse("30000000-0000-4000-8000-000000000003");
    private static readonly Guid Upper = Guid.Parse("30000000-0000-4000-8000-000000000004");
    private static readonly Guid Topic = Guid.Parse("30000000-0000-4000-8000-000000000005");
    private static readonly Guid Edition = Guid.Parse("30000000-0000-4000-8000-000000000006");
    private static readonly Guid OfficialTopicId = Guid.Parse("30000000-0000-4000-8000-000000000007");
    private static readonly Guid Outcome = Guid.Parse("30000000-0000-4000-8000-000000000008");
    private static readonly Guid Estimate = Guid.Parse("30000000-0000-4000-8000-000000000009");
    private static readonly Guid Session = Guid.Parse("30000000-0000-4000-8000-00000000000a");
    private static readonly Guid Tyt = Guid.Parse("f0ca1000-0000-4000-8000-000000000002");

    private readonly PostgresFixture _postgres = new();
    private WebApplicationFactory<Program> _factory = null!;
    private Guid _school;

    public async Task InitializeAsync()
    {
        await _postgres.InitializeAsync();
        await using (var db = new CurriculumDbContext(new DbContextOptionsBuilder<CurriculumDbContext>().UseCurriculumDatabase(_postgres.ConnectionString).Options))
        {
            await db.Database.MigrateAsync();
            db.Versions.Add(CurriculumVersion.Create(Version, "katalog-2026", "Onaylı katalog", "2026.1", 2026, 2027, "km", null, true));
            db.Lessons.Add(CurriculumLesson.Create(Lesson, "km", "tyt-mat", "TYT Matematik", null, "TYT", Version, true));
            db.Units.Add(CurriculumUnit.Create(Unit, "km", "tyt-mat-u1", Lesson, "Sayılar", 1, true));
            db.Topics.Add(CurriculumTopic.Create(Upper, "km", "tyt-mat-t1", Lesson, Unit, null, "Temel Kavramlar", 1, true));
            db.Topics.Add(CurriculumTopic.Create(Topic, "km", "tyt-mat-t1-1", Lesson, Unit, Upper, "Rakam ve Sayı", 1, true));
            db.OfficialEditions.Add(OfficialEdition.Create(Edition, "YKS-2026-MAT", "TYT", null, "Matematik", 2026, 2027,
                "https://www.osym.gov.tr/yks", new string('a', 64), "https://www.osym.gov.tr/yks-kapsam", null));
            db.OfficialTopics.Add(OfficialTopic.Create(OfficialTopicId, Edition, "MAT.1", "Sayılar", 2, null));
            db.Outcomes.Add(CurriculumOutcome.Create(Outcome, Edition, OfficialTopicId, null, "MAT.1.1", "Rakam ile sayıyı ayırt eder.", null, 3,
                OutcomeSourceKinds.Official, null, 1, false));
            await db.SaveChangesAsync();
            var link = TopicOutcome.Create(Topic, Outcome, "KM eşleme");
            link.Approve(Guid.NewGuid(), DateTime.UtcNow);
            db.TopicOutcomes.Add(link);
            db.YksScopes.Add(YksScope.Create(Topic, "TYT", "TYT", "TYT.MAT", null, "ÖSYM 2026 kılavuzu"));
            db.EditionLessonBindings.Add(EditionLessonBinding.Create(Edition, Lesson));
            db.DurationEstimates.Add(OutcomeDurationEstimate.Create(Estimate, Outcome, 1, 20, 30, 10, OutcomeDurationEstimate.ReviewedStudy, "High",
                "İnceleme", Guid.NewGuid(), DateTime.UtcNow, true));
            db.ExamSessions.Add(CurriculumExamSession.Create(Session, Tyt, new DateOnly(2027, 6, 19), "2027", new DateOnly(2027, 2, 1), new DateOnly(2027, 3, 1)));
            var school = TargetSchool.Create("meb-lgs", "964571", "Ankara Fen Lisesi", "ANKARA", "ÇANKAYA", 490.12m, 2025);
            school.SetActive(true);
            db.TargetSchools.Add(school);
            _school = school.Id;
            db.ChangeSets.Add(CurriculumChangeSet.Create(DateTime.UtcNow, null, "İlk aktarım", "[{\"kind\":\"lesson\"}]"));
            await db.SaveChangesAsync();
            db.TopicOutcomeShares.Add(TopicOutcomeShare.Create(Topic, Outcome, Estimate, 20, 30, 10, "Tüm kazanım"));
            await db.SaveChangesAsync();
        }

        _factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Testing");
            builder.UseSetting("CURRICULUM_CONNECTION_STRING", _postgres.ConnectionString);
            builder.UseSetting("JWT_SECRET", "curriculum-wire-tests-secret-0123456789-abcdefghijklmnopqrstuvwxyz");
            builder.UseSetting("JWT_ISSUER", "eduplatform.identity");
            builder.UseSetting("JWT_AUDIENCE", "eduplatform.api");
            builder.UseSetting("JWT_KEY_ID", "tests");
            builder.UseSetting("AllowedHosts", "*");
            builder.UseSetting("INTERNAL_SERVICE_API_KEY", ServiceKey);
        });
    }

    public async Task DisposeAsync()
    {
        await _factory.DisposeAsync();
        await _postgres.DisposeAsync();
    }

    private CurriculumClient Client(string key = ServiceKey)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["INTERNAL_SERVICE_API_KEY"] = key }).Build();
        return new CurriculumClient(new HttpClient(_factory.Server.CreateHandler()), new MemoryCache(new MemoryCacheOptions()), configuration,
            Options.Create(new CurriculumClientOptions { BaseAddress = "http://localhost/", FailuresBeforePause = 1000 }),
            TimeProvider.System, NullLogger<CurriculumClient>.Instance);
    }

    [Fact]
    public async Task Every_curriculum_read_of_the_shared_client_works_against_the_real_service()
    {
        var client = Client();

        var exams = await client.ListExamsAsync(default);
        Assert.Contains(exams, x => x.Id == Tyt && x.Code == "TYT" && x.IsActive);

        var lessons = await client.ListLessonsAsync("TYT", null, default);
        var lesson = Assert.Single(lessons, x => x.Id == Lesson);
        Assert.Equal(("TYT Matematik", "TYT", (Guid?)Version, true), (lesson.Name, lesson.ExamCode, lesson.CurriculumVersionId, lesson.IsActive));

        var version = Assert.Single(await client.ListCurriculumVersionsAsync(default), x => x.Id == Version);
        Assert.Equal(("katalog-2026", 2026, 2027, true), (version.Code, version.ValidFromYear, version.ValidToYear, version.IsPublished));

        var session = Assert.Single(await client.ListExamSessionsAsync(default), x => x.Id == Session);
        Assert.Equal((Tyt, "TYT", new DateOnly(2027, 6, 19), (DateOnly?)new DateOnly(2027, 3, 1)), (session.ExamId, session.ExamCode, session.Date, session.ApplicationEnd));

        var bundle = await client.GetLessonBundleAsync(Lesson, default);
        Assert.NotNull(bundle);
        Assert.Equal(Lesson, bundle.Lesson.Id);
        Assert.Equal(Unit, Assert.Single(bundle.Units).Id);
        var topic = Assert.Single(bundle.Topics, x => x.Id == Topic);
        Assert.Equal((Unit, (Guid?)Upper), (topic.UnitId, topic.ParentId));
        Assert.Equal(Edition, Assert.Single(bundle.Editions).Id);
        var outcome = Assert.Single(bundle.Outcomes);
        Assert.Equal((Outcome, "MAT.1.1", OfficialTopicId), (outcome.Id, outcome.Code, outcome.OfficialTopicId));
        Assert.Equal(new CurriculumBundleLink(Topic, Outcome), Assert.Single(bundle.Links));
        Assert.Equal(("TYT", "TYT.MAT"), (Assert.Single(bundle.YksScopes).ExamCode, bundle.YksScopes[0].TestCode));
        var estimate = Assert.Single(bundle.Estimates);
        Assert.Equal((Estimate, 60, true), (estimate.Id, estimate.TotalMinutes, estimate.IsPublished));
        var share = Assert.Single(bundle.Shares);
        Assert.Equal((Topic, Estimate, 60), (share.TopicId, share.EstimateId, share.TotalMinutes));
        Assert.True(bundle.Sequence > 0);
        Assert.Null(await client.GetLessonBundleAsync(Guid.NewGuid(), default));

        var details = await client.ResolveOutcomesAsync([Outcome], [Estimate], default);
        Assert.Equal("MAT.1.1", Assert.Single(details.Outcomes).Code);
        var resolvedEstimate = Assert.Single(details.Estimates);
        Assert.Equal((60, true, true), (resolvedEstimate.TotalMinutes, resolvedEstimate.IsPublished, resolvedEstimate.HasShares));

        var nodes = await client.ResolveAsync([Lesson, Topic, Outcome], default);
        Assert.Equal("lesson", nodes[Lesson].Kind);
        Assert.Equal(Lesson, nodes[Topic].LessonId);
        Assert.Contains("Rakam ve Sayı", nodes[Topic].Path);

        var check = await client.CheckPlacementAsync(new CurriculumPlacement(Lesson, Unit, Topic, [Outcome]), default);
        Assert.True(check.Valid, string.Join("; ", check.Issues.Select(x => x.Code)));
        var wrong = await client.CheckPlacementAsync(new CurriculumPlacement(Lesson, Guid.NewGuid(), null, []), default);
        Assert.False(wrong.Valid);
        Assert.Contains(wrong.Issues, x => x.Blocking);

        Assert.True(await client.CurrentSequenceAsync(default) > 0);
    }

    [Fact]
    public async Task Target_and_score_reads_of_the_shared_client_work_against_the_real_service()
    {
        var client = Client();

        var formats = await client.ListExamFormatsAsync(default);
        Assert.Equal(ExamFormats.All.Select(x => x.Code), formats.Select(x => x.Code));
        Assert.Equal(40, formats.Single(x => x.Code == "TYT").Sections.Single(x => x.Code == "TUR").QuestionCount);
        Assert.Contains(await client.ListScoreTypesAsync(default), x => x.Code == "SAY");
        Assert.NotNull(await client.ListScoreModelsAsync(default));

        var schools = await client.SearchSchoolsAsync(new CurriculumSchoolSearch(Search: "Fen"), default);
        Assert.Contains(schools.Items, x => x.Id == _school);
        var targets = await client.ResolveTargetsAsync([_school], default);
        Assert.Equal("Ankara Fen Lisesi", Assert.Single(targets.Schools).Name);
        Assert.Contains(await client.SchoolCitiesAsync(default), x => x.Value.Contains("ANKARA", StringComparison.OrdinalIgnoreCase) && x.Count == 1);
        Assert.NotNull(await client.SearchProgramsAsync(new CurriculumProgramSearch(), default));
    }

    [Fact]
    public async Task A_wrong_service_key_is_a_configuration_error_not_an_empty_curriculum()
    {
        var client = Client("wrong-key-0123456789-0123456789-0123456789");
        var refused = await Assert.ThrowsAsync<InvalidOperationException>(() => client.ListExamsAsync(default));
        Assert.Contains("service key", refused.Message);
    }
}
