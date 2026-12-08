using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using Curriculum.Domain;
using Curriculum.Infrastructure;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using Shared.IntegrationTests.Fixtures;

namespace Curriculum.IntegrationTests;

/// <summary>The real service host on a real PostgreSQL with the migrated schema.</summary>
public sealed class CurriculumApiTests : IAsyncLifetime
{
    private const string Secret = "curriculum-tests-secret-0123456789-abcdefghijklmnopqrstuvwxyz";
    private const string Issuer = "eduplatform.identity";
    private const string Audience = "eduplatform.api";
    private const string ServiceKey = "curriculum-tests-internal-service-key-0123456789";
    private static readonly Guid Lesson = Guid.Parse("10000000-0000-4000-8000-000000000001");
    private static readonly Guid Unit = Guid.Parse("10000000-0000-4000-8000-000000000002");
    private static readonly Guid Upper = Guid.Parse("10000000-0000-4000-8000-000000000003");
    private static readonly Guid Study = Guid.Parse("10000000-0000-4000-8000-000000000004");
    private static readonly Guid Edition = Guid.Parse("10000000-0000-4000-8000-000000000005");
    private static readonly Guid OfficialTopicId = Guid.Parse("10000000-0000-4000-8000-000000000006");
    private static readonly Guid Approved = Guid.Parse("10000000-0000-4000-8000-000000000007");
    private static readonly Guid Pending = Guid.Parse("10000000-0000-4000-8000-000000000008");
    private readonly PostgresFixture _postgres = new();
    private WebApplicationFactory<Program> _factory = null!;

    private CurriculumDbContext Db() =>
        new(new DbContextOptionsBuilder<CurriculumDbContext>().UseCurriculumDatabase(_postgres.ConnectionString).Options);

    public async Task InitializeAsync()
    {
        await _postgres.InitializeAsync();
        await using (var db = Db())
        {
            await db.Database.MigrateAsync();
            db.Lessons.Add(CurriculumLesson.Create(Lesson, "km", "tyt-mat", "TYT Matematik", null, "TYT", null, true));
            db.Units.Add(CurriculumUnit.Create(Unit, "km", "tyt-mat-u1", Lesson, "Sayılar", 1, true));
            db.Topics.Add(CurriculumTopic.Create(Upper, "km", "tyt-mat-t1", Lesson, Unit, null, "Temel Kavramlar", 1, true));
            db.Topics.Add(CurriculumTopic.Create(Study, "km", "tyt-mat-t1-1", Lesson, Unit, Upper, "Rakam ve Sayı", 1, true));
            db.OfficialEditions.Add(OfficialEdition.Create(Edition, "YKS-2026-MAT", "TYT", null, "Matematik", 2026, 2027,
                "https://www.osym.gov.tr/yks", new string('a', 64), "https://www.osym.gov.tr/yks-kapsam", null));
            db.OfficialTopics.Add(OfficialTopic.Create(OfficialTopicId, Edition, "MAT.1", "Sayılar", 2, null));
            db.Outcomes.Add(CurriculumOutcome.Create(Approved, Edition, OfficialTopicId, null, "MAT.1.1", "Rakam ile sayıyı ayırt eder.", null, 3,
                OutcomeSourceKinds.Official, null, 1, false));
            db.Outcomes.Add(CurriculumOutcome.Create(Pending, Edition, OfficialTopicId, null, "MAT.1.2", "Basamak değerini bulur.", null, 3,
                OutcomeSourceKinds.Official, null, 2, false));
            await db.SaveChangesAsync();
            var link = TopicOutcome.Create(Study, Approved, "KM eşleme");
            link.Approve(Guid.NewGuid(), DateTime.UtcNow);
            db.TopicOutcomes.Add(link);
            db.TopicOutcomes.Add(TopicOutcome.Create(Study, Pending, "KM eşleme"));
            db.YksScopes.Add(YksScope.Create(Study, "TYT", "TYT", "TYT.MAT", null, "ÖSYM 2026 kılavuzu"));
            db.EditionLessonBindings.Add(EditionLessonBinding.Create(Edition, Lesson));
            db.ChangeSets.Add(CurriculumChangeSet.Create(DateTime.UtcNow, null, "İlk aktarım", "[{\"kind\":\"lesson\"}]"));
            db.ChangeSets.Add(CurriculumChangeSet.Create(DateTime.UtcNow, null, "KM2 bağlantıları", "[{\"kind\":\"topicOutcome\"}]"));
            await db.SaveChangesAsync();
        }

        _factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Testing");
            builder.UseSetting("CURRICULUM_CONNECTION_STRING", _postgres.ConnectionString);
            builder.UseSetting("JWT_SECRET", Secret);
            builder.UseSetting("JWT_ISSUER", Issuer);
            builder.UseSetting("JWT_AUDIENCE", Audience);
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

    private HttpClient Client(string? role)
    {
        var client = _factory.CreateClient();
        if (role is null) return client;
        var key = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(Secret)) { KeyId = "tests" };
        var token = new JwtSecurityToken(Issuer, Audience,
            [new Claim("sub", Guid.NewGuid().ToString()), new Claim("email", "yonetici@example.invalid"), new Claim(ClaimTypes.Role, role)],
            expires: DateTime.UtcNow.AddMinutes(5), signingCredentials: new SigningCredentials(key, SecurityAlgorithms.HmacSha256));
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", new JwtSecurityTokenHandler().WriteToken(token));
        return client;
    }

