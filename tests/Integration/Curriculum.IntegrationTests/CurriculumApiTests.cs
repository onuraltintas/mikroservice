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
}
