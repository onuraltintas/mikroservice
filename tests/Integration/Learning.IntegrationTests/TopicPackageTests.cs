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
    private readonly FakeParents _parents = new();
    private readonly FakeSeats _seats = new();
    private readonly FakeChat _chat = new();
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
            builder.UseSetting("Learning:Reminders", "false");
            builder.UseSetting("Learning:LibrarySync", "false");
            builder.UseSetting("INTERNAL_SERVICE_API_KEY", LearningHostTests.ServiceKey);
            // ADR-005 A4: the AI client is on (the conversation itself is the fake below); Identity is not reachable here.
            builder.UseSetting("Services:AiService", "http://ai.invalid");
            builder.UseSetting("Services:IdentityService", "http://127.0.0.1:1");
            builder.ConfigureTestServices(services =>
            {
                LearningHostTests.WaitForTheBus(services);
                services.AddSingleton<ICurriculumTree>(new FakeCurriculum());
                services.AddSingleton<IContentCatalog>(new FakeContent());
                services.AddSingleton<ILearningAccess>(_access);
                services.AddSingleton<ILearningParentAccess>(_parents);
                services.AddSingleton<ILearningSeatPools>(_seats);
                services.AddSingleton<EduPlatform.Shared.Ai.IAiChat>(_chat);
            });
        });
    }

    public async Task DisposeAsync()
    {
        await LearningHostTests.StopHost(_factory);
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

    /// <summary>Builds and publishes the Fractions package (video lecture + question topic test) and returns its item ids.</summary>
    private async Task<(Guid Video, Guid Test)> PublishedFractionsAsync()
    {
        var editor = Editor();
        var saved = await Json(await editor.PutAsJsonAsync($"/api/learning/v1/editor/topics/{FakeCurriculum.Fractions}/package", new
        {
            lessonId = FakeCurriculum.Lgs, revision = (int?)null,
            items = new object[]
            {
                new { contentId = FakeContent.Video, role = "Lecture", requiredForCompletion = true },
                new { contentId = FakeContent.Question, role = "TopicTest" }
            }
        }), HttpStatusCode.OK);
        await Json(await editor.PostAsJsonAsync($"/api/learning/v1/editor/topics/{FakeCurriculum.Fractions}/package/publish",
            new { revision = saved.GetProperty("revision").GetInt32() }), HttpStatusCode.OK);
        var items = saved.GetProperty("items").EnumerateArray().ToArray();
        return (items[0].GetProperty("id").GetGuid(), items[1].GetProperty("id").GetGuid());
    }

    [Fact]
    public async Task A_student_studies_takes_the_topic_test_sees_the_key_and_the_report()
    {
        var (video, test) = await PublishedFractionsAsync();
        var studentId = Guid.NewGuid();
        _access.Scopes[studentId] = LearningAccessScope.FromEntitlements(["learning.lgs"]);
        var student = Student(studentId);

        var studied = await Json(await student.PostAsJsonAsync($"/api/learning/v1/items/{video}/study",
            new { positionSeconds = 95, secondsSpent = 9_999, completed = true }), HttpStatusCode.OK);
        // 11.12.2026: the topic in progress is offered on the home page.
        var recent = Assert.Single((await Json(await student.GetAsync("/api/learning/v1/reports"), HttpStatusCode.OK)).GetProperty("recentTopics").EnumerateArray());
        Assert.Equal(FakeCurriculum.Fractions, recent.GetProperty("topicId").GetGuid());
        Assert.Equal((95, 300), (studied.GetProperty("positionSeconds").GetInt32(), studied.GetProperty("secondsSpent").GetInt32()));
        // The topic has a topic test: finishing the lecture does not complete it.
        var progress = await Json(await student.GetAsync($"/api/learning/v1/topics/{FakeCurriculum.Fractions}/progress"), HttpStatusCode.OK);
        Assert.Equal(("InProgress", 1, 2), (progress.GetProperty("status").GetString(), progress.GetProperty("itemsCompleted").GetInt32(),
            progress.GetProperty("itemsTotal").GetInt32()));

        Assert.Equal(HttpStatusCode.BadRequest, (await student.PostAsync($"/api/learning/v1/items/{video}/tests", null)).StatusCode);
        var session = await Json(await student.PostAsync($"/api/learning/v1/items/{test}/tests", null), HttpStatusCode.OK);
        var sessionId = session.GetProperty("id").GetGuid();
        Assert.Single(session.GetProperty("questions").EnumerateArray());
        Assert.Equal(sessionId, (await Json(await student.PostAsync($"/api/learning/v1/items/{test}/tests", null), HttpStatusCode.OK)).GetProperty("id").GetGuid());
        // Another student cannot see or answer it.
        var stranger = Guid.NewGuid();
        _access.Scopes[stranger] = LearningAccessScope.FromEntitlements(["learning.lgs"]);
        Assert.Equal(HttpStatusCode.NotFound, (await Student(stranger).GetAsync($"/api/learning/v1/tests/{sessionId}")).StatusCode);

        Assert.Equal(HttpStatusCode.NoContent, (await student.PutAsJsonAsync($"/api/learning/v1/tests/{sessionId}/answers/1",
            new { response = new { parts = new { a = "c1" } }, durationMs = 20_000 })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await student.PutAsJsonAsync($"/api/learning/v1/tests/{sessionId}/answers/1",
            new { response = new { parts = new { a = "c0" } }, durationMs = 30_000, flagged = true })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await student.GetAsync($"/api/learning/v1/tests/{sessionId}/result")).StatusCode);

        var result = await Json(await student.PostAsync($"/api/learning/v1/tests/{sessionId}/submit", null), HttpStatusCode.OK);
        Assert.Equal((100.0, 1, 0), (result.GetProperty("percent").GetDouble(), result.GetProperty("correct").GetInt32(), result.GetProperty("wrong").GetInt32()));
        var question = Assert.Single(result.GetProperty("questions").EnumerateArray());
        Assert.Equal("c0", question.GetProperty("solution").GetProperty("correct").GetString());
        Assert.Contains("Learning.TestSubmitted", await (await student.PutAsJsonAsync($"/api/learning/v1/tests/{sessionId}/answers/1",
            new { response = new { parts = new { a = "c1" } } })).Content.ReadAsStringAsync());

        progress = await Json(await student.GetAsync($"/api/learning/v1/topics/{FakeCurriculum.Fractions}/progress"), HttpStatusCode.OK);
        Assert.Equal(("Completed", 100.0), (progress.GetProperty("status").GetString(), progress.GetProperty("bestScorePercent").GetDouble()));
        // 11.12.2026: the submitted test finishes its item too.
        Assert.Equal((2, 2), (progress.GetProperty("itemsCompleted").GetInt32(), progress.GetProperty("itemsTotal").GetInt32()));
        var lessonProgress = Assert.Single((await Json(await student.GetAsync($"/api/learning/v1/lessons/{FakeCurriculum.Lgs}/progress"), HttpStatusCode.OK)).EnumerateArray());
        Assert.Equal("Completed", lessonProgress.GetProperty("status").GetString());

        var report = await Json(await student.GetAsync("/api/learning/v1/reports"), HttpStatusCode.OK);
        Assert.Equal((1, 1, 5), (report.GetProperty("topicsCompleted").GetInt32(), report.GetProperty("tests").GetInt32(), report.GetProperty("studyMinutes").GetInt32()));
        var lessonRow = Assert.Single(report.GetProperty("lessons").EnumerateArray());
        Assert.Equal("LGS Matematik", lessonRow.GetProperty("lessonName").GetString());
        Assert.Single((await Json(await student.GetAsync($"/api/learning/v1/tests?topicId={FakeCurriculum.Fractions}"), HttpStatusCode.OK)).EnumerateArray());
        Assert.Single((await Json(await student.GetAsync("/api/learning/v1/flagged"), HttpStatusCode.OK)).EnumerateArray());

        // ADR-004 L5.1: the answer counts for its outcome; one answer is too few to call it a gap.
        var outcome = Assert.Single((await Json(await student.GetAsync("/api/learning/v1/mastery"), HttpStatusCode.OK)).EnumerateArray());
        Assert.Equal(("M.8.1.1", "Kesirlerle toplama yapar.", 1, "TooFew", "LGS Matematik"), (outcome.GetProperty("code").GetString(), outcome.GetProperty("name").GetString(),
            outcome.GetProperty("answered").GetInt32(), outcome.GetProperty("level").GetString(), outcome.GetProperty("lessonName").GetString()));
        Assert.Empty((await Json(await student.GetAsync("/api/learning/v1/gaps"), HttpStatusCode.OK)).EnumerateArray());
        // ADR-004 L5.3: too few answers for a discrimination index.
        var discrimination = await Json(await Editor().GetAsync($"/api/learning/v1/editor/items/{FakeContent.Question}/discrimination"), HttpStatusCode.OK);
        Assert.Equal(JsonValueKind.Null, discrimination.GetProperty("index").ValueKind);
        Assert.True(discrimination.GetProperty("answered").GetInt32() >= 1);

        // ADR-004 L5.2: "Bana göre soru çöz" picks the topic's questions; the open one comes back until it is submitted.
        var adaptive = await Json(await student.PostAsync($"/api/learning/v1/topics/{FakeCurriculum.Fractions}/adaptive-test", null), HttpStatusCode.OK);
        Assert.Equal(("Adaptive", 1), (adaptive.GetProperty("kind").GetString(), adaptive.GetProperty("questions").GetArrayLength()));
        Assert.Equal(adaptive.GetProperty("id").GetGuid(), (await Json(await student.PostAsync(
            $"/api/learning/v1/topics/{FakeCurriculum.Fractions}/adaptive-test", null), HttpStatusCode.OK)).GetProperty("id").GetGuid());
        Assert.Equal(HttpStatusCode.NotFound, (await Student(Guid.NewGuid()).PostAsync($"/api/learning/v1/topics/{FakeCurriculum.Fractions}/adaptive-test", null)).StatusCode);
    }

    [Fact]
    public async Task A_student_keeps_favorites_notes_and_ratings_of_their_own()
    {
        var (video, _) = await PublishedFractionsAsync();
        var studentId = Guid.NewGuid();
        _access.Scopes[studentId] = LearningAccessScope.FromEntitlements(["learning.lgs"]);
        var student = Student(studentId);

        var favorite = await Json(await student.PostAsJsonAsync("/api/learning/v1/favorites", new { kind = "Topic", targetId = FakeCurriculum.Fractions }), HttpStatusCode.OK);
        Assert.Equal(favorite.GetProperty("id").GetGuid(), (await Json(await student.PostAsJsonAsync("/api/learning/v1/favorites",
            new { kind = "Topic", targetId = FakeCurriculum.Fractions }), HttpStatusCode.OK)).GetProperty("id").GetGuid());
        await Json(await student.PostAsJsonAsync("/api/learning/v1/favorites", new { kind = "Item", targetId = video }), HttpStatusCode.OK);
        Assert.Equal(HttpStatusCode.BadRequest, (await student.PostAsJsonAsync("/api/learning/v1/favorites", new { kind = "Topic", targetId = FakeCurriculum.Decimals })).StatusCode);
        Assert.Equal(2, (await Json(await student.GetAsync("/api/learning/v1/favorites"), HttpStatusCode.OK)).GetArrayLength());

        var note = await Json(await student.PostAsJsonAsync("/api/learning/v1/notes", new { itemId = video, text = "  Payda eşitle  ", atSeconds = 42 }), HttpStatusCode.OK);
        Assert.Equal("Payda eşitle", note.GetProperty("text").GetString());
        var noteId = note.GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.BadRequest, (await student.PostAsJsonAsync("/api/learning/v1/notes", new { itemId = video, text = " " })).StatusCode);
        var other = Guid.NewGuid();
        _access.Scopes[other] = LearningAccessScope.FromEntitlements(["learning.lgs"]);
        Assert.Equal(HttpStatusCode.NotFound, (await Student(other).PutAsJsonAsync($"/api/learning/v1/notes/{noteId}", new { text = "x" })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Student(other).DeleteAsync($"/api/learning/v1/notes/{noteId}")).StatusCode);
        Assert.Empty((await Json(await Student(other).GetAsync("/api/learning/v1/notes"), HttpStatusCode.OK)).EnumerateArray());
        await Json(await student.PutAsJsonAsync($"/api/learning/v1/notes/{noteId}", new { text = "Payda eşitle, sonra topla", atSeconds = 50 }), HttpStatusCode.OK);
        var notes = await Json(await student.GetAsync($"/api/learning/v1/notes?itemId={video}"), HttpStatusCode.OK);
        Assert.Equal(50, Assert.Single(notes.EnumerateArray()).GetProperty("atSeconds").GetInt32());
        Assert.Equal(HttpStatusCode.NoContent, (await student.DeleteAsync($"/api/learning/v1/notes/{noteId}")).StatusCode);

        Assert.Equal(HttpStatusCode.NoContent, (await student.PutAsJsonAsync($"/api/learning/v1/items/{video}/rating", new { stars = 4 })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await student.PutAsJsonAsync($"/api/learning/v1/items/{video}/rating", new { stars = 5 })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await student.PutAsJsonAsync($"/api/learning/v1/items/{video}/rating", new { stars = 6 })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await student.DeleteAsync($"/api/learning/v1/favorites/{favorite.GetProperty("id").GetGuid()}")).StatusCode);
    }

    // 11.12.2026: the sign-up's "Ne için çalışıyorsun?" step and Profilim keep the student's goal.
    [Fact]
    public async Task A_student_chooses_and_changes_what_they_study_for()
    {
        var studentId = Guid.NewGuid();
        _access.Scopes[studentId] = LearningAccessScope.FromEntitlements(["learning.lgs"]);
        var student = Student(studentId);
        Assert.Equal(JsonValueKind.Null, (await Json(await student.GetAsync("/api/learning/v1/goal"), HttpStatusCode.OK)).GetProperty("stage").ValueKind);
        Assert.Equal(HttpStatusCode.BadRequest, (await student.PutAsJsonAsync("/api/learning/v1/goal", new { stage = "uzay" })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await student.PutAsJsonAsync("/api/learning/v1/goal", new { stage = "LGS" })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await student.PutAsJsonAsync("/api/learning/v1/goal", new { stage = "yks" })).StatusCode);
        Assert.Equal("yks", (await Json(await student.GetAsync("/api/learning/v1/goal"), HttpStatusCode.OK)).GetProperty("stage").GetString());
        var other = Guid.NewGuid();
        _access.Scopes[other] = LearningAccessScope.FromEntitlements(["learning.lgs"]);
        Assert.Equal(JsonValueKind.Null, (await Json(await Student(other).GetAsync("/api/learning/v1/goal"), HttpStatusCode.OK)).GetProperty("stage").ValueKind);
    }

    // ADR-004 L1.9: "Verilerimi indir" shows what is kept; the account-erasure chain deletes it and may run again.
    [Fact]
    public async Task A_students_data_is_exported_and_erased_with_the_account()
    {
        var (video, test) = await PublishedFractionsAsync();
        var studentId = Guid.NewGuid();
        _access.Scopes[studentId] = LearningAccessScope.FromEntitlements(["learning.lgs"]);
        var student = Student(studentId);
        await Json(await student.PostAsJsonAsync($"/api/learning/v1/items/{video}/study", new { positionSeconds = 10, secondsSpent = 30, completed = false }), HttpStatusCode.OK);
        await Json(await student.PostAsJsonAsync("/api/learning/v1/notes", new { itemId = video, text = "Kişisel not" }), HttpStatusCode.OK);
        var session = await Json(await student.PostAsync($"/api/learning/v1/items/{test}/tests", null), HttpStatusCode.OK);
        await student.PutAsJsonAsync($"/api/learning/v1/tests/{session.GetProperty("id").GetGuid()}/answers/1", new { response = new { parts = new { a = "c0" } } });
        var other = Guid.NewGuid();
        _access.Scopes[other] = LearningAccessScope.FromEntitlements(["learning.lgs"]);
        await Json(await Student(other).PostAsJsonAsync("/api/learning/v1/notes", new { itemId = video, text = "Başkasının notu" }), HttpStatusCode.OK);

        var export = await Json(await student.GetAsync("/api/learning/v1/me/export"), HttpStatusCode.OK);
        Assert.Equal("Kişisel not", Assert.Single(export.GetProperty("notes").EnumerateArray()).GetProperty("text").GetString());
        Assert.Single(export.GetProperty("tests").EnumerateArray());
        Assert.DoesNotContain("Başkasının notu", export.GetRawText());

        await using var scope = _factory.Services.CreateAsyncScope();
        var privacy = scope.ServiceProvider.GetRequiredService<LearningPrivacy>();
        var counts = await privacy.CountAsync(studentId, CancellationToken.None);
        Assert.Equal((1, 1, 1, 1), (counts["StudyRecords"], counts["Notes"], counts["TestSessions"], counts["TopicProgress"]));
        Assert.True(await privacy.EraseAsync(studentId, CancellationToken.None) >= 5);
        Assert.All(await privacy.CountAsync(studentId, CancellationToken.None), pair => Assert.Equal(0, pair.Value));
        Assert.Equal(0, await privacy.EraseAsync(studentId, CancellationToken.None));
        Assert.Equal(1, (await privacy.CountAsync(other, CancellationToken.None))["Notes"]);
    }

    private HttpClient Teacher(Guid id) => Client(id, new Claim(ClaimTypes.Role, "Teacher"), new Claim("permission", LearningProduct.TeachPermission),
        new Claim("platform_product", "coaching"));

    // ADR-004 L2.1–L2.2: a teacher's class, an assignment of topic items, the student's work and the teacher's follow-up.
    [Fact]
    public async Task A_teacher_assigns_topic_items_to_a_class_and_follows_the_students_work()
    {
        var (video, test) = await PublishedFractionsAsync();
        var teacherId = Guid.NewGuid();
        var teacher = Teacher(teacherId);
        var created = await Json(await teacher.PostAsJsonAsync("/api/learning/v1/teacher/classes", new { name = "8-A Matematik" }), HttpStatusCode.OK);
        var classId = created.GetProperty("id").GetGuid();
        var code = created.GetProperty("code").GetString()!;
        Assert.Equal(8, code.Length);

        // The student holds no package of their own: the assignment opens its items.
        var studentId = Guid.NewGuid();
        var student = Client(studentId, new Claim(ClaimTypes.Role, "Student"), new Claim("platform_product", "learning"), new Claim("given_name", "Ece"),
            new Claim("family_name", "Kaya"));
        Assert.Equal(HttpStatusCode.NotFound, (await student.GetAsync($"/api/learning/v1/items/{video}")).StatusCode);
        Assert.Contains("Learning.ClassCode", await (await student.PostAsJsonAsync("/api/learning/v1/classes/join", new { code = "YANLIS99" })).Content.ReadAsStringAsync());
        await Json(await student.PostAsJsonAsync("/api/learning/v1/classes/join", new { code = code.ToLowerInvariant()[..4] + "-" + code[4..] }), HttpStatusCode.OK);
        var members = await Json(await teacher.GetAsync($"/api/learning/v1/teacher/classes/{classId}/members"), HttpStatusCode.OK);
        Assert.Equal("Ece Kaya", Assert.Single(members.EnumerateArray()).GetProperty("displayName").GetString());

        var lessons = await Json(await teacher.GetAsync("/api/learning/v1/teacher/lessons"), HttpStatusCode.OK);
        Assert.Equal(FakeCurriculum.Lgs, Assert.Single(lessons.EnumerateArray()).GetProperty("id").GetGuid());
        var lesson = await Json(await teacher.GetAsync($"/api/learning/v1/teacher/lessons/{FakeCurriculum.Lgs}"), HttpStatusCode.OK);
        Assert.Equal(2, Assert.Single(lesson.GetProperty("topics").EnumerateArray()).GetProperty("items").GetArrayLength());

        var assignment = await Json(await teacher.PostAsJsonAsync("/api/learning/v1/teacher/assignments", new
        {
            classId, title = "Kesirler ödevi", instructions = "Videoyu izle, testi çöz.", availableFrom = (DateTime?)null,
            dueAt = DateTime.UtcNow.AddDays(7), allowLate = false, packageItemIds = new[] { video, test }, studentIds = (Guid[]?)null
        }), HttpStatusCode.OK);
        var assignmentId = assignment.GetProperty("id").GetGuid();
        Assert.Empty((await Json(await student.GetAsync("/api/learning/v1/assignments"), HttpStatusCode.OK)).EnumerateArray());
        // The teacher's list is paged and narrowed by class, status and a part of the title.
        async Task<int> Listed(string query) => (await Json(await teacher.GetAsync("/api/learning/v1/teacher/assignments?" + query), HttpStatusCode.OK)).GetProperty("total").GetInt32();
        Assert.Equal((1, 1, 0, 1, 0), (await Listed($"classId={classId}"), await Listed("status=Draft"), await Listed("status=Published"), await Listed("search=KESİR"),
            await Listed("search=olmayan")));
        var firstPage = await Json(await teacher.GetAsync("/api/learning/v1/teacher/assignments?pageSize=1"), HttpStatusCode.OK);
        Assert.Equal((assignmentId, 1, 1), (firstPage.GetProperty("items")[0].GetProperty("id").GetGuid(), firstPage.GetProperty("page").GetInt32(), firstPage.GetProperty("pageSize").GetInt32()));
        await Json(await teacher.PostAsync($"/api/learning/v1/teacher/assignments/{assignmentId}/publish", null), HttpStatusCode.OK);
        Assert.Contains("Learning.AssignmentPublished", await (await teacher.PutAsJsonAsync($"/api/learning/v1/teacher/assignments/{assignmentId}", new
        {
            classId, title = "Değişti", dueAt = DateTime.UtcNow.AddDays(7), allowLate = false, packageItemIds = new[] { video }
        })).Content.ReadAsStringAsync());

        // ADR-004 L2.4: due within a day → one reminder, sent once (the assignment above is due in seven days).
        await using (var scope = _factory.Services.CreateAsyncScope())
            Assert.Equal(0, await scope.ServiceProvider.GetRequiredService<AssignmentService>().RemindAsync(CancellationToken.None));

        var mine = Assert.Single((await Json(await student.GetAsync("/api/learning/v1/assignments"), HttpStatusCode.OK)).EnumerateArray());
        Assert.Equal(("Kesirler ödevi", "8-A Matematik", 2, 0), (mine.GetProperty("title").GetString(), mine.GetProperty("className").GetString(),
            mine.GetProperty("items").GetInt32(), mine.GetProperty("itemsDone").GetInt32()));
        var detail = await Json(await student.GetAsync($"/api/learning/v1/assignments/{assignmentId}"), HttpStatusCode.OK);
        var items = detail.GetProperty("items").EnumerateArray().ToArray();
        await Json(await student.GetAsync($"/api/learning/v1/items/{video}"), HttpStatusCode.OK);
        await Json(await student.PostAsJsonAsync($"/api/learning/v1/items/{video}/study", new { positionSeconds = (int?)null, secondsSpent = 60, completed = true }), HttpStatusCode.OK);
        var session = await Json(await student.PostAsync($"/api/learning/v1/assignments/{assignmentId}/items/{items[1].GetProperty("id").GetGuid()}/tests", null), HttpStatusCode.OK);
        await student.PutAsJsonAsync($"/api/learning/v1/tests/{session.GetProperty("id").GetGuid()}/answers/1", new { response = new { parts = new { a = "c0" } } });

        var submitted = await Json(await student.PostAsync($"/api/learning/v1/assignments/{assignmentId}/submit", null), HttpStatusCode.OK);
        Assert.Equal(("Graded", 100.0, 2, false), (submitted.GetProperty("status").GetString(), submitted.GetProperty("percent").GetDouble(),
            submitted.GetProperty("itemsDone").GetInt32(), submitted.GetProperty("late").GetBoolean()));
        Assert.Contains("Learning.AssignmentSubmitted", await (await student.PostAsync($"/api/learning/v1/assignments/{assignmentId}/submit", null)).Content.ReadAsStringAsync());

        var report = await Json(await teacher.GetAsync($"/api/learning/v1/teacher/assignments/{assignmentId}/report"), HttpStatusCode.OK);
        var row = Assert.Single(report.GetProperty("students").EnumerateArray());
        Assert.Equal(("Ece Kaya", "Graded", 100.0, 2), (row.GetProperty("displayName").GetString(), row.GetProperty("status").GetString(),
            row.GetProperty("percent").GetDouble(), row.GetProperty("itemsDone").GetInt32()));
        var work = await Json(await teacher.GetAsync($"/api/learning/v1/teacher/assignments/{assignmentId}/students/{studentId}"), HttpStatusCode.OK);
        Assert.Single(work.GetProperty("answers").EnumerateArray());

        var soon = await Json(await teacher.PostAsJsonAsync("/api/learning/v1/teacher/assignments", new
        {
            classId, title = "Yarına kadar", dueAt = DateTime.UtcNow.AddHours(12), allowLate = true, packageItemIds = new[] { video }
        }), HttpStatusCode.OK);
        await Json(await teacher.PostAsync($"/api/learning/v1/teacher/assignments/{soon.GetProperty("id").GetGuid()}/publish", null), HttpStatusCode.OK);
        await using (var scope = _factory.Services.CreateAsyncScope())
        {
            var reminders = scope.ServiceProvider.GetRequiredService<AssignmentService>();
            Assert.Equal(1, await reminders.RemindAsync(CancellationToken.None));
            Assert.Equal(0, await reminders.RemindAsync(CancellationToken.None));
        }

        // Another teacher sees nothing of it; a student outside the class does not get the items.
        var other = Teacher(Guid.NewGuid());
        Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync($"/api/learning/v1/teacher/assignments/{assignmentId}/report")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync($"/api/learning/v1/teacher/classes/{classId}/members")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Student(Guid.NewGuid()).GetAsync($"/api/learning/v1/items/{video}")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await student.GetAsync("/api/learning/v1/teacher/classes")).StatusCode);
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

    // ADR-004 L3.3: with billing on, an assignment opens its items only to students who hold a seat of the teacher's package.
    [Fact]
    public async Task A_teacher_gives_seats_and_an_assignment_opens_only_to_seated_students()
    {
        var (video, test) = await PublishedFractionsAsync();
        var teacherId = Guid.NewGuid();
        var teacher = Teacher(teacherId);
        var created = await Json(await teacher.PostAsJsonAsync("/api/learning/v1/teacher/classes", new { name = "8-B" }), HttpStatusCode.OK);
        var classId = created.GetProperty("id").GetGuid();
        var (seated, other) = (Guid.NewGuid(), Guid.NewGuid());
        foreach (var id in new[] { seated, other })
            await Json(await Student(id).PostAsJsonAsync("/api/learning/v1/classes/join", new { code = created.GetProperty("code").GetString() }), HttpStatusCode.OK);
        var assignment = await Json(await teacher.PostAsJsonAsync("/api/learning/v1/teacher/assignments", new
        {
            classId, title = "Koltuklu ödev", dueAt = DateTime.UtcNow.AddDays(7), allowLate = false, packageItemIds = new[] { video, test }
        }), HttpStatusCode.OK);
        await Json(await teacher.PostAsync($"/api/learning/v1/teacher/assignments/{assignment.GetProperty("id").GetGuid()}/publish", null), HttpStatusCode.OK);

        _seats.Enabled = true;
        try
        {
            var none = await Json(await teacher.GetAsync("/api/learning/v1/teacher/seats"), HttpStatusCode.OK);
            Assert.True(none.GetProperty("required").GetBoolean());
            Assert.Equal(2, none.GetProperty("students").GetArrayLength());
            Assert.Equal("NoPool", (await Json(await teacher.PostAsync($"/api/learning/v1/teacher/seats/{seated}", null), HttpStatusCode.OK)).GetProperty("code").GetString());
            Assert.Equal(HttpStatusCode.NotFound, (await Student(seated).GetAsync($"/api/learning/v1/items/{video}")).StatusCode);

            _seats.Owners[teacherId] = 1;
            Assert.Equal("NotMember", (await Json(await teacher.PostAsync($"/api/learning/v1/teacher/seats/{Guid.NewGuid()}", null), HttpStatusCode.OK)).GetProperty("code").GetString());
            var given = await Json(await teacher.PostAsync($"/api/learning/v1/teacher/classes/{classId}/seats", null), HttpStatusCode.OK);
            Assert.Equal((1, 1), (given.GetProperty("given").GetInt32(), given.GetProperty("refused").GetInt32()));
            var holder = _seats.Held[teacherId].Single();
            var without = holder == seated ? other : seated;
            Assert.Equal(HttpStatusCode.OK, (await Student(holder).GetAsync($"/api/learning/v1/items/{video}")).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await Student(without).GetAsync($"/api/learning/v1/items/{video}")).StatusCode);

            // ADR-004 L4.1: the library of a teacher with a package stays open; one without a package closes.
            var lapsed = Guid.NewGuid();
            FakeContent.Closed[teacherId] = true;
            FakeContent.Closed[lapsed] = false;
            await using (var scope = _factory.Services.CreateAsyncScope())
                Assert.True(await scope.ServiceProvider.GetRequiredService<TeacherLibrarySync>().RunAsync(CancellationToken.None) >= 2);
            Assert.False(FakeContent.Closed[teacherId]);
            Assert.True(FakeContent.Closed[lapsed]);
            FakeContent.Closed.TryRemove(teacherId, out _);
            FakeContent.Closed.TryRemove(lapsed, out _);

            var back = await Json(await teacher.DeleteAsync($"/api/learning/v1/teacher/seats/{holder}"), HttpStatusCode.OK);
            Assert.Equal("Released", back.GetProperty("code").GetString());
            Assert.Equal(HttpStatusCode.NotFound, (await Student(holder).GetAsync($"/api/learning/v1/items/{video}")).StatusCode);

            // 11.12.2026: the admin's "abonelik iste / öğretmen ve kurumlar paket alsın" switch off on the Abonelik page: no seats, every assignment opens.
            _seats.Required = false;
            var free = Teacher(Guid.NewGuid());
            var open = await Json(await free.GetAsync("/api/learning/v1/teacher/seats"), HttpStatusCode.OK);
            Assert.False(open.GetProperty("required").GetBoolean());
            var freeClass = await Json(await free.PostAsJsonAsync("/api/learning/v1/teacher/classes", new { name = "8-C" }), HttpStatusCode.OK);
            var pupil = Guid.NewGuid();
            await Json(await Student(pupil).PostAsJsonAsync("/api/learning/v1/classes/join", new { code = freeClass.GetProperty("code").GetString() }), HttpStatusCode.OK);
            var freeAssignment = await Json(await free.PostAsJsonAsync("/api/learning/v1/teacher/assignments", new
            {
                classId = freeClass.GetProperty("id").GetGuid(), title = "Koltuksuz ödev", dueAt = DateTime.UtcNow.AddDays(7), allowLate = false,
                packageItemIds = new[] { video, test }
            }), HttpStatusCode.OK);
            await Json(await free.PostAsync($"/api/learning/v1/teacher/assignments/{freeAssignment.GetProperty("id").GetGuid()}/publish", null), HttpStatusCode.OK);
            Assert.Equal(HttpStatusCode.OK, (await Student(pupil).GetAsync($"/api/learning/v1/items/{video}")).StatusCode);
        }
        finally { _seats.Enabled = false; _seats.Required = true; }
    }

    // ADR-004 L4.3: "Öğretmeninden" for the students of the teacher's classes; "Bildir" and the editors' queue.
    [Fact]
    public async Task A_student_sees_their_teachers_items_on_the_topic_and_reports_a_mistake()
    {
        var teacherId = Guid.NewGuid();
        FakeContent.Writers[teacherId] = true;
        var created = await Json(await Teacher(teacherId).PostAsJsonAsync("/api/learning/v1/teacher/classes", new { name = "7-C Fen" }), HttpStatusCode.OK);
        var (member, stranger) = (Guid.NewGuid(), Guid.NewGuid());
        await Json(await Client(member, new Claim(ClaimTypes.Role, "Student"), new Claim("platform_product", "learning"), new Claim("given_name", "Deniz"),
            new Claim("family_name", "Acar")).PostAsJsonAsync("/api/learning/v1/classes/join", new { code = created.GetProperty("code").GetString() }), HttpStatusCode.OK);

        var listed = await Json(await Student(member).GetAsync($"/api/learning/v1/topics/{FakeCurriculum.Fractions}/teacher-items"), HttpStatusCode.OK);
        Assert.Equal(3, listed.GetArrayLength());
        var item = listed.EnumerateArray().Single(row => row.GetProperty("type").GetString() == "Lesson");
        Assert.Equal(("Öğretmenin notu", "7-C Fen"), (item.GetProperty("title").GetString(), item.GetProperty("className").GetString()));
        // A teacher's question is checked on the content service; a lesson page has nothing to check; a stranger gets nothing.
        var checkPath = $"/api/learning/v1/topics/{FakeCurriculum.Fractions}/teacher-items/{FakeContent.TeacherQuestion}/check";
        var right = await Json(await Student(member).PostAsJsonAsync(checkPath, new { response = new { parts = new { a = "c0" } } }), HttpStatusCode.OK);
        Assert.True(right.GetProperty("correct").GetBoolean());
        Assert.False((await Json(await Student(member).PostAsJsonAsync(checkPath, new { response = new { parts = new { a = "c1" } } }), HttpStatusCode.OK)).GetProperty("correct").GetBoolean());
        Assert.Equal(HttpStatusCode.NotFound, (await Student(stranger).PostAsJsonAsync(checkPath, new { response = new { parts = new { a = "c0" } } })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Student(member).PostAsJsonAsync(
            $"/api/learning/v1/topics/{FakeCurriculum.Fractions}/teacher-items/{FakeContent.TeacherNote}/check", new { response = new { parts = new { a = "c0" } } })).StatusCode);
        Assert.Empty((await Json(await Student(stranger).GetAsync($"/api/learning/v1/topics/{FakeCurriculum.Fractions}/teacher-items"), HttpStatusCode.OK)).EnumerateArray());
        Assert.Equal(HttpStatusCode.OK, (await Student(member).GetAsync($"/api/learning/v1/topics/{FakeCurriculum.Fractions}/teacher-items/{FakeContent.TeacherNote}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Student(stranger).GetAsync($"/api/learning/v1/topics/{FakeCurriculum.Fractions}/teacher-items/{FakeContent.TeacherNote}")).StatusCode);

        // The answers are kept for the teacher: the latest one, the number of tries and whether the first try was right.
        var essayPath = $"/api/learning/v1/topics/{FakeCurriculum.Fractions}/teacher-items/{FakeContent.TeacherEssay}";
        var sent = await Json(await Student(member).PostAsJsonAsync(essayPath + "/check", new { response = new { parts = new { a = "Kesir bir bütünün parçasıdır." } } }), HttpStatusCode.OK);
        Assert.True(sent.GetProperty("needsManual").GetBoolean());
        var mine = (await Json(await Student(member).GetAsync(essayPath), HttpStatusCode.OK)).GetProperty("answer");
        Assert.Equal("Kesir bir bütünün parçasıdır.", mine.GetProperty("response").GetProperty("parts").GetProperty("a").GetString());
        Assert.Equal(JsonValueKind.Null, mine.GetProperty("gradedAt").ValueKind);

        Assert.Equal(HttpStatusCode.Forbidden, (await Student(member).GetAsync("/api/learning/v1/teacher/item-answers")).StatusCode);
        Assert.Equal(0, (await Json(await Teacher(Guid.NewGuid()).GetAsync("/api/learning/v1/teacher/item-answers"), HttpStatusCode.OK)).GetProperty("total").GetInt32());
        var answers = await Json(await Teacher(teacherId).GetAsync("/api/learning/v1/teacher/item-answers"), HttpStatusCode.OK);
        Assert.Equal((2, 1, 20), (answers.GetProperty("total").GetInt32(), answers.GetProperty("page").GetInt32(), answers.GetProperty("pageSize").GetInt32()));
        var solved = answers.GetProperty("items").EnumerateArray().Single(row => row.GetProperty("contentId").GetGuid() == FakeContent.TeacherQuestion);
        Assert.Equal((2, true, false), (solved.GetProperty("attempts").GetInt32(), solved.GetProperty("firstCorrect").GetBoolean(), solved.GetProperty("correct").GetBoolean()));
        var waiting = Assert.Single((await Json(await Teacher(teacherId).GetAsync("/api/learning/v1/teacher/item-answers?status=pending"), HttpStatusCode.OK)).GetProperty("items").EnumerateArray());
        // Pages, the other filters and the summary by question.
        async Task<int> Count(string query) => (await Json(await Teacher(teacherId).GetAsync("/api/learning/v1/teacher/item-answers?" + query), HttpStatusCode.OK)).GetProperty("total").GetInt32();
        Assert.Equal((1, 0, 0, 1), (await Count("status=wrong"), await Count("status=correct"), await Count("status=graded"), await Count($"contentId={FakeContent.TeacherEssay}")));
        Assert.Contains("Learning.AnswerStatus", await (await Teacher(teacherId).GetAsync("/api/learning/v1/teacher/item-answers?status=nope")).Content.ReadAsStringAsync());
        var second = await Json(await Teacher(teacherId).GetAsync("/api/learning/v1/teacher/item-answers?pageSize=1&page=2"), HttpStatusCode.OK);
        Assert.Equal((1, 2, 2), (second.GetProperty("items").GetArrayLength(), second.GetProperty("total").GetInt32(), second.GetProperty("page").GetInt32()));
        Assert.Equal("Deniz Acar", waiting.GetProperty("studentName").GetString());
        Assert.Equal((2, 2, 0, 0), (await Count("search=DEN"), await Count("search=acar"), await Count("search=Zeynep"), await Count("search=%25")));
        var summary = await Json(await Teacher(teacherId).GetAsync("/api/learning/v1/teacher/item-answers/summary"), HttpStatusCode.OK);
        var essayRow = summary.EnumerateArray().Single(row => row.GetProperty("contentId").GetGuid() == FakeContent.TeacherEssay);
        Assert.Equal((2, true, 1, 1), (summary.GetArrayLength(), essayRow.GetProperty("manual").GetBoolean(), essayRow.GetProperty("answered").GetInt32(), essayRow.GetProperty("waiting").GetInt32()));
        var solvedRow = summary.EnumerateArray().Single(row => row.GetProperty("contentId").GetGuid() == FakeContent.TeacherQuestion);
        Assert.Equal((1, 0), (solvedRow.GetProperty("firstCorrect").GetInt32(), solvedRow.GetProperty("correct").GetInt32()));
        Assert.Equal(("Açıkla", "Kesir bir bütünün parçasıdır."), (waiting.GetProperty("title").GetString(), waiting.GetProperty("text").GetString()));

        // The teacher grades the open-ended answer; an auto-scored one is not graded by hand, another teacher's answer is not found.
        var gradePath = $"/api/learning/v1/teacher/item-answers/{waiting.GetProperty("id").GetGuid()}/grade";
        Assert.Equal(HttpStatusCode.NotFound, (await Teacher(Guid.NewGuid()).PostAsJsonAsync(gradePath, new { percent = 80 })).StatusCode);
        Assert.Contains("Learning.GradePercent", await (await Teacher(teacherId).PostAsJsonAsync(gradePath, new { percent = 120 })).Content.ReadAsStringAsync());
        Assert.Contains("Learning.AnswerAutoScored", await (await Teacher(teacherId).PostAsJsonAsync(
            $"/api/learning/v1/teacher/item-answers/{solved.GetProperty("id").GetGuid()}/grade", new { percent = 80 })).Content.ReadAsStringAsync());
        var graded = await Json(await Teacher(teacherId).PostAsJsonAsync(gradePath, new { percent = 80, note = "İyi, bir örnek ekle." }), HttpStatusCode.OK);
        Assert.Equal(80, graded.GetProperty("gradePercent").GetInt32());
        Assert.Equal((0, 1), (await Count("status=pending"), await Count("status=graded")));
        mine = (await Json(await Student(member).GetAsync(essayPath), HttpStatusCode.OK)).GetProperty("answer");
        Assert.Equal((80, "İyi, bir örnek ekle."), (mine.GetProperty("gradePercent").GetInt32(), mine.GetProperty("gradeNote").GetString()));
        // The list narrows to one class; another teacher's class or an empty one gives nothing. A grade can be corrected.
        var classId = created.GetProperty("id").GetGuid();
        Assert.Equal(2, await Count($"classId={classId}"));
        var empty = await Json(await Teacher(teacherId).PostAsJsonAsync("/api/learning/v1/teacher/classes", new { name = "8-A Fen" }), HttpStatusCode.OK);
        Assert.Equal(0, await Count($"classId={empty.GetProperty("id").GetGuid()}"));
        Assert.Empty((await Json(await Teacher(teacherId).GetAsync($"/api/learning/v1/teacher/item-answers/summary?classId={empty.GetProperty("id").GetGuid()}"), HttpStatusCode.OK)).EnumerateArray());
        Assert.Equal(0, (await Json(await Teacher(Guid.NewGuid()).GetAsync($"/api/learning/v1/teacher/item-answers?classId={classId}"), HttpStatusCode.OK)).GetProperty("total").GetInt32());
        Assert.Equal(90, (await Json(await Teacher(teacherId).PostAsJsonAsync(gradePath, new { percent = 90 }), HttpStatusCode.OK)).GetProperty("gradePercent").GetInt32());
        // A graded answer is closed.
        Assert.Contains("Learning.AnswerGraded", await (await Student(member).PostAsJsonAsync(essayPath + "/check",
            new { response = new { parts = new { a = "Yeni cevap" } } })).Content.ReadAsStringAsync());

        Assert.Contains("Learning.ReportReason", await (await Student(member).PostAsJsonAsync("/api/learning/v1/reports",
            new { contentId = FakeContent.TeacherNote, versionNo = 1, reason = "Sebepsiz" })).Content.ReadAsStringAsync());
        var report = await Json(await Student(member).PostAsJsonAsync("/api/learning/v1/reports",
            new { contentId = FakeContent.TeacherNote, versionNo = 1, reason = "Hatalı bilgi", note = "Örnekte toplama yanlış." }), HttpStatusCode.OK);
        var again = await Json(await Student(member).PostAsJsonAsync("/api/learning/v1/reports",
            new { contentId = FakeContent.TeacherNote, versionNo = 1, reason = "Diğer" }), HttpStatusCode.OK);
        Assert.Equal(report.GetProperty("id").GetGuid(), again.GetProperty("id").GetGuid());

        Assert.Equal(HttpStatusCode.Forbidden, (await Student(member).GetAsync("/api/learning/v1/editor/reports")).StatusCode);
        var queue = await Json(await Editor().GetAsync("/api/learning/v1/editor/reports"), HttpStatusCode.OK);
        Assert.Contains(queue.GetProperty("items").EnumerateArray(), row => row.GetProperty("id").GetGuid() == report.GetProperty("id").GetGuid());
        // The queue narrows by reason and by a part of the note.
        async Task<int> Reports(string query) => (await Json(await Editor().GetAsync("/api/learning/v1/editor/reports?" + query), HttpStatusCode.OK)).GetProperty("total").GetInt32();
        var before = await Reports("reason=" + Uri.EscapeDataString("Hatalı bilgi") + "&search=TOPLAMA");
        Assert.True(before >= 1);
        Assert.Equal(0, await Reports("search=boyle-bir-not-yok"));
        var closed = await Json(await Editor().PostAsJsonAsync($"/api/learning/v1/editor/reports/{report.GetProperty("id").GetGuid()}/close",
            new { resolution = "Düzeltildi." }), HttpStatusCode.OK);
        Assert.Equal("Closed", closed.GetProperty("status").GetString());
        Assert.DoesNotContain((await Json(await Editor().GetAsync("/api/learning/v1/editor/reports?pageSize=100"), HttpStatusCode.OK)).GetProperty("items").EnumerateArray(),
            row => row.GetProperty("id").GetGuid() == report.GetProperty("id").GetGuid());
        Assert.Equal(before - 1, await Reports("reason=" + Uri.EscapeDataString("Hatalı bilgi") + "&search=TOPLAMA"));
        Assert.Contains((await Json(await Editor().GetAsync("/api/learning/v1/editor/reports?closed=true&pageSize=100"), HttpStatusCode.OK)).GetProperty("items").EnumerateArray(),
            row => row.GetProperty("id").GetGuid() == report.GetProperty("id").GetGuid());
    }

    // ADR-005 A4: "Çalışma yardımcısı": consent first, the same access as other study screens, the reply streamed piece by piece.
    [Fact]
    public async Task The_study_helper_needs_consent_and_access_and_streams_the_reply()
    {
        await PublishedFractionsAsync();
        var studentId = Guid.NewGuid();
        _access.Scopes[studentId] = LearningAccessScope.FromEntitlements(["learning.lgs"]);
        var student = Client(studentId, new Claim(ClaimTypes.Role, "Student"), new Claim("platform_product", "learning"), new Claim("given_name", "Defne"),
            new Claim("family_name", "Arslan"));
        var status = await Json(await student.GetAsync("/api/learning/v1/tutor"), HttpStatusCode.OK);
        Assert.Equal((true, false), (status.GetProperty("enabled").GetBoolean(), status.GetProperty("consented").GetBoolean()));
        Assert.Contains("Learning.TutorConsent", await (await student.PostAsJsonAsync("/api/learning/v1/tutor/conversations",
            new { topicId = FakeCurriculum.Fractions })).Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.BadRequest, (await student.PostAsJsonAsync("/api/learning/v1/tutor/consent", new { version = "eski" })).StatusCode);
        var version = status.GetProperty("consentVersion").GetString();
        Assert.True((await Json(await student.PostAsJsonAsync("/api/learning/v1/tutor/consent", new { version }), HttpStatusCode.OK)).GetProperty("consented").GetBoolean());

        var started = await Json(await student.PostAsJsonAsync("/api/learning/v1/tutor/conversations", new { topicId = FakeCurriculum.Fractions }), HttpStatusCode.OK);
        var conversation = started.GetProperty("conversationId").GetGuid();
        Assert.Equal(studentId, _chat.Subjects[conversation]);
        // A student without the lesson does not start one; another student cannot write in this one.
        var stranger = Guid.NewGuid();
        await student.PostAsJsonAsync("/api/learning/v1/tutor/consent", new { version });
        var other = Client(stranger, new Claim(ClaimTypes.Role, "Student"), new Claim("platform_product", "learning"));
        await other.PostAsJsonAsync("/api/learning/v1/tutor/consent", new { version });
        Assert.Equal(HttpStatusCode.NotFound, (await other.PostAsJsonAsync("/api/learning/v1/tutor/conversations", new { topicId = FakeCurriculum.Fractions })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await other.PostAsJsonAsync($"/api/learning/v1/tutor/conversations/{conversation}/messages", new { text = "Merhaba" })).StatusCode);

        var answer = await student.PostAsJsonAsync($"/api/learning/v1/tutor/conversations/{conversation}/messages", new { text = "Kesir nedir?" });
        Assert.Equal("text/event-stream", answer.Content.Headers.ContentType?.MediaType);
        var events = await answer.Content.ReadAsStringAsync();
        Assert.Contains("event: delta", events);
        Assert.Contains("event: done", events);
        Assert.Contains("Pay ve payda", events);
        Assert.Contains("Kesirlerle toplama", _chat.LastVariables!["topic"]);
        Assert.Contains("Defne", _chat.LastMask!);
        Assert.Contains("Arslan", _chat.LastMask!);

        var blocked = await (await student.PostAsJsonAsync($"/api/learning/v1/tutor/conversations/{conversation}/messages", new { text = "BLOCK" })).Content.ReadAsStringAsync();
        Assert.Contains("\"blocked\":true", blocked);
        var broken = await (await student.PostAsJsonAsync($"/api/learning/v1/tutor/conversations/{conversation}/messages", new { text = "BREAK" })).Content.ReadAsStringAsync();
        Assert.Contains("event: error", broken);
        Assert.Contains("Learning.TutorBroken", broken);
        var down = await student.PostAsJsonAsync($"/api/learning/v1/tutor/conversations/{conversation}/messages", new { text = "DOWN" });
        Assert.Equal(HttpStatusCode.ServiceUnavailable, down.StatusCode);
        Assert.Contains("Learning.TutorUnavailable", await down.Content.ReadAsStringAsync());

        Assert.False((await Json(await student.DeleteAsync("/api/learning/v1/tutor/consent"), HttpStatusCode.OK)).GetProperty("consented").GetBoolean());
        Assert.Equal(HttpStatusCode.Forbidden, (await student.PostAsJsonAsync($"/api/learning/v1/tutor/conversations/{conversation}/messages", new { text = "Tekrar" })).StatusCode);
    }

    private sealed class FakeChat : EduPlatform.Shared.Ai.IAiChat
    {
        public readonly System.Collections.Concurrent.ConcurrentDictionary<Guid, Guid> Subjects = new();
        public IReadOnlyDictionary<string, string>? LastVariables;
        public IReadOnlyList<string>? LastMask;

        public Task<Guid> StartAsync(string useKey, Guid subjectUserId, Guid? institutionId, CancellationToken cancellationToken)
        {
            Assert.Equal("learning.tutor", useKey);
            var id = Guid.NewGuid();
            Subjects[id] = subjectUserId;
            return Task.FromResult(id);
        }

        public Task<EduPlatform.Shared.Ai.AiChatReply> SayAsync(Guid conversationId, string text, IReadOnlyDictionary<string, string>? variables,
            IReadOnlyList<string>? maskTerms, CancellationToken cancellationToken, EduPlatform.Shared.Ai.AiRoute? route = null) =>
            SayStreamingAsync(conversationId, text, variables, maskTerms, _ => ValueTask.CompletedTask, cancellationToken, route);

        public async Task<EduPlatform.Shared.Ai.AiChatReply> SayStreamingAsync(Guid conversationId, string text, IReadOnlyDictionary<string, string>? variables,
            IReadOnlyList<string>? maskTerms, Func<string, ValueTask> onText, CancellationToken cancellationToken, EduPlatform.Shared.Ai.AiRoute? route = null)
        {
            LastVariables = variables; LastMask = maskTerms;
            switch (text)
            {
                case "BLOCK":
                    return new(conversationId, Guid.NewGuid(), "Bu konuda bir yetişkinle konuşmanı öneririm. ALO 183", true, ["kendine-zarar"], null, null, false);
                case "DOWN":
                    throw new EduPlatform.Shared.Ai.AiClientException("Ai.NoLocalModel", "Yerel model yok.", 503);
                case "BREAK":
                    await onText("Yarım ");
                    throw new EduPlatform.Shared.Ai.AiClientException("Ai.StreamBroken", "Kesildi.", 502);
            }
            await onText("Pay ve payda ");
            await onText("ile yazılır.");
            return new(conversationId, Guid.NewGuid(), "Pay ve payda ile yazılır.", false, [], "yerel", "Local", false);
        }

        public Task<EduPlatform.Shared.Ai.AiResponse> StreamAsync(string useKey, EduPlatform.Shared.Ai.AiRequest request, Func<string, ValueTask> onText,
            CancellationToken cancellationToken) => throw new NotSupportedException();
    }

    [Fact]
    public async Task A_parent_sees_the_childs_report_only_when_identity_allows()
    {
        var parentId = Guid.NewGuid();
        var childId = Guid.NewGuid();
        var parent = Client(parentId, new Claim(ClaimTypes.Role, "Parent"), new Claim("platform_product", "coaching"));
        Assert.Equal(HttpStatusCode.Forbidden, (await parent.GetAsync($"/api/learning/v1/parents/me/children/{childId}/overview")).StatusCode);
        _parents.Allowed.TryAdd((parentId, childId), true);
        var overview = await Json(await parent.GetAsync($"/api/learning/v1/parents/me/children/{childId}/overview"), HttpStatusCode.OK);
        Assert.Equal(0, overview.GetProperty("report").GetProperty("tests").GetInt32());
        Assert.Equal(0, overview.GetProperty("assignments").GetArrayLength());
        // A student is not a parent, even of themselves.
        Assert.Equal(HttpStatusCode.Forbidden, (await Student(childId).GetAsync($"/api/learning/v1/parents/me/children/{childId}/overview")).StatusCode);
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

    /// <summary>One pool per teacher with the given capacity; seats are held in memory.</summary>
    private sealed class FakeSeats : ILearningSeatPools
    {
        public bool Enabled { get; set; }
        public bool Required { get; set; } = true;
        public Task<bool> RequiredAsync(Guid teacherId, CancellationToken cancellationToken) => Task.FromResult(Enabled && Required);
        public readonly System.Collections.Concurrent.ConcurrentDictionary<Guid, int> Owners = new();
        public readonly System.Collections.Concurrent.ConcurrentDictionary<Guid, List<Guid>> Held = new();

        public Task<LearningSeatPool?> FindAsync(Guid teacherId, CancellationToken cancellationToken) =>
            Task.FromResult(Owners.TryGetValue(teacherId, out var capacity) ? Pool(teacherId, capacity) : null);

        public Task<LearningSeatAnswer> AssignAsync(LearningSeatPool pool, Guid studentId, Guid actorId, CancellationToken cancellationToken)
        {
            var held = Held.GetOrAdd(pool.OwnerUserId!.Value, _ => []);
            lock (held)
            {
                var code = held.Contains(studentId) ? "AlreadyAssigned" : held.Count >= pool.Capacity ? "PoolFull" : "Assigned";
                if (code == "Assigned") held.Add(studentId);
                return Task.FromResult(new LearningSeatAnswer(code != "PoolFull", code, Pool(pool.OwnerUserId!.Value, pool.Capacity)));
            }
        }

        public Task<LearningSeatAnswer> ReleaseAsync(LearningSeatPool pool, Guid studentId, Guid actorId, CancellationToken cancellationToken)
        {
            var held = Held.GetOrAdd(pool.OwnerUserId!.Value, _ => []);
            lock (held)
            {
                var done = held.Remove(studentId);
                return Task.FromResult(new LearningSeatAnswer(done, done ? "Released" : "NotAssigned", Pool(pool.OwnerUserId!.Value, pool.Capacity)));
            }
        }

        private LearningSeatPool Pool(Guid teacherId, int capacity)
        {
            var held = Held.GetOrAdd(teacherId, _ => []);
            lock (held)
                return new(teacherId, null, "Öğretmen paketin", "TEST maxöğren Öğretmen", DateTime.UtcNow.AddDays(300), capacity, held.Count, 0,
                    held.Select(id => new LearningSeat(id, false, true, null)).ToArray());
        }
    }

    private sealed class FakeParents : ILearningParentAccess
    {
        public readonly System.Collections.Concurrent.ConcurrentDictionary<(Guid, Guid), bool> Allowed = new();

        public Task<bool> CanReadAsync(Guid parentUserId, Guid studentUserId, CancellationToken cancellationToken) =>
            Task.FromResult(Allowed.ContainsKey((parentUserId, studentUserId)));
    }

    private sealed class FakeAccess : ILearningAccess
    {
        public readonly System.Collections.Concurrent.ConcurrentDictionary<Guid, LearningAccessScope> Scopes = new();

        public Task<LearningAccessScope> GetScopeAsync(Guid userId, CancellationToken cancellationToken) =>
            Task.FromResult(Scopes.TryGetValue(userId, out var scope) ? scope : LearningAccessScope.None);
    }

    private sealed class FakeCurriculum : ICurriculumTree
    {
        public Task<IReadOnlyList<CurriculumOutcomeName>> OutcomeNamesAsync(IReadOnlyCollection<Guid> outcomeIds, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<CurriculumOutcomeName>>(outcomeIds.Where(id => id == FakeContent.Outcome)
                .Select(id => new CurriculumOutcomeName(id, "M.8.1.1", "Kesirlerle toplama yapar.")).ToArray());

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
        public static readonly Guid TeacherNote = Guid.Parse("2e000000-0000-4000-8000-000000000009");
        /// <summary>ADR-004 L4.3: the teachers who wrote <see cref="TeacherNote"/> on the fractions topic.</summary>
        public static readonly System.Collections.Concurrent.ConcurrentDictionary<Guid, bool> Writers = new();
        public static readonly Guid TeacherQuestion = Guid.Parse("2e000000-0000-4000-8000-00000000000a");
        public static readonly Guid TeacherEssay = Guid.Parse("2e000000-0000-4000-8000-00000000000b");

        public static readonly Guid Outcome = Guid.Parse("4e000000-0000-4000-8000-000000000001");
        /// <summary>ADR-004 L4.1: teacher libraries and whether they are closed.</summary>
        public static readonly System.Collections.Concurrent.ConcurrentDictionary<Guid, bool> Closed = new();

        public Task<IReadOnlyList<ContentTeacherLibrary>> TeacherLibrariesAsync(CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<ContentTeacherLibrary>>(Closed.Select(row => new ContentTeacherLibrary(row.Key, row.Value ? DateTime.UtcNow : null)).ToArray());

        public Task SetTeacherLibraryOpenAsync(Guid ownerUserId, bool open, CancellationToken cancellationToken)
        {
            Closed[ownerUserId] = !open;
            return Task.CompletedTask;
        }

        public Task<IReadOnlyList<ContentOutcome>> OutcomesAsync(IReadOnlyCollection<Guid> contentIds, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<ContentOutcome>>(contentIds.Where(id => id == Question)
                .Select(id => new ContentOutcome(id, FakeCurriculum.Fractions, Outcome, 2)).ToArray());

        public Task<IReadOnlyList<ContentTeacherItem>> TeacherItemsAsync(Guid topicId, IReadOnlyCollection<Guid> teacherIds, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<ContentTeacherItem>>(topicId != FakeCurriculum.Fractions ? []
                : teacherIds.Where(Writers.ContainsKey).SelectMany(id => new[] { new ContentTeacherItem(TeacherNote, 1, "Lesson", "Öğretmenin notu", id, DateTime.UtcNow),
                    new ContentTeacherItem(TeacherQuestion, 1, "Question", "Öğretmenin sorusu", id, DateTime.UtcNow),
                    new ContentTeacherItem(TeacherEssay, 1, "Question", "Açıkla", id, DateTime.UtcNow) }).ToArray());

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

        public Task<ContentDelivery?> SolutionAsync(Guid contentId, int versionNo, CancellationToken cancellationToken) =>
            Task.FromResult<ContentDelivery?>(contentId == Question
                ? new(contentId, versionNo, "Question", "Kesir sorusu", JsonDocument.Parse("""{"correct":"c0"}""").RootElement.Clone())
                : null);

        public Task<ContentScore?> ScoreAsync(Guid contentId, int versionNo, JsonElement response, long? durationMs, bool record,
            CancellationToken cancellationToken)
        {
            if (contentId == TeacherEssay)
                return Task.FromResult<ContentScore?>(new(contentId, versionNo, 0, 1, true, [new("a", 0, 1, null, true)]));
            var right = response.GetProperty("parts").GetProperty("a").GetString() == "c0";
            return Task.FromResult<ContentScore?>(new(contentId, versionNo, right ? 1 : 0, 1, false, [new("a", right ? 1 : 0, 1, right, false)]));
        }

        public Task<ContentMedia?> MediaAsync(Guid contentId, int versionNo, CancellationToken cancellationToken) =>
            Task.FromResult<ContentMedia?>(new(contentId, versionNo,
                [new(Guid.Parse("3e000000-0000-4000-8000-000000000001"), "hls", "https://sandbox.example.invalid/api/content/media/t/hls/master.m3u8",
                    "application/vnd.apple.mpegurl", DateTime.UtcNow.AddHours(2))]));
    }
}