    [Fact]
    public async Task Health_is_open_and_the_tree_belongs_to_the_system_admin()
    {
        var anonymous = Client(null);
        Assert.Equal(HttpStatusCode.OK, (await anonymous.GetAsync("/health/live")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await anonymous.GetAsync("/health/ready")).StatusCode);
        foreach (var path in new[] { "/api/curriculum/v1/exams", "/api/curriculum/v1/lessons", $"/api/curriculum/v1/lessons/{Lesson}/tree" })
        {
            Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync(path)).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await Client("Teacher").GetAsync(path)).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await Client("SystemAdmin").GetAsync(path)).StatusCode);
        }
    }

    [Fact]
    public async Task The_first_migration_holds_Kocluk_s_seeded_exams_with_the_same_ids()
    {
        using var document = JsonDocument.Parse(await Client("SystemAdmin").GetStringAsync("/api/curriculum/v1/exams"));
        var exams = document.RootElement.EnumerateArray().Select(item => (item.GetProperty("code").GetString(), item.GetProperty("id").GetGuid())).ToArray();
        Assert.Equal(new[] { "LGS", "TYT", "AYT", "YDT", "TDP" }, exams.Select(item => item.Item1).ToArray());
        Assert.Equal(Guid.Parse("f0ca1000-0000-4000-8000-000000000002"), exams[1].Item2);
    }

    [Fact]
    public async Task A_lesson_tree_nests_study_topics_under_their_upper_topic()
    {
        var admin = Client("SystemAdmin");
        Assert.Contains("\"name\":\"TYT Matematik\"", await admin.GetStringAsync("/api/curriculum/v1/lessons?exam=tyt"));
        Assert.Equal("[]", await admin.GetStringAsync("/api/curriculum/v1/lessons?exam=LGS"));

        using var tree = JsonDocument.Parse(await admin.GetStringAsync($"/api/curriculum/v1/lessons/{Lesson}/tree"));
        var unit = Assert.Single(tree.RootElement.GetProperty("units").EnumerateArray());
        var upper = Assert.Single(unit.GetProperty("topics").EnumerateArray());
        Assert.Equal(Upper, upper.GetProperty("id").GetGuid());
        var study = Assert.Single(upper.GetProperty("children").EnumerateArray());
        Assert.Equal(Study, study.GetProperty("id").GetGuid());
        Assert.Equal(HttpStatusCode.NotFound, (await admin.GetAsync($"/api/curriculum/v1/lessons/{Guid.NewGuid()}/tree")).StatusCode);
    }

    [Fact]
    public async Task A_topic_lists_only_the_outcomes_of_its_approved_links()
    {
        var admin = Client("SystemAdmin");
        using var outcomes = JsonDocument.Parse(await admin.GetStringAsync($"/api/curriculum/v1/topics/{Study}/outcomes"));
        var outcome = Assert.Single(outcomes.RootElement.EnumerateArray());
        Assert.Equal(Approved, outcome.GetProperty("id").GetGuid());
        Assert.Equal(HttpStatusCode.NotFound, (await admin.GetAsync($"/api/curriculum/v1/topics/{Guid.NewGuid()}/outcomes")).StatusCode);
    }

    [Fact]
    public async Task Read_copies_fetch_missed_change_sets_in_order_with_the_service_key_only()
    {
        var client = _factory.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/internal/curriculum/v1/change-sets")).StatusCode);

        client.DefaultRequestHeaders.Add("X-Internal-Service-Key", ServiceKey);
        using (var all = JsonDocument.Parse(await client.GetStringAsync("/internal/curriculum/v1/change-sets")))
            Assert.Equal(new long[] { 1, 2 }, all.RootElement.EnumerateArray().Select(item => item.GetProperty("sequence").GetInt64()).ToArray());
        using (var after = JsonDocument.Parse(await client.GetStringAsync("/internal/curriculum/v1/change-sets?after=1")))
            Assert.Equal("KM2 bağlantıları", Assert.Single(after.RootElement.EnumerateArray()).GetProperty("summary").GetString());
        Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync("/internal/curriculum/v1/change-sets?after=-1")).StatusCode);
    }
    [Fact]
    public async Task Read_copies_compare_against_the_whole_snapshot_with_the_service_key_only()
    {
        var client = _factory.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/internal/curriculum/v1/snapshot")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Client("SystemAdmin").GetAsync("/internal/curriculum/v1/snapshot")).StatusCode);

        client.DefaultRequestHeaders.Add("X-Internal-Service-Key", ServiceKey);
        using var response = await client.GetAsync("/internal/curriculum/v1/snapshot");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("application/json", response.Content.Headers.ContentType?.MediaType);
        using var snapshot = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var root = snapshot.RootElement;
        Assert.Equal("curriculum-import/v1", root.GetProperty("format").GetString());
        Assert.Equal(2, root.GetProperty("sequence").GetInt64());
        Assert.Equal(5, root.GetProperty("exams").GetArrayLength());
        Assert.Equal(Study, root.GetProperty("topics").EnumerateArray().Single(topic => topic.GetProperty("ParentId").ValueKind == JsonValueKind.String).GetProperty("Id").GetGuid());
        Assert.Equal(2, root.GetProperty("outcomes").GetArrayLength());
        Assert.True(root.GetProperty("outcomes")[0].TryGetProperty("ParentOutcomeId", out _));
        var approved = root.GetProperty("topicOutcomes").EnumerateArray().Single(link => link.GetProperty("IsApproved").GetBoolean());
        // Timestamps are UTC text with microseconds, whatever the database session's time zone is.
        Assert.Matches(@"^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}\.\d{6}Z$", approved.GetProperty("ReviewedAt").GetString());
        Assert.Single(root.GetProperty("yksScopes").EnumerateArray());
        Assert.Single(root.GetProperty("editionLessonBindings").EnumerateArray());
        foreach (var list in new[] { "versions", "lessons", "units", "officialEditions", "officialTopics", "outcomeSources" })
            Assert.Equal(JsonValueKind.Array, root.GetProperty(list).ValueKind);
    }

    [Fact]
    public async Task An_edit_is_recorded_as_one_change_set_with_the_rows_as_they_now_are()
    {
        await using (var db = Db())
        {
            await using var transaction = await db.Database.BeginTransactionAsync();
            var topic = await db.Topics.SingleAsync(item => item.Id == Study);
            topic.SetActive(false);
            db.EditionLessonBindings.Remove(await db.EditionLessonBindings.SingleAsync(binding => binding.EditionId == Edition && binding.LessonId == Lesson));
            await db.SaveChangesAsync();
            var changes = new CurriculumChanges().Upsert("topics", new { Id = Study }).Upsert("topics", new { Id = Study })
                .Delete("editionLessonBindings", new { EditionId = Edition, LessonId = Lesson });
            Assert.Equal(3, await new CurriculumChangeRecorder(db).RecordAsync("Konu pasife alındı", null, DateTime.UtcNow, changes, default));
            Assert.Null(await new CurriculumChangeRecorder(db).RecordAsync("Boş", null, DateTime.UtcNow, new CurriculumChanges(), default));
            await transaction.CommitAsync();
        }

        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Add("X-Internal-Service-Key", ServiceKey);
        using var feed = JsonDocument.Parse(await client.GetStringAsync("/internal/curriculum/v1/change-sets?after=2"));
        var set = Assert.Single(feed.RootElement.EnumerateArray());
        Assert.Equal(3, set.GetProperty("sequence").GetInt64());
        using var payload = JsonDocument.Parse(set.GetProperty("payload").GetString()!);
        Assert.Equal("curriculum-change/v1", payload.RootElement.GetProperty("format").GetString());
        Assert.Equal("changes", payload.RootElement.GetProperty("kind").GetString());
        var row = Assert.Single(payload.RootElement.GetProperty("upserts").GetProperty("topics").EnumerateArray());
        Assert.False(row.GetProperty("IsActive").GetBoolean());
        var deleted = Assert.Single(payload.RootElement.GetProperty("deletes").GetProperty("editionLessonBindings").EnumerateArray());
        Assert.Equal((Edition.ToString(), Lesson.ToString()), (deleted.GetProperty("EditionId").GetString(), deleted.GetProperty("LessonId").GetString()));

        // The recorded row is the snapshot's row: a read copy that applies it ends up where a fresh comparison would.
        using var snapshot = JsonDocument.Parse(await client.GetStringAsync("/internal/curriculum/v1/snapshot"));
        Assert.Equal(3, snapshot.RootElement.GetProperty("sequence").GetInt64());
        Assert.True(JsonElement.DeepEquals(row, snapshot.RootElement.GetProperty("topics").EnumerateArray().Single(item => item.GetProperty("Id").GetGuid() == Study)));
    }

    [Fact]
    public async Task A_change_set_needs_the_edit_s_transaction_saved_rows_and_link_only_deletes()
    {
        await using var db = Db();
        var recorder = new CurriculumChangeRecorder(db);
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            recorder.RecordAsync("Dışarıda", null, DateTime.UtcNow, new CurriculumChanges().Upsert("topics", new { Id = Study }), default));
        Assert.Throws<ArgumentException>(() => new CurriculumChanges().Delete("topics", new { Id = Study }));
        Assert.Throws<ArgumentException>(() => new CurriculumChanges().Upsert("topics", new { TopicId = Study }));
        Assert.Throws<ArgumentException>(() => new CurriculumChanges().Upsert("nodes", new { Id = Study }));
        Assert.Throws<ArgumentException>(() => new CurriculumChanges().Delete("topicOutcomes", new { TopicId = Study, OutcomeId = Pending }));
        Assert.Throws<ArgumentException>(() => new CurriculumChanges().Upsert("editionLessonBindings", new { EditionId = Edition, LessonId = Lesson })
            .Delete("editionLessonBindings", new { EditionId = Edition, LessonId = Lesson }));

        await using var transaction = await db.Database.BeginTransactionAsync();
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            recorder.RecordAsync("Yok", null, DateTime.UtcNow, new CurriculumChanges().Upsert("topics", new { Id = Guid.NewGuid() }), default));
        await transaction.RollbackAsync();
        await using var check = Db();
        Assert.Equal(2, await check.ChangeSets.CountAsync());
    }

    [Fact]
    public async Task Other_services_resolve_ids_and_check_placements_with_the_service_key_only()
    {
        var client = _factory.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await client.PostAsync("/internal/curriculum/v1/resolve", Json(new { ids = new[] { Lesson } }))).StatusCode);
        client.DefaultRequestHeaders.Add("X-Internal-Service-Key", ServiceKey);

        using (var resolved = JsonDocument.Parse(await (await client.PostAsync("/internal/curriculum/v1/resolve",
                   Json(new { ids = new[] { Lesson, Study, Approved, Guid.NewGuid() } }))).Content.ReadAsStringAsync()))
        {
            var nodes = resolved.RootElement.EnumerateArray().ToDictionary(node => node.GetProperty("id").GetGuid());
            Assert.Equal(3, nodes.Count);
            Assert.Equal("topic", nodes[Study].GetProperty("kind").GetString());
            Assert.Equal("TYT Matematik › Sayılar › Temel Kavramlar › Rakam ve Sayı", nodes[Study].GetProperty("path").GetString());
            Assert.Equal("MAT.1.1", nodes[Approved].GetProperty("code").GetString());
            Assert.Equal("TYT", nodes[Lesson].GetProperty("examCode").GetString());
        }

        async Task<JsonElement> Check(object placement)
        {
            var response = await client.PostAsync("/internal/curriculum/v1/placements/check", Json(placement));
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            return document.RootElement.Clone();
        }

        // The outcome's approved link is on the study topic under the chosen upper topic: it fits.
        var fits = await Check(new { lessonId = Lesson, unitId = Unit, topicId = Upper, outcomeIds = new[] { Approved } });
        Assert.True(fits.GetProperty("valid").GetBoolean());
        Assert.Equal(0, fits.GetProperty("issues").GetArrayLength());

        var pending = await Check(new { lessonId = Lesson, unitId = Unit, topicId = Study, outcomeIds = new[] { Pending } });
        Assert.False(pending.GetProperty("valid").GetBoolean());
        Assert.Equal("Curriculum.OutcomeNotLinked", Assert.Single(pending.GetProperty("issues").EnumerateArray()).GetProperty("code").GetString());

        var noLesson = await Check(new { topicId = Study });
        Assert.Contains(noLesson.GetProperty("issues").EnumerateArray(), issue => issue.GetProperty("code").GetString() == "Curriculum.LessonRequired");

        var unknownUnit = await Check(new { lessonId = Lesson, unitId = Guid.NewGuid() });
        Assert.Equal("Curriculum.UnitNotFound", Assert.Single(unknownUnit.GetProperty("issues").EnumerateArray()).GetProperty("code").GetString());
    }

    [Fact]
    public async Task Services_read_a_lesson_s_whole_bundle_with_the_service_key_only()
    {
        Assert.Equal(HttpStatusCode.Unauthorized, (await _factory.CreateClient().GetAsync($"/internal/curriculum/v1/lessons/{Lesson}/bundle")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Client("SystemAdmin").GetAsync("/internal/curriculum/v1/exams")).StatusCode);

        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Add("X-Internal-Service-Key", ServiceKey);
        using var bundle = JsonDocument.Parse(await client.GetStringAsync($"/internal/curriculum/v1/lessons/{Lesson}/bundle"));
        var root = bundle.RootElement;
        Assert.Equal("TYT Matematik", root.GetProperty("lesson").GetProperty("name").GetString());
        Assert.Single(root.GetProperty("units").EnumerateArray());
        Assert.Equal(2, root.GetProperty("topics").GetArrayLength());
        Assert.Single(root.GetProperty("editions").EnumerateArray());
        Assert.Equal(2, root.GetProperty("outcomes").GetArrayLength());
        var link = Assert.Single(root.GetProperty("links").EnumerateArray());
        Assert.Equal((Study, Approved), (link.GetProperty("topicId").GetGuid(), link.GetProperty("outcomeId").GetGuid()));
        Assert.Single(root.GetProperty("yksScopes").EnumerateArray());
        Assert.Equal(2, root.GetProperty("sequence").GetInt64());

        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/internal/curriculum/v1/lessons/{Guid.NewGuid()}/bundle")).StatusCode);
        using var lessons = JsonDocument.Parse(await client.GetStringAsync("/internal/curriculum/v1/lessons?exam=tyt"));
        Assert.Single(lessons.RootElement.EnumerateArray());
        using var sequence = JsonDocument.Parse(await client.GetStringAsync("/internal/curriculum/v1/sequence"));
        Assert.Equal(2, sequence.RootElement.GetProperty("sequence").GetInt64());
    }

    private static StringContent Json(object value) => new(JsonSerializer.Serialize(value), Encoding.UTF8, "application/json");
}
