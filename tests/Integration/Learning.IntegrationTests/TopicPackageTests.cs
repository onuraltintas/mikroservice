using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Json;
using Learning.Application;
using Learning.Domain;
using Learning.Infrastructure;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Shared.IntegrationTests.Fixtures;

namespace Learning.IntegrationTests;

/// <summary>ADR-004 L1.2–L1.4: editors build topic packages; students see only what their entitlements and the packages allow.</summary>
public sealed class TopicPackageTests : IAsyncLifetime
{
    private readonly PostgresFixture _postgres = new();
    private readonly FakeAccess _access = new();
    private WebApplicationFactory<Program> _factory = null!;

    public async Task InitializeAsync()
    {
        await _postgres.InitializeAsync();
        await using (var db = new LearningDbContext(new DbContextOptionsBuilder<LearningDbContext>().UseLearningDatabase(_postgres.ConnectionString).Options))
            await db.Database.MigrateAsync();
        _factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Testing");
            builder.UseSetting("LEARNING_CONNECTION_STRING", _postgres.ConnectionString);
            builder.UseSetting("JWT_SECRET", LearningHostTests.Secret);
            builder.UseSetting("JWT_ISSUER", LearningHostTests.Issuer);
            builder.UseSetting("JWT_AUDIENCE", LearningHostTests.Audience);
            builder.UseSetting("JWT_KEY_ID", "tests");
            builder.UseSetting("AllowedHosts", "*");
            builder.UseSetting("INTERNAL_SERVICE_API_KEY", LearningHostTests.ServiceKey);
            builder.ConfigureTestServices(services =>
            {
                services.AddSingleton<ICurriculumTree>(new FakeCurriculum());
                services.AddSingleton<IContentCatalog>(new FakeContent());
                services.AddSingleton<ILearningAccess>(_access);
            });
        });
    }

    public async Task DisposeAsync()
    {
        await _factory.DisposeAsync();
        await _postgres.DisposeAsync();
    }

    private HttpClient Editor() => Client(new Claim(ClaimTypes.Role, "Editor"), new Claim("permission", LearningProduct.ManagePermission));

    private HttpClient Student(Guid id) => Client(id, new Claim(ClaimTypes.Role, "Student"), new Claim("platform_product", "learning"));

    private HttpClient Client(params Claim[] claims) => Client(Guid.NewGuid(), claims);

    private HttpClient Client(Guid id, params Claim[] claims)
    {
        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer",
            LearningHostTests.Token([new Claim("sub", id.ToString()), .. claims]));
        return client;
    }

    private static async Task<JsonElement> Json(HttpResponseMessage response, HttpStatusCode expected)
    {
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == expected, $"{(int)response.StatusCode}: {text}");
        return JsonDocument.Parse(text).RootElement.Clone();
    }

    [Fact]
    public async Task An_editor_builds_and_publishes_a_topic_package_and_a_student_with_the_package_studies_it()
    {
        var editor = Editor();
        var lessons = await Json(await editor.GetAsync("/api/learning/v1/editor/lessons"), HttpStatusCode.OK);
        Assert.Equal(2, lessons.GetArrayLength());

        var lesson = await Json(await editor.GetAsync($"/api/learning/v1/editor/lessons/{FakeCurriculum.Lgs}"), HttpStatusCode.OK);
        Assert.Equal(2, lesson.GetProperty("topics").GetArrayLength());
        Assert.Equal(1, lesson.GetProperty("topicsWithoutContent").GetInt32());
        Assert.Equal(2, lesson.GetProperty("topicsWithoutPackage").GetInt32());

        var topic = await Json(await editor.GetAsync($"/api/learning/v1/editor/topics/{FakeCurriculum.Fractions}"), HttpStatusCode.OK);
        Assert.Equal(JsonValueKind.Null, topic.GetProperty("package").ValueKind);
        Assert.Equal(2, topic.GetProperty("available").GetArrayLength());

        var wrongRole = await editor.PutAsJsonAsync($"/api/learning/v1/editor/topics/{FakeCurriculum.Fractions}/package", new
        {
            lessonId = FakeCurriculum.Lgs, revision = (int?)null,
            items = new[] { new { contentId = FakeContent.Question, role = "Lecture", requiredForCompletion = false } }
        });
        Assert.Equal(HttpStatusCode.BadRequest, wrongRole.StatusCode);
        Assert.Contains("Learning.PackageRole", await wrongRole.Content.ReadAsStringAsync());

        var saved = await Json(await editor.PutAsJsonAsync($"/api/learning/v1/editor/topics/{FakeCurriculum.Fractions}/package", new
        {
            lessonId = FakeCurriculum.Lgs, revision = (int?)null,
            items = new object[]
            {
                new { contentId = FakeContent.Video, role = "Lecture", requiredForCompletion = true, estimatedMinutes = 12 },
                new { contentId = FakeContent.Question, role = "TopicTest", requiredForCompletion = false }
            }
        }), HttpStatusCode.OK);
        Assert.Equal("Draft", saved.GetProperty("status").GetString());
        var revision = saved.GetProperty("revision").GetInt32();
        Assert.Equal(2, saved.GetProperty("items").GetArrayLength());
        Assert.Equal(3, saved.GetProperty("items")[0].GetProperty("versionNo").GetInt32());

        var stale = await editor.PutAsJsonAsync($"/api/learning/v1/editor/topics/{FakeCurriculum.Fractions}/package",
            new { lessonId = FakeCurriculum.Lgs, revision = revision - 1, items = Array.Empty<object>() });
        Assert.Contains("Learning.PackageChanged", await stale.Content.ReadAsStringAsync());

        var studentId = Guid.NewGuid();
        _access.Scopes[studentId] = LearningAccessScope.FromEntitlements(["learning.okul-8", "learning.lgs"]);
        var student = Student(studentId);
        Assert.Empty((await Json(await student.GetAsync("/api/learning/v1/catalog"), HttpStatusCode.OK)).GetProperty("lessons").EnumerateArray());
        Assert.Equal(HttpStatusCode.NotFound, (await student.GetAsync($"/api/learning/v1/topics/{FakeCurriculum.Fractions}")).StatusCode);

        var published = await Json(await editor.PostAsJsonAsync($"/api/learning/v1/editor/topics/{FakeCurriculum.Fractions}/package/publish",
            new { revision }), HttpStatusCode.OK);
        Assert.Equal("Published", published.GetProperty("status").GetString());

        var catalog = await Json(await student.GetAsync("/api/learning/v1/catalog"), HttpStatusCode.OK);
        Assert.True(catalog.GetProperty("hasAccess").GetBoolean());
        var listed = Assert.Single(catalog.GetProperty("lessons").EnumerateArray());
        Assert.Equal((FakeCurriculum.Lgs, 1), (listed.GetProperty("id").GetGuid(), listed.GetProperty("topicCount").GetInt32()));

        var lessonPage = await Json(await student.GetAsync($"/api/learning/v1/lessons/{FakeCurriculum.Lgs}"), HttpStatusCode.OK);
        var unit = Assert.Single(lessonPage.GetProperty("units").EnumerateArray());
        var shown = Assert.Single(unit.GetProperty("topics").EnumerateArray());
        Assert.Equal((FakeCurriculum.Fractions, 2, 12), (shown.GetProperty("id").GetGuid(), shown.GetProperty("itemCount").GetInt32(),
            shown.GetProperty("estimatedMinutes").GetInt32()));

        var topicPage = await Json(await student.GetAsync($"/api/learning/v1/topics/{FakeCurriculum.Fractions}"), HttpStatusCode.OK);
        var sections = topicPage.GetProperty("sections").EnumerateArray().ToArray();
        Assert.Equal(new[] { "Lecture", "TopicTest" }, sections.Select(section => section.GetProperty("role").GetString()).ToArray());
        Assert.Equal("Konu anlatımı", sections[0].GetProperty("name").GetString());
        var itemId = sections[0].GetProperty("items")[0].GetProperty("id").GetGuid();

        var opened = await Json(await student.GetAsync($"/api/learning/v1/items/{itemId}"), HttpStatusCode.OK);
        Assert.Equal(FakeContent.Video, opened.GetProperty("content").GetProperty("contentId").GetGuid());
        Assert.Equal("hls", opened.GetProperty("media")[0].GetProperty("kind").GetString());

        // A student without the LGS package, or with only a TYT one, sees nothing of it.
        var other = Guid.NewGuid();
        _access.Scopes[other] = LearningAccessScope.FromEntitlements(["learning.yks-tyt"]);
        var outsider = Student(other);
        Assert.Empty((await Json(await outsider.GetAsync("/api/learning/v1/catalog"), HttpStatusCode.OK)).GetProperty("lessons").EnumerateArray());
        Assert.Equal(HttpStatusCode.NotFound, (await outsider.GetAsync($"/api/learning/v1/lessons/{FakeCurriculum.Lgs}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await outsider.GetAsync($"/api/learning/v1/items/{itemId}")).StatusCode);
        Assert.False((await Json(await Student(Guid.NewGuid()).GetAsync("/api/learning/v1/catalog"), HttpStatusCode.OK)).GetProperty("hasAccess").GetBoolean());
    }

    [Fact]
    public async Task Students_do_not_edit_and_editors_do_not_study_without_the_student_role()
    {
        Assert.Equal(HttpStatusCode.Forbidden, (await Student(Guid.NewGuid()).GetAsync("/api/learning/v1/editor/lessons")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Editor().GetAsync("/api/learning/v1/catalog")).StatusCode);
        // A student token of another product is not a maxöğren student.
        Assert.Equal(HttpStatusCode.Forbidden, (await Client(new Claim(ClaimTypes.Role, "Student"), new Claim("platform_product", "coaching")).GetAsync("/api/learning/v1/catalog")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await _factory.CreateClient().GetAsync("/api/learning/v1/catalog")).StatusCode);
    }

    [Fact]
    public void Entitlements_open_the_lessons_of_their_exam_or_grade()
    {
        var lgs = LearningAccessScope.FromEntitlements(["learning.okul-8", "learning.lgs"]);
        Assert.True(lgs.AllowsLesson("LGS", 8));
        Assert.True(lgs.AllowsLesson(null, 8));
        Assert.False(lgs.AllowsLesson("TYT", null));
        Assert.False(lgs.AllowsLesson(null, 7));
        var grade9 = LearningAccessScope.FromEntitlements(["learning.okul-9"]);
        Assert.False(grade9.AllowsLesson("TYT", 9));
        Assert.True(LearningAccessScope.All.AllowsLesson("AYT", 12));
        Assert.True(LearningAccessScope.FromEntitlements([]).IsEmpty);
    }

    private sealed class FakeAccess : ILearningAccess
    {
        public readonly System.Collections.Concurrent.ConcurrentDictionary<Guid, LearningAccessScope> Scopes = new();

        public Task<LearningAccessScope> GetScopeAsync(Guid userId, CancellationToken cancellationToken) =>
            Task.FromResult(Scopes.TryGetValue(userId, out var scope) ? scope : LearningAccessScope.None);
    }

    private sealed class FakeCurriculum : ICurriculumTree
    {
        public static readonly Guid Lgs = Guid.Parse("1e000000-0000-4000-8000-000000000001");
        public static readonly Guid Tyt = Guid.Parse("1e000000-0000-4000-8000-000000000002");
        public static readonly Guid Unit = Guid.Parse("1e000000-0000-4000-8000-000000000003");
        public static readonly Guid Fractions = Guid.Parse("1e000000-0000-4000-8000-000000000004");
        public static readonly Guid Decimals = Guid.Parse("1e000000-0000-4000-8000-000000000005");

        private static readonly CurriculumLessonInfo LgsLesson = new(Lgs, "LGS Matematik", "LGS", 8, true);

        public Task<IReadOnlyList<CurriculumLessonInfo>> ListLessonsAsync(CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<CurriculumLessonInfo>>([LgsLesson, new(Tyt, "TYT Matematik", "TYT", null, true)]);

        public Task<CurriculumLessonTree?> GetLessonAsync(Guid lessonId, CancellationToken cancellationToken) =>
            Task.FromResult(lessonId == Lgs
                ? new CurriculumLessonTree(LgsLesson, [new(Unit, "Kesirler", 1, true)],
                    [new(Fractions, Unit, null, "Kesirlerle toplama", 1, true), new(Decimals, Unit, null, "Ondalık gösterim", 2, true)])
                : null);
    }

    private sealed class FakeContent : IContentCatalog
    {
        public static readonly Guid Video = Guid.Parse("2e000000-0000-4000-8000-000000000001");
        public static readonly Guid Question = Guid.Parse("2e000000-0000-4000-8000-000000000002");

        public Task<IReadOnlyList<ContentTopicItem>> ListTopicAsync(Guid topicId, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<ContentTopicItem>>(topicId == FakeCurriculum.Fractions
                ? [new(Video, 3, "Video", "Kesirler anlatımı", null, null, 600, null, DateTime.UtcNow),
                   new(Question, 1, "Question", "Kesir sorusu", "Assessment", 2, 60, null, DateTime.UtcNow)]
                : []);

        public Task<IReadOnlyList<ContentTopicSummary>> SummarizeTopicsAsync(IReadOnlyCollection<Guid> topicIds, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<ContentTopicSummary>>(topicIds.Contains(FakeCurriculum.Fractions)
                ? [new(FakeCurriculum.Fractions, new Dictionary<string, int> { ["Video"] = 1, ["Question"] = 1 })]
                : []);

        public Task<ContentDelivery?> GetAsync(Guid contentId, int versionNo, CancellationToken cancellationToken) =>
            Task.FromResult<ContentDelivery?>(new(contentId, versionNo, contentId == Video ? "Video" : "Question", "İçerik",
                JsonDocument.Parse("""{"assetId":"3e000000-0000-4000-8000-000000000001"}""").RootElement.Clone()));

        public Task<ContentMedia?> MediaAsync(Guid contentId, int versionNo, CancellationToken cancellationToken) =>
            Task.FromResult<ContentMedia?>(new(contentId, versionNo,
                [new(Guid.Parse("3e000000-0000-4000-8000-000000000001"), "hls", "https://sandbox.example.invalid/api/content/media/t/hls/master.m3u8",
                    "application/vnd.apple.mpegurl", DateTime.UtcNow.AddHours(2))]));
    }
}
