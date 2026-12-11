using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using Content.Application;
using Content.Domain;
using Content.Infrastructure;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using Shared.IntegrationTests.Fixtures;

namespace Content.IntegrationTests;

/// <summary>The real service host on a real PostgreSQL: who may call what, and how errors come back.</summary>
public sealed class ContentApiTests : IAsyncLifetime
{
    private const string Secret = "content-tests-secret-0123456789-abcdefghijklmnopqrstuvwxyz";
    private const string Issuer = "eduplatform.identity";
    private const string Audience = "eduplatform.api";
    private readonly PostgresFixture _postgres = new();
    private readonly FakeCurriculum _curriculum = new();
    private readonly string _assetRoot = Path.Combine(Path.GetTempPath(), "content-assets-" + Guid.NewGuid().ToString("N"));
    private WebApplicationFactory<Program> _factory = null!;

    public async Task InitializeAsync()
    {
        await _postgres.InitializeAsync();
        await using (var db = new ContentDbContext(new DbContextOptionsBuilder<ContentDbContext>().UseContentDatabase(_postgres.ConnectionString).Options))
            await db.Database.MigrateAsync();
        _factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Testing");
            builder.UseSetting("CONTENT_CONNECTION_STRING", _postgres.ConnectionString);
            builder.UseSetting("JWT_SECRET", Secret);
            builder.UseSetting("JWT_ISSUER", Issuer);
            builder.UseSetting("JWT_AUDIENCE", Audience);
            builder.UseSetting("JWT_KEY_ID", "tests");
            builder.UseSetting("AllowedHosts", "*");
            builder.UseSetting("INTERNAL_SERVICE_API_KEY", "content-tests-internal-service-key-0123456789");
            builder.UseSetting("Content:Retention:Enabled", "false");
            builder.UseSetting("Content:Assets:RootPath", _assetRoot);
            builder.UseSetting("Content:Sandbox:SigningKey", "content-tests-sandbox-signing-key-0123456789");
            builder.UseSetting("Content:Sandbox:BaseUrl", "http://localhost/api/content/sandbox");
            builder.UseSetting("Content:Sandbox:H5PPlayerBase", "https://admin.example.invalid/vendor/h5p/");
            builder.ConfigureTestServices(services => services.AddSingleton<ICurriculumDirectory>(_curriculum));
        });
    }

    public async Task DisposeAsync()
    {
        await _factory.DisposeAsync();
        await _postgres.DisposeAsync();
    }

    private HttpClient Client(string? role, params string[] permissions)
    {
        var client = _factory.CreateClient();
        if (role is null) return client;
        var key = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(Secret)) { KeyId = "tests" };
        var token = new JwtSecurityToken(Issuer, Audience,
            [new Claim("sub", Guid.NewGuid().ToString()), new Claim("email", "yazar@example.invalid"), new Claim(ClaimTypes.Role, role),
                ..permissions.Select(permission => new Claim("permission", permission))],
            expires: DateTime.UtcNow.AddMinutes(5), signingCredentials: new SigningCredentials(key, SecurityAlgorithms.HmacSha256));
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", new JwtSecurityTokenHandler().WriteToken(token));
        return client;
    }

    [Fact]
    public async Task Health_is_open_and_the_content_section_belongs_to_the_system_admin()
    {
        var anonymous = Client(null);
        Assert.Equal(HttpStatusCode.OK, (await anonymous.GetAsync("/health/live")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await anonymous.GetAsync("/health/ready")).StatusCode);

        foreach (var path in new[] { "/api/content/v1/capabilities", "/api/content/v1/libraries" })
        {
            Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync(path)).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await Client("Teacher").GetAsync(path)).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await Client("SystemAdmin").GetAsync(path)).StatusCode);
        }
    }

    [Fact]
    public async Task Capabilities_list_the_content_types_and_statuses_with_their_names()
    {
        using var document = JsonDocument.Parse(await Client("SystemAdmin").GetStringAsync("/api/content/v1/capabilities"));
        var types = document.RootElement.GetProperty("contentTypes").EnumerateArray().ToArray();
        Assert.Equal(10, types.Length);
        Assert.Contains(types, type => type.GetProperty("code").GetString() == "Question" && type.GetProperty("name").GetString() == "Soru");
        var statuses = document.RootElement.GetProperty("statuses").EnumerateArray().Select(item => item.GetString()).ToArray();
        Assert.Equal(new string?[] { "Draft", "InReview", "Approved", "Published", "Retired" }, statuses);
    }

    [Fact]
    public async Task The_eduivme_platform_library_exists_from_the_first_migration()
    {
        using var document = JsonDocument.Parse(await Client("SystemAdmin").GetStringAsync("/api/content/v1/libraries"));
        var eduivme = Assert.Single(document.RootElement.EnumerateArray(), item => item.GetProperty("code").GetString() == "eduivme");
        Assert.Equal("Platform", eduivme.GetProperty("ownerType").GetString());
        Assert.True(eduivme.GetProperty("isActive").GetBoolean());
    }

    [Fact]
    public async Task The_admin_creates_a_platform_library_and_a_taken_or_broken_code_comes_back_as_a_400_with_its_code()
    {
        var admin = Client("SystemAdmin");

        var created = await admin.PostAsJsonAsync("/api/content/v1/libraries", new { code = "LGS-Matematik", name = "LGS Matematik" });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        using (var body = JsonDocument.Parse(await created.Content.ReadAsStringAsync()))
        {
            Assert.Equal("lgs-matematik", body.RootElement.GetProperty("code").GetString());
            Assert.Equal("Platform", body.RootElement.GetProperty("ownerType").GetString());
            Assert.Equal($"/api/content/v1/libraries/{body.RootElement.GetProperty("id").GetGuid()}", created.Headers.Location?.OriginalString);
        }

        var taken = await admin.PostAsJsonAsync("/api/content/v1/libraries", new { code = "lgs-matematik", name = "Başka" });
        Assert.Equal(HttpStatusCode.BadRequest, taken.StatusCode);
        Assert.Contains("Content.LibraryCodeTaken", await taken.Content.ReadAsStringAsync());

        var broken = await admin.PostAsJsonAsync("/api/content/v1/libraries", new { code = "lgs matematik", name = "Boşluklu" });
        Assert.Equal(HttpStatusCode.BadRequest, broken.StatusCode);
        Assert.Contains("Content.LibraryCodeInvalid", await broken.Content.ReadAsStringAsync());

        var list = await admin.GetStringAsync("/api/content/v1/libraries");
        Assert.Contains("\"code\":\"lgs-matematik\"", list);
    }

    // ADR-002 F1: content roles. Authors write and send, reviewers approve or send back (not their own work), publishers publish.
    [Fact]
    public async Task Authors_reviewers_and_publishers_each_do_their_part_and_an_author_cannot_approve_their_own_question()
    {
        const string author = "Permissions.Content.Author", review = "Permissions.Content.Review", publish = "Permissions.Content.Publish";
        var writer = Client("Staff", author, review);
        var reviewer = Client("Staff", review);
        var publisher = Client("Staff", publish);
        var onlyReview = Client("Staff", review);

        var me = await Json(await writer.GetAsync("/api/content/v1/me"), HttpStatusCode.OK);
        Assert.Equal((true, true, false, false), (me.GetProperty("canAuthor").GetBoolean(), me.GetProperty("canReview").GetBoolean(),
            me.GetProperty("canPublish").GetBoolean(), me.GetProperty("canManageLibraries").GetBoolean()));
        Assert.Equal(HttpStatusCode.Forbidden, (await writer.PostAsJsonAsync("/api/content/v1/libraries", new { code = "x-lib", name = "X" })).StatusCode);

        var request = new { libraryId = ContentSeed.EduivmeLibraryId, type = "Question", title = "Kesir", schemaVersion = 1, body = QuestionJson("3/4", "2/6"), classification = Placed() };
        Assert.Equal(HttpStatusCode.Forbidden, (await onlyReview.PostAsJsonAsync("/api/content/v1/items", request)).StatusCode);
        var created = await Json(await writer.PostAsJsonAsync("/api/content/v1/items", request), HttpStatusCode.Created);
        var id = created.GetProperty("id").GetGuid();
        var revision = created.GetProperty("revision").GetInt32();
        revision = (await Json(await writer.PutAsJsonAsync($"/api/content/v1/items/{id}/draft",
            new { revision, schemaVersion = 1, body = QuestionJson("3/4", "2/6", "1/8") }), HttpStatusCode.OK)).GetProperty("revision").GetInt32();
        Assert.Equal(HttpStatusCode.Forbidden, (await reviewer.PostAsJsonAsync($"/api/content/v1/items/{id}/actions/submit", new { revision })).StatusCode);
        revision = (await Json(await writer.PostAsJsonAsync($"/api/content/v1/items/{id}/actions/submit", new { revision }), HttpStatusCode.OK)).GetProperty("revision").GetInt32();

        var own = await writer.PostAsJsonAsync($"/api/content/v1/items/{id}/actions/approve", new { revision });
        Assert.Equal(HttpStatusCode.BadRequest, own.StatusCode);
        Assert.Contains("Content.SelfReview", await own.Content.ReadAsStringAsync());

        var noReason = await reviewer.PostAsJsonAsync($"/api/content/v1/items/{id}/actions/request-changes", new { revision });
        Assert.Equal(HttpStatusCode.BadRequest, noReason.StatusCode);
        var back = await Json(await reviewer.PostAsJsonAsync($"/api/content/v1/items/{id}/actions/request-changes",
            new { revision, note = "Çeldiriciler çok kolay." }), HttpStatusCode.OK);
        Assert.Equal("Çeldiriciler çok kolay.", back.GetProperty("working").GetProperty("version").GetProperty("reviewNote").GetString());
        revision = back.GetProperty("revision").GetInt32();
        revision = (await Json(await writer.PostAsJsonAsync($"/api/content/v1/items/{id}/actions/submit", new { revision }), HttpStatusCode.OK)).GetProperty("revision").GetInt32();
        var approved = await Json(await reviewer.PostAsJsonAsync($"/api/content/v1/items/{id}/actions/approve", new { revision }), HttpStatusCode.OK);
        Assert.Equal("Approved", approved.GetProperty("working").GetProperty("version").GetProperty("status").GetString());
        revision = approved.GetProperty("revision").GetInt32();

        Assert.Equal(HttpStatusCode.Forbidden, (await reviewer.PostAsJsonAsync($"/api/content/v1/items/{id}/actions/publish", new { revision })).StatusCode);
        var published = await Json(await publisher.PostAsJsonAsync($"/api/content/v1/items/{id}/actions/publish", new { revision }), HttpStatusCode.OK);
        Assert.Equal(1, published.GetProperty("publishedVersionNo").GetInt32());
    }

    // 11.12.2026: the system admin turns the four-eyes rule off and on in the panel; off, the author approves their own version.
    [Fact]
    public async Task The_system_admin_lets_authors_approve_their_own_versions_and_turns_it_back()
    {
        const string author = "Permissions.Content.Author", review = "Permissions.Content.Review";
        var admin = Client("SystemAdmin");
        var writer = Client("Staff", author, review);

        var start = await Json(await writer.GetAsync("/api/content/v1/settings"), HttpStatusCode.OK);
        Assert.False(start.GetProperty("allowSelfApproval").GetBoolean());
        Assert.False(start.GetProperty("forcedByServer").GetBoolean());
        Assert.Equal(HttpStatusCode.Forbidden, (await writer.PutAsJsonAsync("/api/content/v1/settings", new { allowSelfApproval = true })).StatusCode);

        var request = new { libraryId = ContentSeed.EduivmeLibraryId, type = "Question", title = "Kendi onayı", schemaVersion = 1, body = QuestionJson("3/4", "2/6"), classification = Placed() };
        var created = await Json(await writer.PostAsJsonAsync("/api/content/v1/items", request), HttpStatusCode.Created);
        var id = created.GetProperty("id").GetGuid();
        var revision = (await Json(await writer.PostAsJsonAsync($"/api/content/v1/items/{id}/actions/submit", new { revision = created.GetProperty("revision").GetInt32() }),
            HttpStatusCode.OK)).GetProperty("revision").GetInt32();
        Assert.Contains("Content.SelfReview", await (await writer.PostAsJsonAsync($"/api/content/v1/items/{id}/actions/approve", new { revision })).Content.ReadAsStringAsync());

        var on = await Json(await admin.PutAsJsonAsync("/api/content/v1/settings", new { allowSelfApproval = true }), HttpStatusCode.OK);
        Assert.True(on.GetProperty("allowSelfApproval").GetBoolean());
        Assert.True((await Json(await writer.GetAsync("/api/content/v1/me"), HttpStatusCode.OK)).GetProperty("allowSelfApproval").GetBoolean());
        var approved = await Json(await writer.PostAsJsonAsync($"/api/content/v1/items/{id}/actions/approve", new { revision }), HttpStatusCode.OK);
        Assert.Equal("Approved", approved.GetProperty("working").GetProperty("version").GetProperty("status").GetString());

        var off = await Json(await admin.PutAsJsonAsync("/api/content/v1/settings", new { allowSelfApproval = false }), HttpStatusCode.OK);
        Assert.False(off.GetProperty("allowSelfApproval").GetBoolean());
        var second = await Json(await writer.PostAsJsonAsync("/api/content/v1/items", request with { title = "Dört göz" }), HttpStatusCode.Created);
        var secondId = second.GetProperty("id").GetGuid();
        revision = (await Json(await writer.PostAsJsonAsync($"/api/content/v1/items/{secondId}/actions/submit", new { revision = second.GetProperty("revision").GetInt32() }),
            HttpStatusCode.OK)).GetProperty("revision").GetInt32();
        Assert.Equal(HttpStatusCode.BadRequest, (await writer.PostAsJsonAsync($"/api/content/v1/items/{secondId}/actions/approve", new { revision })).StatusCode);
    }

    // ADR-004 L4.1: a teacher's own library: written, published without review, kept out of the platform, offered to the editors.
    [Fact]
    public async Task A_teacher_publishes_in_their_own_library_without_review_and_offers_an_item_to_the_platform()
    {
        var teacher = Client("Teacher", "Permissions.Learning.Teach");
        var other = Client("Teacher", "Permissions.Learning.Teach");
        Assert.Equal(HttpStatusCode.Forbidden, (await Client("Teacher").GetAsync("/api/content/v1/teacher/library")).StatusCode);
        var library = await Json(await teacher.GetAsync("/api/content/v1/teacher/library"), HttpStatusCode.OK);
        var libraryId = library.GetProperty("library").GetProperty("id").GetGuid();
        var teacherId = library.GetProperty("library").GetProperty("ownerUserId").GetGuid();
        Assert.Equal("Teacher", library.GetProperty("library").GetProperty("ownerType").GetString());
        Assert.Equal(libraryId, (await Json(await teacher.GetAsync("/api/content/v1/teacher/library"), HttpStatusCode.OK)).GetProperty("library").GetProperty("id").GetGuid());

        // Pictures and PDFs go to the teacher's own library; anything else is refused; another teacher cannot open the file.
        var picture = await Json(await teacher.PostAsync("/api/content/v1/teacher/assets", Upload(Png(7), "sekil.png")), HttpStatusCode.Created);
        Assert.Equal(libraryId, picture.GetProperty("libraryId").GetGuid());
        Assert.Contains("Content.TeacherAssetType", await (await teacher.PostAsync("/api/content/v1/teacher/assets",
            Upload("not a picture"u8.ToArray(), "notlar.txt"))).Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.OK, (await teacher.GetAsync($"/api/content/v1/teacher/assets/{picture.GetProperty("id").GetGuid()}/file")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync($"/api/content/v1/teacher/assets/{picture.GetProperty("id").GetGuid()}/file")).StatusCode);
        Assert.True((await Json(await teacher.GetAsync("/api/content/v1/teacher/library"), HttpStatusCode.OK)).GetProperty("bytes").GetInt64() > 0);

        // The library the request names does not matter: the item goes to the teacher's own.
        var created = await Json(await teacher.PostAsJsonAsync("/api/content/v1/teacher/items", new
        {
            libraryId = ContentSeed.EduivmeLibraryId, type = "Question", title = "Öğretmenden kesir", schemaVersion = 1, body = QuestionJson("3/4", "2/6"), classification = Placed()
        }), HttpStatusCode.Created);
        var id = created.GetProperty("id").GetGuid();
        Assert.Equal(libraryId, created.GetProperty("libraryId").GetGuid());
        Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync($"/api/content/v1/teacher/items/{id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await other.PostAsJsonAsync($"/api/content/v1/teacher/items/{id}/actions/publish",
            new { revision = created.GetProperty("revision").GetInt32() })).StatusCode);
        Assert.Contains("Content.SuggestNeedsPublished", await (await teacher.PostAsJsonAsync($"/api/content/v1/teacher/items/{id}/actions/suggest",
            new { revision = created.GetProperty("revision").GetInt32() })).Content.ReadAsStringAsync());

        var published = await Json(await teacher.PostAsJsonAsync($"/api/content/v1/teacher/items/{id}/actions/publish",
            new { revision = created.GetProperty("revision").GetInt32() }), HttpStatusCode.OK);
        Assert.Equal(1, published.GetProperty("publishedVersionNo").GetInt32());

        // Not on the platform's topic list; on the teacher's for their students.
        var service = Client(null);
        service.DefaultRequestHeaders.Add("X-Internal-Service-Key", "content-tests-internal-service-key-0123456789");
        Assert.DoesNotContain((await Json(await service.GetAsync($"/internal/content/v1/topics/{FakeCurriculum.Topic}/items"), HttpStatusCode.OK))
            .EnumerateArray(), item => item.GetProperty("contentId").GetGuid() == id);
        var theirs = await Json(await service.PostAsJsonAsync("/internal/content/v1/teacher-items",
            new { topicId = FakeCurriculum.Topic, teacherIds = new[] { teacherId } }), HttpStatusCode.OK);
        Assert.Equal((id, teacherId), (Assert.Single(theirs.EnumerateArray()).GetProperty("contentId").GetGuid(), theirs[0].GetProperty("teacherId").GetGuid()));
        Assert.Equal(1, (await Json(await service.GetAsync($"/internal/content/v1/items/{id}/versions/1"), HttpStatusCode.OK)).GetProperty("versionNo").GetInt32());

        // İçeriklerim: a lesson page (no outcome) and an open-ended question are written and published the same way.
        var page = await Json(await teacher.PostAsJsonAsync("/api/content/v1/teacher/items", new
        {
            libraryId = Guid.Empty, type = "Lesson", title = "Kesir özeti", schemaVersion = 1,
            body = new { objectives = Doc("Kesirleri toplarsın."), blocks = new[] { new { id = "b1", type = "text", content = Doc("Paydalar eşitse paylar toplanır.") } } },
            classification = new { examCodes = new[] { "LGS" }, grade = 6, lessonId = FakeCurriculum.Lesson, unitId = FakeCurriculum.Unit, topicId = FakeCurriculum.Topic,
                outcomes = Array.Empty<object>(), keywords = Array.Empty<string>() }
        }), HttpStatusCode.Created);
        await Json(await teacher.PostAsJsonAsync($"/api/content/v1/teacher/items/{page.GetProperty("id").GetGuid()}/actions/publish",
            new { revision = page.GetProperty("revision").GetInt32() }), HttpStatusCode.OK);
        var essay = await Json(await teacher.PostAsJsonAsync("/api/content/v1/teacher/items", new
        {
            libraryId = Guid.Empty, type = "Question", title = "Açıkla", schemaVersion = 1, classification = Placed(),
            body = new { stem = Doc("Kesir nedir? Açıkla."), parts = new[] { new { id = "a", points = 1, interaction = new { type = "essay", maxWords = 80 } } } }
        }), HttpStatusCode.Created);
        await Json(await teacher.PostAsJsonAsync($"/api/content/v1/teacher/items/{essay.GetProperty("id").GetGuid()}/actions/publish",
            new { revision = essay.GetProperty("revision").GetInt32() }), HttpStatusCode.OK);

        var many = await Json(await teacher.PostAsJsonAsync("/api/content/v1/teacher/items", new
        {
            libraryId = Guid.Empty, type = "Question", title = "Hangileri asal?", schemaVersion = 1, classification = Placed(),
            body = new { stem = Doc("Hangileri asal?"), parts = new[] { new { id = "a", points = 1, interaction = new { type = "multiple", correct = new[] { "c0", "c2" },
                scoring = "allOrNothing", choices = new[] { new { id = "c0", content = Doc("2") }, new { id = "c1", content = Doc("4") }, new { id = "c2", content = Doc("5") } } } } } }
        }), HttpStatusCode.Created);
        await Json(await teacher.PostAsJsonAsync($"/api/content/v1/teacher/items/{many.GetProperty("id").GetGuid()}/actions/publish",
            new { revision = many.GetProperty("revision").GetInt32() }), HttpStatusCode.OK);

        // Editing a published question: a new draft, the new body, published as version 2; version 1 stays readable.
        var draft = await Json(await teacher.PostAsJsonAsync($"/api/content/v1/teacher/items/{id}/actions/new-draft",
            new { revision = published.GetProperty("revision").GetInt32() }), HttpStatusCode.OK);
        var edited = await Json(await teacher.PutAsJsonAsync($"/api/content/v1/teacher/items/{id}/draft",
            new { revision = draft.GetProperty("revision").GetInt32(), schemaVersion = 1, body = QuestionJson("3/4", "2/6", "1/8") }), HttpStatusCode.OK);
        edited = await Json(await teacher.PutAsJsonAsync($"/api/content/v1/teacher/items/{id}/details", new
        {
            revision = edited.GetProperty("revision").GetInt32(), title = "Öğretmenden kesir (düzeltildi)", sourceKind = edited.GetProperty("sourceKind").GetString(),
            sourceUrl = (string?)null, license = edited.GetProperty("license").GetString()
        }), HttpStatusCode.OK);
        published = await Json(await teacher.PostAsJsonAsync($"/api/content/v1/teacher/items/{id}/actions/publish",
            new { revision = edited.GetProperty("revision").GetInt32() }), HttpStatusCode.OK);
        Assert.Equal(2, published.GetProperty("publishedVersionNo").GetInt32());
        theirs = await Json(await service.PostAsJsonAsync("/internal/content/v1/teacher-items",
            new { topicId = FakeCurriculum.Topic, teacherIds = new[] { teacherId } }), HttpStatusCode.OK);
        Assert.Equal(4, theirs.GetArrayLength());
        Assert.Contains(theirs.EnumerateArray(), row => row.GetProperty("contentId").GetGuid() == id && row.GetProperty("versionNo").GetInt32() == 2);

        // A platform item is never published without review, even by its publisher.
        var platform = await Json(await Client("Staff", "Permissions.Content.Author").PostAsJsonAsync("/api/content/v1/items", new
        {
            libraryId = ContentSeed.EduivmeLibraryId, type = "Question", title = "Platform", schemaVersion = 1, body = QuestionJson("a", "b"), classification = Placed()
        }), HttpStatusCode.Created);
        Assert.Contains("Content.ReviewRequired", await (await Client("Staff", "Permissions.Content.Publish").PostAsJsonAsync(
            $"/api/content/v1/items/{platform.GetProperty("id").GetGuid()}/actions/publish-own", new { revision = platform.GetProperty("revision").GetInt32() })).Content.ReadAsStringAsync());

        await Json(await teacher.PostAsJsonAsync($"/api/content/v1/teacher/items/{id}/actions/suggest",
            new { revision = published.GetProperty("revision").GetInt32() }), HttpStatusCode.OK);
        var queue = await Json(await Client("Staff", "Permissions.Content.Review").GetAsync("/api/content/v1/suggestions"), HttpStatusCode.OK);
        Assert.Contains(queue.GetProperty("items").EnumerateArray(), row => row.GetProperty("id").GetGuid() == id);
        // The queue is paged and narrowed by owner, type and a part of the title or the library's name.
        var reviewer = Client("Staff", "Permissions.Content.Review");
        var narrowed = await Json(await reviewer.GetAsync("/api/content/v1/suggestions?ownerType=Teacher&type=Question&search=düzeltildi&pageSize=1"), HttpStatusCode.OK);
        Assert.Equal((id, 1, 1), (narrowed.GetProperty("items")[0].GetProperty("id").GetGuid(), narrowed.GetProperty("total").GetInt32(), narrowed.GetProperty("pageSize").GetInt32()));
        Assert.Equal(0, (await Json(await reviewer.GetAsync("/api/content/v1/suggestions?type=Lesson"), HttpStatusCode.OK)).GetProperty("total").GetInt32());
        Assert.Equal(0, (await Json(await reviewer.GetAsync("/api/content/v1/suggestions?search=100%25"), HttpStatusCode.OK)).GetProperty("total").GetInt32());

        // ADR-004 L4.1: the package ended: the library closes and its items leave the topic; bought again within 90 days, they are back.
        Assert.Contains((await Json(await service.GetAsync("/internal/content/v1/teacher-libraries"), HttpStatusCode.OK)).EnumerateArray(),
            row => row.GetProperty("ownerUserId").GetGuid() == teacherId);
        Assert.True((await Json(await service.PostAsync($"/internal/content/v1/teacher-libraries/{teacherId}/close", null), HttpStatusCode.OK)).GetProperty("changed").GetBoolean());
        Assert.False((await Json(await service.PostAsync($"/internal/content/v1/teacher-libraries/{teacherId}/close", null), HttpStatusCode.OK)).GetProperty("changed").GetBoolean());
        Assert.Empty((await Json(await service.PostAsJsonAsync("/internal/content/v1/teacher-items",
            new { topicId = FakeCurriculum.Topic, teacherIds = new[] { teacherId } }), HttpStatusCode.OK)).EnumerateArray());
        await Json(await service.PostAsync($"/internal/content/v1/teacher-libraries/{teacherId}/reopen", null), HttpStatusCode.OK);
        Assert.Equal(4, (await Json(await service.PostAsJsonAsync("/internal/content/v1/teacher-items",
            new { topicId = FakeCurriculum.Topic, teacherIds = new[] { teacherId } }), HttpStatusCode.OK)).GetArrayLength());

        // Closed again and 90 days on: the library and its items are erased.
        await Json(await service.PostAsync($"/internal/content/v1/teacher-libraries/{teacherId}/close", null), HttpStatusCode.OK);
        await using (var scope = _factory.Services.CreateAsyncScope())
        {
            var later = new LaterClock(TimeSpan.FromDays(ContentLibrary.RetentionDays + 1));
            var retention = new TeacherLibraryRetention(scope.ServiceProvider.GetRequiredService<ContentDbContext>(),
                scope.ServiceProvider.GetRequiredService<IAssetStorage>(), later,
                Microsoft.Extensions.Logging.Abstractions.NullLogger<TeacherLibraryRetention>.Instance);
            Assert.True(await retention.EraseExpiredAsync(CancellationToken.None) >= 1);
        }
        Assert.Equal(HttpStatusCode.NotFound, (await service.GetAsync($"/internal/content/v1/items/{id}/versions/1")).StatusCode);
    }

    private sealed class LaterClock(TimeSpan ahead) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => DateTimeOffset.UtcNow + ahead;
    }

    /// <summary>A 2×3 PNG (signature, IHDR with width and height).</summary>
    internal static byte[] Png(byte seed = 0) =>
    [
        0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 13, 0x49, 0x48, 0x44, 0x52, 0, 0, 0, 2, 0, 0, 0, 3, 8, 2, 0, 0, 0, seed
    ];

    private static MultipartFormDataContent Upload(byte[] bytes, string name, Guid? library = null) => new()
    {
        { new ByteArrayContent(bytes), "file", name },
        { new StringContent((library ?? ContentSeed.EduivmeLibraryId).ToString()), "libraryId" }
    };

    // ADR-002 F1: uploads. The type comes from the bytes, the same file is stored once, a body may only point at the library's files.
    [Fact]
    public async Task An_image_is_uploaded_once_served_back_and_a_question_cannot_go_to_review_with_a_file_that_is_not_there()
    {
        var author = Client("Staff", "Permissions.Content.Author");
        var reader = Client("Staff", "Permissions.Content.Review");

        var created = await author.PostAsync("/api/content/v1/assets", Upload(Png(), "şekil 1.png"));
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var asset = await Json(created, HttpStatusCode.Created);
        Assert.Equal(("image/png", 2, 3, "şekil 1.png"), (asset.GetProperty("mediaType").GetString(), asset.GetProperty("width").GetInt32(),
            asset.GetProperty("height").GetInt32(), asset.GetProperty("originalName").GetString()));
        var id = asset.GetProperty("id").GetGuid();

        var again = await author.PostAsync("/api/content/v1/assets", Upload(Png(), "başka ad.png"));
        Assert.Equal(HttpStatusCode.OK, again.StatusCode);
        Assert.Equal(id, (await Json(again, HttpStatusCode.OK)).GetProperty("id").GetGuid());

        var file = await reader.GetAsync($"/api/content/v1/assets/{id}/file");
        Assert.Equal(HttpStatusCode.OK, file.StatusCode);
        Assert.Equal("image/png", file.Content.Headers.ContentType!.MediaType);
        Assert.Equal(Png(), await file.Content.ReadAsByteArrayAsync());
        Assert.Contains("immutable", file.Headers.CacheControl!.ToString());
        Assert.Equal(1, (await Json(await reader.GetAsync("/api/content/v1/assets?mediaType=image/*"), HttpStatusCode.OK)).GetProperty("total").GetInt32());

        var svg = await author.PostAsync("/api/content/v1/assets", Upload("<svg onload=\"x()\"/>"u8.ToArray(), "x.svg"));
        Assert.Equal(HttpStatusCode.BadRequest, svg.StatusCode);
        Assert.Contains("Content.AssetType", await svg.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.Forbidden, (await reader.PostAsync("/api/content/v1/assets", Upload(Png(1), "y.png"))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await reader.GetAsync($"/api/content/v1/assets/{Guid.NewGuid()}/file")).StatusCode);

        // A document pointing at a file that was never uploaded stays out of review.
        var missing = Guid.NewGuid();
        var doc = await Json(await author.PostAsJsonAsync("/api/content/v1/items", new
        {
            libraryId = ContentSeed.EduivmeLibraryId, type = "Document", title = "Şekilli not", schemaVersion = 1,
            body = new { stem = "x", figure = new { attrs = new { assetId = missing.ToString() } }, ok = new { attrs = new { assetId = id.ToString() } } }
        }), HttpStatusCode.Created);
        var submit = await author.PostAsJsonAsync($"/api/content/v1/items/{doc.GetProperty("id").GetGuid()}/actions/submit",
            new { revision = doc.GetProperty("revision").GetInt32() });
        Assert.Equal(HttpStatusCode.BadRequest, submit.StatusCode);
        var text = await submit.Content.ReadAsStringAsync();
        Assert.Contains("Content.AssetMissing", text);
        Assert.Contains(missing.ToString(), text);
        Assert.DoesNotContain(id.ToString(), text);
    }

    /// <summary>The start of an MP4 file: what the upload sniffs (an "ftyp" box). The fake transcoder never reads further.</summary>
    private static byte[] Mp4(byte seed = 0) => [0, 0, 0, 0x18, (byte)'f', (byte)'t', (byte)'y', (byte)'p', (byte)'i', (byte)'s', (byte)'o', (byte)'m', 0, 0, 2, 0, seed, 1, 2, 3, 4, 5, 6, 7];

    private sealed class FakeTranscoder : IMediaTranscoder
    {
        public bool Fail { get; set; }
        public async Task<TranscodeResult> TranscodeAsync(string inputPath, string outputFolder, CancellationToken cancellationToken)
        {
            if (Fail) throw new InvalidOperationException("bozuk dosya");
            Directory.CreateDirectory(Path.Combine(outputFolder, "360p"));
            await File.WriteAllTextAsync(Path.Combine(outputFolder, "360p", "index.m3u8"), "#EXTM3U\nseg_0000.ts\n", cancellationToken);
            await File.WriteAllBytesAsync(Path.Combine(outputFolder, "360p", "seg_0000.ts"), [0x47, 1, 2], cancellationToken);
            await File.WriteAllTextAsync(Path.Combine(outputFolder, "master.m3u8"), "#EXTM3U\n360p/index.m3u8\n", cancellationToken);
            return new TranscodeResult(12.5, ["360p"]);
        }
    }

    // ADR-002 F3: a video is queued for the worker, made into HLS, served to the studio's player, and only then goes to review.
    [Fact]
    public async Task A_video_goes_through_the_worker_to_HLS_and_a_lesson_page_shows_only_published_content()
    {
        var author = Client("Staff", "Permissions.Content.Author");
        var asset = await Json(await author.PostAsync("/api/content/v1/assets", Upload(Mp4(), "ders 1.mp4")), HttpStatusCode.Created);
        Assert.Equal("video/mp4", asset.GetProperty("mediaType").GetString());
        var assetId = asset.GetProperty("id").GetGuid();
        var job = await Json(await author.GetAsync($"/api/content/v1/assets/{assetId}/media-job"), HttpStatusCode.OK);
        Assert.Equal("Queued", job.GetProperty("status").GetString());
        var vtt = await Json(await author.PostAsync("/api/content/v1/assets", Upload("WEBVTT\n\n00:00.000 --> 00:01.000\nMerhaba\n"u8.ToArray(), "tr.vtt")), HttpStatusCode.Created);
        Assert.Equal("text/vtt", vtt.GetProperty("mediaType").GetString());

        var video = await Json(await author.PostAsJsonAsync("/api/content/v1/items", new
        {
            libraryId = ContentSeed.EduivmeLibraryId, type = "Video", title = "Kesirler anlatımı", schemaVersion = 1, classification = Placed(),
            body = new { assetId, captions = new[] { new { lang = "tr", label = "Türkçe", assetId = vtt.GetProperty("id").GetGuid() } },
                chapters = new[] { new { at = 0, title = "Giriş" }, new { at = 5, title = "Örnek" } } }
        }), HttpStatusCode.Created);
        var videoId = video.GetProperty("id").GetGuid();
        var early = await author.PostAsJsonAsync($"/api/content/v1/items/{videoId}/actions/submit", new { revision = video.GetProperty("revision").GetInt32() });
        Assert.Equal(HttpStatusCode.BadRequest, early.StatusCode);
        Assert.Contains("Video.NotReady", await early.Content.ReadAsStringAsync());

        var transcoder = new FakeTranscoder { Fail = true };
        var worker = new Content.API.Media.MediaWorker(_factory.Services.GetRequiredService<IServiceScopeFactory>(),
            _factory.Services.GetRequiredService<IAssetStorage>(), transcoder, Microsoft.Extensions.Logging.Abstractions.NullLogger<Content.API.Media.MediaWorker>.Instance);
        Assert.True(await worker.RunOnceAsync(CancellationToken.None));
        job = await Json(await author.GetAsync($"/api/content/v1/assets/{assetId}/media-job"), HttpStatusCode.OK);
        Assert.Equal("Queued", job.GetProperty("status").GetString());
        Assert.Equal("bozuk dosya", job.GetProperty("error").GetString());

        transcoder.Fail = false;
        Assert.True(await worker.RunOnceAsync(CancellationToken.None));
        Assert.False(await worker.RunOnceAsync(CancellationToken.None));
        job = await Json(await author.GetAsync($"/api/content/v1/assets/{assetId}/media-job"), HttpStatusCode.OK);
        Assert.Equal("Done", job.GetProperty("status").GetString());
        Assert.Equal(12.5, job.GetProperty("durationSeconds").GetDouble());
        var master = await author.GetAsync($"/api/content/v1/assets/{assetId}/hls/master.m3u8");
        Assert.Equal(HttpStatusCode.OK, master.StatusCode);
        Assert.Equal("application/vnd.apple.mpegurl", master.Content.Headers.ContentType!.MediaType);
        Assert.Equal(HttpStatusCode.OK, (await author.GetAsync($"/api/content/v1/assets/{assetId}/hls/360p/seg_0000.ts")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await author.GetAsync($"/api/content/v1/assets/{assetId}/hls/..%2F..%2Fsecret")).StatusCode);

        var revision = video.GetProperty("revision").GetInt32();
        foreach (var action in new[] { "submit", "approve", "publish" })
            revision = (await Json(await (action == "approve" ? Client("SystemAdmin") : Client("SystemAdmin")).PostAsJsonAsync($"/api/content/v1/items/{videoId}/actions/{action}", new { revision }), HttpStatusCode.OK))
                .GetProperty("revision").GetInt32();

        var lesson = await Json(await author.PostAsJsonAsync("/api/content/v1/items", new
        {
            libraryId = ContentSeed.EduivmeLibraryId, type = "Lesson", title = "Kesirler dersi", schemaVersion = 1, classification = Placed(),
            body = new { blocks = new object[] { new { id = "b1", type = "text", content = Doc("Bugün kesirleri öğreniyoruz.") },
                new { id = "b2", type = "content", contentId = videoId, versionNo = 1 }, new { id = "b3", type = "content", contentId = assetId, versionNo = 1 } } }
        }), HttpStatusCode.Created);
        var lessonSubmit = await author.PostAsJsonAsync($"/api/content/v1/items/{lesson.GetProperty("id").GetGuid()}/actions/submit",
            new { revision = lesson.GetProperty("revision").GetInt32() });
        Assert.Equal(HttpStatusCode.BadRequest, lessonSubmit.StatusCode);
        var lessonIssues = await lessonSubmit.Content.ReadAsStringAsync();
        Assert.Contains("Lesson.ContentNotPublished", lessonIssues);
        Assert.Contains(assetId.ToString(), lessonIssues);
        Assert.DoesNotContain(videoId.ToString(), lessonIssues);

        // ADR-004 L1.1: maxöğren sees what the topic has and gets signed addresses for the video's files.
        var service = Client(null);
        service.DefaultRequestHeaders.Add("X-Internal-Service-Key", "content-tests-internal-service-key-0123456789");
        var onTopic = await Json(await service.GetAsync($"/internal/content/v1/topics/{FakeCurriculum.Topic}/items"), HttpStatusCode.OK);
        var listed = Assert.Single(onTopic.EnumerateArray());
        Assert.Equal((videoId, 1, "Video"), (listed.GetProperty("contentId").GetGuid(), listed.GetProperty("versionNo").GetInt32(), listed.GetProperty("type").GetString()));
        Assert.Empty((await Json(await service.GetAsync($"/internal/content/v1/topics/{FakeCurriculum.OtherLessonTopic}/items"), HttpStatusCode.OK)).EnumerateArray());
        var summary = await Json(await service.PostAsJsonAsync("/internal/content/v1/topics/summary",
            new { topicIds = new[] { FakeCurriculum.Topic, FakeCurriculum.OtherLessonTopic } }), HttpStatusCode.OK);
        var counted = Assert.Single(summary.EnumerateArray());
        Assert.Equal(1, counted.GetProperty("counts").GetProperty("Video").GetInt32());
        Assert.Equal(HttpStatusCode.BadRequest, (await service.PostAsJsonAsync("/internal/content/v1/topics/summary", new { topicIds = Array.Empty<Guid>() })).StatusCode);

        var media = await Json(await service.GetAsync($"/internal/content/v1/items/{videoId}/versions/1/media"), HttpStatusCode.OK);
        var links = media.GetProperty("assets").EnumerateArray().ToArray();
        Assert.Equal(2, links.Length);
        Assert.Equal((assetId, "hls"), (links[0].GetProperty("assetId").GetGuid(), links[0].GetProperty("kind").GetString()));
        Assert.Equal("file", links[1].GetProperty("kind").GetString());
        var visitor = Client(null);
        var hlsPath = new Uri(links[0].GetProperty("url").GetString()!).PathAndQuery;
        var playlist = await visitor.GetAsync(hlsPath);
        Assert.Equal(HttpStatusCode.OK, playlist.StatusCode);
        Assert.Equal("*", playlist.Headers.GetValues("Access-Control-Allow-Origin").Single());
        Assert.Equal(HttpStatusCode.OK, (await visitor.GetAsync(hlsPath.Replace("master.m3u8", "360p/seg_0000.ts"))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await visitor.GetAsync(hlsPath.Replace("master.m3u8", "..%2F..%2Fsecret"))).StatusCode);
        var captions = await visitor.GetAsync(new Uri(links[1].GetProperty("url").GetString()!).PathAndQuery);
        Assert.StartsWith("WEBVTT", await captions.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.Forbidden, (await visitor.GetAsync(hlsPath.Replace(assetId.ToString("N"), Guid.NewGuid().ToString("N")))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await service.GetAsync($"/internal/content/v1/items/{videoId}/versions/2/media")).StatusCode);
    }

    private static byte[] Zip(params (string Name, string Text)[] files)
    {
        using var memory = new MemoryStream();
        using (var zip = new System.IO.Compression.ZipArchive(memory, System.IO.Compression.ZipArchiveMode.Create, leaveOpen: true))
            foreach (var (name, text) in files)
            {
                using var writer = new StreamWriter(zip.CreateEntry(name).Open());
                writer.Write(text);
            }
        return memory.ToArray();
    }

    // ADR-002 F4: ZIP activities are checked and unpacked, then played only from the sandbox with a signed address.
    [Fact]
    public async Task Html5_and_H5P_packages_are_unpacked_and_played_only_through_signed_sandbox_addresses()
    {
        var author = Client("Staff", "Permissions.Content.Author");
        var refused = await author.PostAsync("/api/content/v1/assets", Upload(Zip(("index.html", "<p>x</p>"), ("tool.exe", "MZ"), ("../evil.js", "x")), "kötü.zip"));
        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        var refusedText = await refused.Content.ReadAsStringAsync();
        Assert.Contains("Content.PackageRefused", refusedText);
        Assert.Contains("tool.exe", refusedText);
        Assert.Contains("Content.PackageEntry", await (await author.PostAsync("/api/content/v1/assets", Upload(Zip(("main.html", "x")), "giriş yok.zip"))).Content.ReadAsStringAsync());

        var html5 = await Json(await author.PostAsync("/api/content/v1/assets", Upload(Zip(("index.html", "<script src=\"js/app.js\"></script>"), ("js/app.js", "console.log(1)")), "oyun.zip")), HttpStatusCode.Created);
        var html5Id = html5.GetProperty("id").GetGuid();
        var package = await Json(await author.GetAsync($"/api/content/v1/assets/{html5Id}/package"), HttpStatusCode.OK);
        Assert.Equal(("Html5", 2), (package.GetProperty("kind").GetString(), package.GetProperty("fileCount").GetInt32()));

        var signed = await Json(await author.PostAsync($"/api/content/v1/assets/{html5Id}/sandbox-url", null), HttpStatusCode.OK);
        var url = new Uri(signed.GetProperty("url").GetString()!);
        Assert.EndsWith("/index.html", url.AbsolutePath);
        var visitor = Client(null);
        var page = await visitor.GetAsync(url.PathAndQuery);
        Assert.Equal(HttpStatusCode.OK, page.StatusCode);
        Assert.Equal("text/html", page.Content.Headers.ContentType!.MediaType);
        var csp = page.Headers.GetValues("Content-Security-Policy").Single();
        Assert.StartsWith("sandbox allow-scripts", csp);
        Assert.Contains("frame-ancestors", csp);
        var script = await visitor.GetAsync(url.PathAndQuery.Replace("index.html", "js/app.js"));
        Assert.Equal("console.log(1)", await script.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.NotFound, (await visitor.GetAsync(url.PathAndQuery.Replace("index.html", "..%2F..%2Fassets"))).StatusCode);
        var forged = url.PathAndQuery.Replace(html5Id.ToString("N"), Guid.NewGuid().ToString("N"));
        Assert.Equal(HttpStatusCode.Forbidden, (await visitor.GetAsync(forged)).StatusCode);

        var h5p = await Json(await author.PostAsync("/api/content/v1/assets", Upload(Zip(
            ("h5p.json", "{\"title\":\"Sınıflar\",\"mainLibrary\":\"H5P.MultiChoice\"}"), ("content/content.json", "{}"),
            ("H5P.MultiChoice-1.16/library.json", "{}"), ("H5P.MultiChoice-1.16/js/multichoice.js", "")), "soru.h5p")), HttpStatusCode.Created);
        var h5pId = h5p.GetProperty("id").GetGuid();
        var player = await Json(await author.PostAsync($"/api/content/v1/assets/{h5pId}/sandbox-url", null), HttpStatusCode.OK);
        Assert.Equal("H5P", player.GetProperty("kind").GetString());
        var playerHtml = await visitor.GetStringAsync(new Uri(player.GetProperty("url").GetString()!).PathAndQuery);
        Assert.Contains("https://admin.example.invalid/vendor/h5p/main.bundle.js", playerHtml);
        Assert.Contains("Sınıflar", playerHtml);

        var activity = await Json(await author.PostAsJsonAsync("/api/content/v1/items", new
        {
            libraryId = ContentSeed.EduivmeLibraryId, type = "Html5Activity", title = "Kesir oyunu", schemaVersion = 1, classification = Placed(),
            body = new { assetId = h5pId, aspectRatio = "16:9" }
        }), HttpStatusCode.Created);
        var wrong = await author.PostAsJsonAsync($"/api/content/v1/items/{activity.GetProperty("id").GetGuid()}/actions/submit", new { revision = activity.GetProperty("revision").GetInt32() });
        Assert.Equal(HttpStatusCode.BadRequest, wrong.StatusCode);
        Assert.Contains("Package.WrongKind", await wrong.Content.ReadAsStringAsync());
    }

    // ADR-002 F5: the learning service reads published versions without answers and has answers scored here; the studio sees the statistics.
    [Fact]
    public async Task The_learning_service_gets_answerless_questions_scores_on_the_server_and_feeds_item_statistics()
    {
        var admin = Client("SystemAdmin");
        var (id, version) = await PublishedQuestionAsync(admin, "Kesir sorusu");
        var service = Client(null);
        Assert.Equal(HttpStatusCode.Unauthorized, (await service.GetAsync($"/internal/content/v1/items/{id}/versions/{version}")).StatusCode);
        service.DefaultRequestHeaders.Add("X-Internal-Service-Key", "content-tests-internal-service-key-0123456789");

        var delivered = await Json(await service.GetAsync($"/internal/content/v1/items/{id}/versions/{version}"), HttpStatusCode.OK);
        Assert.DoesNotContain("\"correct\"", delivered.GetProperty("body").GetRawText());
        Assert.Equal(HttpStatusCode.NotFound, (await service.GetAsync($"/internal/content/v1/items/{id}/versions/9")).StatusCode);
        // ADR-004 L1.5: after a submitted test, maxöğren shows the key and the solution.
        var solution = await Json(await service.GetAsync($"/internal/content/v1/items/{id}/versions/{version}/solution"), HttpStatusCode.OK);
        Assert.Contains("\"correct\"", solution.GetProperty("body").GetRawText());

        async Task<JsonElement> Answer(string choice, long ms) => await Json(await service.PostAsJsonAsync("/internal/content/v1/score", new
        {
            contentId = id, versionNo = version, durationMs = ms, response = new { parts = new Dictionary<string, object> { ["a"] = choice } }
        }), HttpStatusCode.OK);
        Assert.Equal(1.0, (await Answer("c0", 30_000)).GetProperty("score").GetDouble());
        Assert.Equal(0.0, (await Answer("c1", 50_000)).GetProperty("score").GetDouble());
        await Answer("c0", 40_000);

        var stats = await Json(await admin.GetAsync($"/api/content/v1/items/{id}/statistics"), HttpStatusCode.OK);
        var first = stats[0];
        Assert.Equal(3, first.GetProperty("attempts").GetInt32());
        Assert.Equal(0.6667, first.GetProperty("difficulty").GetDouble());
        Assert.Equal(40.0, first.GetProperty("meanSeconds").GetDouble());
        Assert.Equal(2, first.GetProperty("choiceCounts").GetProperty("a:c0").GetInt32());
    }

    private sealed class FakeDrafter : IQuestionDrafter
    {
        public bool Enabled => true;
        public Task<QuestionDraftResult> DraftAsync(QuestionDraftRequest request, CancellationToken cancellationToken) =>
            Task.FromResult(new QuestionDraftResult("test-model", AiDraftParser.Parse("""{"questions":[{"title":"YZ","stem":"Soru","choices":["a","b"],"correct":"A"}]}""", request.Type)));
        public Task<QuestionDraftEstimate> EstimateAsync(string? route, CancellationToken cancellationToken) => Task.FromResult(new QuestionDraftEstimate(0, null, null, "test-model", "SelfHosted"));
    }

    private sealed class FakeAiClient : EduPlatform.Shared.Ai.IAiClient
    {
        public string? UseKey;
        public EduPlatform.Shared.Ai.AiRequest? Request;
        public IReadOnlyList<string>? Contract;
        public EduPlatform.Shared.Ai.AiClientException? Failure;
        public bool Enabled => true;

        public Task<EduPlatform.Shared.Ai.AiResponse> CompleteAsync(string useKey, EduPlatform.Shared.Ai.AiRequest request, CancellationToken cancellationToken)
        {
            if (Failure is not null) throw Failure;
            (UseKey, Request) = (useKey, request);
            return Task.FromResult(new EduPlatform.Shared.Ai.AiResponse(
                """{"questions":[{"title":"Servisten","stem":"Soru","choices":["a","b"],"correct":"A"}]}""", null, "Yerel", "yerel-model", "Local", 1, 10, 20, 0m, 5, 1, null));
        }

        public Task DeclareContractAsync(string useKey, IReadOnlyList<string> requiredPaths, CancellationToken cancellationToken)
        {
            Contract = requiredPaths;
            return Task.CompletedTask;
        }

        // Not used by the content service yet (ADR-005 A2).
        public Task<EduPlatform.Shared.Ai.AiJob> SubmitJobAsync(string useKey, EduPlatform.Shared.Ai.AiRequest request, string idempotencyKey, CancellationToken cancellationToken,
            EduPlatform.Shared.Ai.AiJobPriority priority = EduPlatform.Shared.Ai.AiJobPriority.Batch, string? correlationId = null) => throw new NotSupportedException();
        public Task<EduPlatform.Shared.Ai.AiJob> GetJobAsync(Guid id, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<IReadOnlyList<EduPlatform.Shared.Ai.AiJob>> FinishedJobsAsync(DateTimeOffset? after, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<EduPlatform.Shared.Ai.AiEstimate> EstimateAsync(string useKey, EduPlatform.Shared.Ai.AiRequest? request, CancellationToken cancellationToken)
        {
            Estimated = request;
            return Task.FromResult(new EduPlatform.Shared.Ai.AiEstimate(2, 16, 1.5m, "Claude", "Cloud", 20));
        }
        public EduPlatform.Shared.Ai.AiRequest? Estimated;
        public Task<EduPlatform.Shared.Ai.AiBlindSolveResult> BlindSolveAsync(IReadOnlyList<EduPlatform.Shared.Ai.AiBlindQuestion> questions, string? producedOn, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<EduPlatform.Shared.Ai.AiGroundingResult> CheckGroundingAsync(string answer, IReadOnlyList<EduPlatform.Shared.Ai.AiSource> sources, string? producedOn, CancellationToken cancellationToken) => throw new NotSupportedException();
    }

    // ADR-002 F5: AI drafts are off unless configured, and come back unsaved; QTI 3.0 goes out as a package and comes back as drafts.
    [Fact]
    public async Task Ai_drafts_are_only_offered_when_configured_and_questions_travel_through_QTI()
    {
        var author = Client("Staff", "Permissions.Content.Author");
        Assert.False((await Json(await author.GetAsync("/api/content/v1/ai/status"), HttpStatusCode.OK)).GetProperty("enabled").GetBoolean());
        var draftRequest = new { lessonId = FakeCurriculum.Lesson, type = "single", count = 1 };
        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await author.PostAsJsonAsync("/api/content/v1/ai/question-drafts", draftRequest)).StatusCode);
        using (var withAi = _factory.WithWebHostBuilder(b => b.ConfigureTestServices(s => s.AddScoped<IQuestionDrafter, FakeDrafter>())))
        {
            var client = withAi.CreateClient();
            client.DefaultRequestHeaders.Authorization = author.DefaultRequestHeaders.Authorization;
            var drafts = await Json(await client.PostAsJsonAsync("/api/content/v1/ai/question-drafts", draftRequest), HttpStatusCode.OK);
            Assert.Equal("YZ", drafts.GetProperty("drafts")[0].GetProperty("title").GetString());
        }
        // ADR-005: the real drafter asks ai-service by use key; it sends the curriculum place as variables, never a prompt.
        var ai = new FakeAiClient();
        using (var withService = _factory.WithWebHostBuilder(b => b.ConfigureTestServices(s => s.AddSingleton<EduPlatform.Shared.Ai.IAiClient>(ai))))
        {
            var client = withService.CreateClient();
            client.DefaultRequestHeaders.Authorization = author.DefaultRequestHeaders.Authorization;
            Assert.True((await Json(await client.GetAsync("/api/content/v1/ai/status"), HttpStatusCode.OK)).GetProperty("enabled").GetBoolean());
            var drafts = await Json(await client.PostAsJsonAsync("/api/content/v1/ai/question-drafts",
                new { lessonId = FakeCurriculum.Lesson, topicId = FakeCurriculum.Topic, outcomeIds = new[] { FakeCurriculum.Outcome }, type = "single", count = 2, notes = "Günlük hayattan" }), HttpStatusCode.OK);
            Assert.Equal("Servisten", drafts.GetProperty("drafts")[0].GetProperty("title").GetString());
            Assert.Equal("yerel-model", drafts.GetProperty("model").GetString());
            Assert.Equal("content.question-draft", ai.UseKey);
            Assert.Equal("2", ai.Request!.Variables["count"]);
            Assert.Contains("Ders: Matematik", ai.Request.Variables["place"]);
            Assert.Contains("Kazanım: M.6.1.3.2 Kesirlerle toplama yapar.", ai.Request.Variables["place"]);
            Assert.Equal("Yazarın notları: Günlük hayattan", ai.Request.Variables["notes"]);
            Assert.Equal(EduPlatform.Shared.Ai.AiDataClass.D0, ai.Request.DataClass);
            Assert.Equal(["questions", "questions[].stem"], ai.Contract);
            Assert.Equal("Local", drafts.GetProperty("hosting").GetString());
            Assert.Null(ai.Request.Route);

            // ADR-005 decision 6: the author may choose where this one request runs, and sees time and cost first.
            var estimate = await Json(await client.GetAsync("/api/content/v1/ai/question-drafts/estimate?route=Api"), HttpStatusCode.OK);
            Assert.Equal((2, 16, 1.5m, "Claude", "Cloud"), (estimate.GetProperty("queueAhead").GetInt32(), estimate.GetProperty("seconds").GetInt32(), estimate.GetProperty("cost").GetDecimal(),
                estimate.GetProperty("model").GetString(), estimate.GetProperty("hosting").GetString()));
            Assert.Equal(EduPlatform.Shared.Ai.AiRoute.Api, ai.Estimated!.Route);
            await Json(await client.PostAsJsonAsync("/api/content/v1/ai/question-drafts", new { lessonId = FakeCurriculum.Lesson, type = "single", count = 1, route = "local" }), HttpStatusCode.OK);
            Assert.Equal(EduPlatform.Shared.Ai.AiRoute.Local, ai.Request.Route);
            Assert.False((await client.PostAsJsonAsync("/api/content/v1/ai/question-drafts", new { lessonId = FakeCurriculum.Lesson, type = "single", count = 1, route = "Mars" })).IsSuccessStatusCode);

            // What ai-service refuses (here: the monthly budget) reaches the author with its own code and message.
            ai.Failure = new EduPlatform.Shared.Ai.AiClientException("Ai.BudgetSpent", "Bu ayın API bütçesi doldu.", 409);
            var refused = await client.PostAsJsonAsync("/api/content/v1/ai/question-drafts", draftRequest);
            Assert.False(refused.IsSuccessStatusCode);
            Assert.Contains("Ai.BudgetSpent", await refused.Content.ReadAsStringAsync());
        }
        Assert.Equal(0, (await Json(await author.GetAsync("/api/content/v1/items?type=Question"), HttpStatusCode.OK)).GetProperty("total").GetInt32());

        var admin = Client("SystemAdmin");
        var (id, _) = await PublishedQuestionAsync(admin, "QTI sorusu");
        var package = await author.GetAsync($"/api/content/v1/items/{id}/qti");
        Assert.Equal(HttpStatusCode.OK, package.StatusCode);
        Assert.Equal("application/zip", package.Content.Headers.ContentType!.MediaType);
        var zip = await package.Content.ReadAsByteArrayAsync();
        using (var archive = new System.IO.Compression.ZipArchive(new MemoryStream(zip)))
        {
            Assert.Contains(archive.Entries, e => e.FullName == "imsmanifest.xml");
            using var reader = new StreamReader(archive.GetEntry("item.xml")!.Open());
            var xml = await reader.ReadToEndAsync();
            Assert.Contains("qti-choice-interaction", xml);
            Assert.Contains("<qti-value>c0</qti-value>", xml);
        }

        var form = new MultipartFormDataContent
        {
            { new ByteArrayContent(zip), "file", "soru.zip" },
            { new StringContent(ContentSeed.EduivmeLibraryId.ToString()), "libraryId" },
            { new StringContent(FakeCurriculum.Lesson.ToString()), "lessonId" }
        };
        var imported = await Json(await author.PostAsync("/api/content/v1/imports/qti", form), HttpStatusCode.OK);
        Assert.Equal(1, imported.GetProperty("created").GetInt32());
        var copy = await Json(await author.GetAsync($"/api/content/v1/items/{imported.GetProperty("itemIds")[0].GetGuid()}"), HttpStatusCode.OK);
        Assert.Equal("Draft", copy.GetProperty("working").GetProperty("version").GetProperty("status").GetString());
        Assert.Equal("A", copy.GetProperty("working").GetProperty("body").GetProperty("parts")[0].GetProperty("interaction").GetProperty("correct").GetString());
    }

    // ADR-002 F5: Hızlı Okuma texts and questions move in published, linked, and only once.
    [Fact]
    public async Task Speed_reading_texts_and_questions_move_in_published_and_a_second_run_adds_nothing()
    {
        var admin = Client("SystemAdmin");
        var textId = Guid.NewGuid();
        var payload = new
        {
            texts = new[] { new { id = textId, title = "Bakkalın Kepengi", content = "Murat erken uyandı.\n\nBakkal Halil kepengi açtı.", category = "Hikaye/Kurgu",
                difficultyLevel = 2, language = "tr", wordCount = 9, recommendedMinLevel = 1, recommendedMaxLevel = 3 } },
            questions = new[]
            {
                new { id = Guid.NewGuid(), readingTextId = textId, questionText = "Murat neden erken uyandı?", optionA = "Alışkanlık", optionB = "Saat", optionC = "Ses", optionD = "Bakkal",
                    correctAnswer = "A", explanation = "Otuz yıllık alışkanlık.", difficultyLevel = 1, bloomLevel = 1, orderIndex = 0 },
                new { id = Guid.NewGuid(), readingTextId = textId, questionText = "Kepengi kim açtı?", optionA = "Murat", optionB = "Halil", optionC = "", optionD = "",
                    correctAnswer = "B", explanation = "", difficultyLevel = 1, bloomLevel = 1, orderIndex = 1 }
            }
        };
        Assert.Equal(HttpStatusCode.Forbidden, (await Client("Staff", "Permissions.Content.Author").PostAsJsonAsync("/api/content/v1/imports/reading-texts", payload)).StatusCode);
        var first = await Json(await admin.PostAsJsonAsync("/api/content/v1/imports/reading-texts", payload), HttpStatusCode.OK);
        Assert.Equal((1, 2, 0), (first.GetProperty("textsCreated").GetInt32(), first.GetProperty("questionsCreated").GetInt32(), first.GetProperty("alreadyThere").GetInt32()));
        Assert.Equal(0, first.GetProperty("problems").GetArrayLength());
        var second = await Json(await admin.PostAsJsonAsync("/api/content/v1/imports/reading-texts", payload), HttpStatusCode.OK);
        Assert.Equal((0, 0, 3), (second.GetProperty("textsCreated").GetInt32(), second.GetProperty("questionsCreated").GetInt32(), second.GetProperty("alreadyThere").GetInt32()));

        var library = first.GetProperty("libraryId").GetGuid();
        var questions = await Json(await admin.GetAsync($"/api/content/v1/items?type=Question&libraryId={library}&status=Published"), HttpStatusCode.OK);
        Assert.Equal(2, questions.GetProperty("total").GetInt32());
        var question = await Json(await admin.GetAsync($"/api/content/v1/items/{questions.GetProperty("items")[0].GetProperty("id").GetGuid()}"), HttpStatusCode.OK);
        var body = question.GetProperty("working").GetProperty("body");
        Assert.Equal(1, body.GetProperty("stimulus").GetProperty("versionNo").GetInt32());
        Assert.Contains("Hızlı Okuma'dan aktarıldı", question.GetProperty("working").GetProperty("version").GetProperty("reviewNote").GetString());
    }

    private static byte[] Workbook(params string[][] rows)
    {
        using var stream = new MemoryStream();
        using (var document = DocumentFormat.OpenXml.Packaging.SpreadsheetDocument.Create(stream, DocumentFormat.OpenXml.SpreadsheetDocumentType.Workbook))
        {
            var workbook = document.AddWorkbookPart();
            workbook.Workbook = new DocumentFormat.OpenXml.Spreadsheet.Workbook();
            var sheet = workbook.AddNewPart<DocumentFormat.OpenXml.Packaging.WorksheetPart>();
            var data = new DocumentFormat.OpenXml.Spreadsheet.SheetData();
            foreach (var values in rows)
                data.Append(new DocumentFormat.OpenXml.Spreadsheet.Row(values.Select(v => new DocumentFormat.OpenXml.Spreadsheet.Cell
                {
                    DataType = DocumentFormat.OpenXml.Spreadsheet.CellValues.InlineString,
                    InlineString = new DocumentFormat.OpenXml.Spreadsheet.InlineString(new DocumentFormat.OpenXml.Spreadsheet.Text(v))
                })));
            sheet.Worksheet = new DocumentFormat.OpenXml.Spreadsheet.Worksheet(data);
            workbook.Workbook.AppendChild(new DocumentFormat.OpenXml.Spreadsheet.Sheets(new DocumentFormat.OpenXml.Spreadsheet.Sheet
            {
                Id = workbook.GetIdOfPart(sheet), SheetId = 1, Name = "Sorular"
            }));
        }
        return stream.ToArray();
    }

    private static MultipartFormDataContent ImportForm(byte[] workbook, string? fingerprint = null)
    {
        var form = new MultipartFormDataContent
        {
            { new ByteArrayContent(workbook), "file", "sorular.xlsx" },
            { new StringContent(ContentSeed.EduivmeLibraryId.ToString()), "libraryId" },
            { new StringContent(FakeCurriculum.Lesson.ToString()), "lessonId" },
            { new StringContent(FakeCurriculum.Unit.ToString()), "unitId" },
            { new StringContent(FakeCurriculum.Topic.ToString()), "topicId" },
            { new StringContent("6"), "grade" },
            { new StringContent("lgs"), "examCodes" }
        };
        if (fingerprint is not null) form.Add(new StringContent(fingerprint), "fingerprint");
        return form;
    }

    // ADR-002 F1: Excel import (preview, all or nothing) and the student preview without answers.
    [Fact]
    public async Task Questions_come_from_a_spreadsheet_as_drafts_and_the_student_preview_has_no_answers()
    {
        var author = Client("Staff", "Permissions.Content.Author");
        var template = await author.GetAsync("/api/content/v1/imports/questions/template");
        Assert.Equal(HttpStatusCode.OK, template.StatusCode);
        var templateBytes = await template.Content.ReadAsByteArrayAsync();
        var fromTemplate = await Json(await author.PostAsync("/api/content/v1/imports/questions/preview", ImportForm(templateBytes)), HttpStatusCode.OK);
        Assert.True(fromTemplate.GetProperty("canImport").GetBoolean(), fromTemplate.ToString());
        Assert.Equal(2, fromTemplate.GetProperty("ready").GetInt32());

        string[] header = ["Başlık", "Tür", "Soru", "A", "B", "C", "D", "E", "Doğru yanıt", "Çözüm", "Kazanım kodu", "Zorluk", "Bilişsel düzey", "Amaç"];
        var good = Workbook(header,
            ["Kesir 1", "Çoktan seçmeli", "1/2 + 1/4 = ?", "3/4", "2/6", "1/8", "", "", "A", "Paydaları eşitleyin.", "M.6.1.3.2", "2", "Uygulama", "Alıştırma"],
            ["Kesir 2", "Çoklu seçim", "Hangileri 1/2'ye eşittir?", "2/4", "3/6", "1/3", "", "", "A,B", "", "", "3", "", ""],
            ["Asal", "Doğru-Yanlış", "2 asal sayıdır.", "", "", "", "", "", "Doğru", "", "", "", "", ""],
            ["Başkent", "Kısa yanıt", "Türkiye'nin başkenti?", "", "", "", "", "", "Ankara; ankara", "", "", "", "", ""]);
        var preview = await Json(await author.PostAsync("/api/content/v1/imports/questions/preview", ImportForm(good)), HttpStatusCode.OK);
        Assert.Equal((4, 4, true), (preview.GetProperty("total").GetInt32(), preview.GetProperty("ready").GetInt32(), preview.GetProperty("canImport").GetBoolean()));
        var fingerprint = preview.GetProperty("fingerprint").GetString()!;

        Assert.Equal(HttpStatusCode.BadRequest, (await author.PostAsync("/api/content/v1/imports/questions", ImportForm(good, "eski"))).StatusCode);
        var imported = await Json(await author.PostAsync("/api/content/v1/imports/questions", ImportForm(good, fingerprint)), HttpStatusCode.OK);
        Assert.Equal(4, imported.GetProperty("created").GetInt32());
        var first = imported.GetProperty("itemIds")[0].GetGuid();

        var item = await Json(await author.GetAsync($"/api/content/v1/items/{first}"), HttpStatusCode.OK);
        Assert.Equal("Draft", item.GetProperty("working").GetProperty("version").GetProperty("status").GetString());
        Assert.Equal("M.6.1.3.2", item.GetProperty("classification").GetProperty("outcomes")[0].GetProperty("node").GetProperty("code").GetString());
        Assert.Equal(0, item.GetProperty("reviewIssues").GetArrayLength());

        var student = await author.GetStringAsync($"/api/content/v1/items/{first}/preview");
        Assert.DoesNotContain("\"correct\"", student);
        Assert.DoesNotContain("Paydaları eşitleyin", student);
        Assert.Contains("3/4", student);
        var withAnswers = await author.GetStringAsync($"/api/content/v1/items/{first}/preview?withAnswers=true");
        Assert.Contains("\"correct\":\"A\"", withAnswers);
        Assert.Contains("Paydaları eşitleyin", withAnswers);

        var bad = Workbook(header,
            ["Eksik", "Çoktan seçmeli", "Soru", "x", "", "", "", "", "B", "", "", "", "", ""],
            ["Yanlış kod", "Doğru-Yanlış", "Soru", "", "", "", "", "", "Doğru", "", "X.9.9", "7", "", ""]);
        var problems = await Json(await author.PostAsync("/api/content/v1/imports/questions/preview", ImportForm(bad)), HttpStatusCode.OK);
        Assert.False(problems.GetProperty("canImport").GetBoolean());
        var rows = problems.GetProperty("rows");
        Assert.Contains("En az iki şık", rows[0].GetProperty("issues")[0].GetString());
        Assert.Equal(2, rows[1].GetProperty("issues").GetArrayLength());
        Assert.Equal(HttpStatusCode.BadRequest, (await author.PostAsync("/api/content/v1/imports/questions",
            ImportForm(bad, problems.GetProperty("fingerprint").GetString()))).StatusCode);

        var noColumns = await author.PostAsync("/api/content/v1/imports/questions/preview", ImportForm(Workbook(["Başlık", "Soru"], ["a", "b"])));
        Assert.Equal(HttpStatusCode.BadRequest, noColumns.StatusCode);
        Assert.Contains("Eksik sütun", await noColumns.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.Forbidden, (await Client("Staff", "Permissions.Content.Review").PostAsync("/api/content/v1/imports/questions/preview",
            ImportForm(good))).StatusCode);
    }

    [Fact]
    public async Task Authors_read_the_curriculum_for_the_place_picker_through_the_content_service()
    {
        var author = Client("Staff", "Permissions.Content.Author");
        var exams = await Json(await author.GetAsync("/api/content/v1/curriculum/exams"), HttpStatusCode.OK);
        Assert.Equal("LGS", exams[0].GetProperty("code").GetString());
        var lessons = await Json(await author.GetAsync("/api/content/v1/curriculum/lessons?exam=LGS&grade=6"), HttpStatusCode.OK);
        Assert.Equal(FakeCurriculum.Lesson, lessons[0].GetProperty("id").GetGuid());
        var tree = await Json(await author.GetAsync($"/api/content/v1/curriculum/lessons/{FakeCurriculum.Lesson}/tree"), HttpStatusCode.OK);
        Assert.Equal(FakeCurriculum.Topic, tree.GetProperty("outcomes")[0].GetProperty("topicIds")[0].GetGuid());
        Assert.Equal(HttpStatusCode.NotFound, (await author.GetAsync($"/api/content/v1/curriculum/lessons/{Guid.NewGuid()}/tree")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Client("Teacher").GetAsync("/api/content/v1/curriculum/exams")).StatusCode);
    }

    private static async Task<JsonElement> Json(HttpResponseMessage response, HttpStatusCode expected)
    {
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == expected, $"{(int)response.StatusCode}: {text}");
        using var document = JsonDocument.Parse(text);
        return document.RootElement.Clone();
    }

    [Fact]
    public async Task A_question_goes_from_draft_to_published_and_a_correction_becomes_version_two()
    {
        var admin = Client("SystemAdmin");
        var created = await Json(await admin.PostAsJsonAsync("/api/content/v1/items", new
        {
            libraryId = ContentSeed.EduivmeLibraryId,
            type = "Question",
            title = "Kesirlerde toplama",
            schemaVersion = 1,
            body = QuestionJson("3/4", "2/6"),
            classification = Placed()
        }), HttpStatusCode.Created);
        var id = created.GetProperty("id").GetGuid();
        Assert.Equal("Draft", created.GetProperty("working").GetProperty("version").GetProperty("status").GetString());
        Assert.Equal("eduivme özgün", created.GetProperty("license").GetString());
        var revision = created.GetProperty("revision").GetInt32();

        var edited = await Json(await admin.PutAsJsonAsync($"/api/content/v1/items/{id}/draft", new
        {
            revision, schemaVersion = 1, body = QuestionJson("3/4", "2/6", "1/8")
        }), HttpStatusCode.OK);
        Assert.Equal(3, Choices(edited.GetProperty("working").GetProperty("body")));
        Assert.Equal(0, edited.GetProperty("reviewIssues").GetArrayLength());
        Assert.Equal("Matematik", edited.GetProperty("classification").GetProperty("lesson").GetProperty("name").GetString());
        Assert.Equal("M.6.1.3.2", edited.GetProperty("classification").GetProperty("outcomes")[0].GetProperty("node").GetProperty("code").GetString());
        revision = edited.GetProperty("revision").GetInt32();

        var stale = await admin.PutAsJsonAsync($"/api/content/v1/items/{id}/draft", new { revision = revision - 1, schemaVersion = 1, body = QuestionJson("x", "y") });
        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);

        foreach (var action in new[] { "submit", "approve", "publish" })
            // ADR-002 F1: another person approves (the author cannot approve their own work).
            revision = (await Json(await (action == "approve" ? Client("SystemAdmin") : admin).PostAsJsonAsync($"/api/content/v1/items/{id}/actions/{action}", new { revision }), HttpStatusCode.OK))
                .GetProperty("revision").GetInt32();

        var draft = await Json(await admin.PostAsJsonAsync($"/api/content/v1/items/{id}/actions/new-draft", new { revision }), HttpStatusCode.OK);
        Assert.Equal(1, draft.GetProperty("publishedVersionNo").GetInt32());
        Assert.Equal(2, draft.GetProperty("working").GetProperty("version").GetProperty("versionNo").GetInt32());
        Assert.Equal(2, draft.GetProperty("versions").GetArrayLength());

        var first = await Json(await admin.GetAsync($"/api/content/v1/items/{id}/versions/1"), HttpStatusCode.OK);
        Assert.Equal("Published", first.GetProperty("version").GetProperty("status").GetString());
        Assert.Equal(3, Choices(first.GetProperty("body")));

        var list = await Json(await admin.GetAsync($"/api/content/v1/items?type=Question&status=Draft&search=kesir&lessonId={LessonId}&grade=6"), HttpStatusCode.OK);
        var row = Assert.Single(list.GetProperty("items").EnumerateArray());
        Assert.Equal(2, row.GetProperty("latestVersionNo").GetInt32());
        Assert.Equal("M.6.1.3.2", row.GetProperty("primaryOutcomeCode").GetString());
        Assert.Equal("Matematik › Kesirlerle işlemler › Kesirlerle toplama", row.GetProperty("topicPath").GetString());

        Assert.Equal(HttpStatusCode.NotFound, (await admin.PostAsJsonAsync($"/api/content/v1/items/{id}/actions/explode", new { revision })).StatusCode);
        var notOwner = await Client("Teacher").GetAsync($"/api/content/v1/items/{id}");
        Assert.Equal(HttpStatusCode.Forbidden, notOwner.StatusCode);
    }

    [Fact]
    public async Task Broken_bodies_and_external_content_without_a_license_come_back_as_400s()
    {
        var admin = Client("SystemAdmin");
        var array = await admin.PostAsJsonAsync("/api/content/v1/items", new
        {
            libraryId = ContentSeed.EduivmeLibraryId, type = "Question", title = "Dizi", schemaVersion = 1, body = new[] { 1, 2 }
        });
        Assert.Equal(HttpStatusCode.BadRequest, array.StatusCode);
        Assert.Contains("Content.BodyInvalid", await array.Content.ReadAsStringAsync());

        var missingLibrary = await admin.PostAsJsonAsync("/api/content/v1/items", new
        {
            libraryId = Guid.NewGuid(), type = "Question", title = "x", schemaVersion = 1, body = QuestionJson("a", "b"), classification = Placed()
        });
        Assert.Contains("Content.LibraryNotFound", await missingLibrary.Content.ReadAsStringAsync());

        var created = await Json(await admin.PostAsJsonAsync("/api/content/v1/items", new
        {
            libraryId = ContentSeed.EduivmeLibraryId, type = "Stimulus", title = "Okuma metni", schemaVersion = 1,
            body = new { content = Doc("Bir varmış bir yokmuş.") }, classification = new { lessonId = FakeCurriculum.Lesson }
        }), HttpStatusCode.Created);
        var id = created.GetProperty("id").GetGuid();
        var noLicense = await admin.PutAsJsonAsync($"/api/content/v1/items/{id}/details", new
        {
            revision = created.GetProperty("revision").GetInt32(), title = "Okuma metni", sourceKind = "External",
            sourceUrl = "https://ogmmateryal.eba.gov.tr/metin", license = ""
        });
        Assert.Equal(HttpStatusCode.BadRequest, noLicense.StatusCode);
        Assert.Contains("Content.LicenseRequired", await noLicense.Content.ReadAsStringAsync());

        var withLicense = await Json(await admin.PutAsJsonAsync($"/api/content/v1/items/{id}/details", new
        {
            revision = created.GetProperty("revision").GetInt32(), title = "Okuma metni (MEB)", sourceKind = "External",
            sourceUrl = "https://ogmmateryal.eba.gov.tr/metin", license = "CC BY-NC 4.0"
        }), HttpStatusCode.OK);
        Assert.Equal("External", withLicense.GetProperty("sourceKind").GetString());
        Assert.Equal("Okuma metni (MEB)", withLicense.GetProperty("title").GetString());
    }

    [Fact]
    public async Task The_database_allows_only_one_open_version_per_item()
    {
        var admin = Client("SystemAdmin");
        var created = await Json(await admin.PostAsJsonAsync("/api/content/v1/items", new
        {
            libraryId = ContentSeed.EduivmeLibraryId, type = "Question", title = "Tek açık sürüm", schemaVersion = 1, body = QuestionJson("a", "b"),
            classification = Placed()
        }), HttpStatusCode.Created);
        var id = created.GetProperty("id").GetGuid();

        await using var db = new ContentDbContext(new DbContextOptionsBuilder<ContentDbContext>().UseContentDatabase(_postgres.ConnectionString).Options);
        var error = await Assert.ThrowsAnyAsync<Exception>(() => db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO content.versions ("Id", "ContentItemId", "VersionNo", "SchemaVersion", "Body", "ContentHash", "Status", "CreatedBy", "CreatedAt")
            VALUES ({Guid.NewGuid()}, {id}, 2, 1, CAST({"{}"} AS jsonb), {new string('0', 64)}, 'Draft', {Guid.NewGuid()}, now())
            """));
        Assert.Contains("ux_versions_one_open", error.ToString());
    }

    private static readonly Guid LessonId = FakeCurriculum.Lesson;

    [Fact]
    public async Task A_question_linked_to_a_shared_text_goes_to_review_only_when_that_version_is_published()
    {
        var admin = Client("SystemAdmin");
        var stimulus = await Json(await admin.PostAsJsonAsync("/api/content/v1/items", new
        {
            libraryId = ContentSeed.EduivmeLibraryId, type = "Stimulus", title = "Kesir tablosu", schemaVersion = 1,
            body = new { content = Doc("Bir pastanın 3/4'ü yendi."), lineNumbers = true }, classification = Placed()
        }), HttpStatusCode.Created);
        var stimulusId = stimulus.GetProperty("id").GetGuid();

        var question = await Json(await admin.PostAsJsonAsync("/api/content/v1/items", new
        {
            libraryId = ContentSeed.EduivmeLibraryId, type = "Question", title = "Pasta sorusu", schemaVersion = 1,
            body = new { stem = Doc("Kalan kısım kaçtır?"), stimulus = new { contentId = stimulusId, versionNo = 1 },
                parts = new[] { new { id = "a", points = 1, interaction = new { type = "single", correct = "c0",
                    choices = new[] { new { id = "c0", content = Doc("1/4") }, new { id = "c1", content = Doc("1/2") } } } } } },
            classification = Placed()
        }), HttpStatusCode.Created);
        var questionId = question.GetProperty("id").GetGuid();

        var early = await admin.PostAsJsonAsync($"/api/content/v1/items/{questionId}/actions/submit", new { revision = question.GetProperty("revision").GetInt32() });
        Assert.Equal(HttpStatusCode.BadRequest, early.StatusCode);
        Assert.Contains("Question.StimulusNotPublished", await early.Content.ReadAsStringAsync());

        var revision = stimulus.GetProperty("revision").GetInt32();
        foreach (var action in new[] { "submit", "approve", "publish" })
            revision = (await Json(await (action == "approve" ? Client("SystemAdmin") : admin).PostAsJsonAsync($"/api/content/v1/items/{stimulusId}/actions/{action}", new { revision }), HttpStatusCode.OK))
                .GetProperty("revision").GetInt32();

        var submitted = await Json(await admin.PostAsJsonAsync($"/api/content/v1/items/{questionId}/actions/submit",
            new { revision = question.GetProperty("revision").GetInt32() }), HttpStatusCode.OK);
        Assert.Equal("InReview", submitted.GetProperty("working").GetProperty("version").GetProperty("status").GetString());

        var stimuli = await Json(await admin.GetAsync("/api/content/v1/items?type=Stimulus&status=Published"), HttpStatusCode.OK);
        Assert.Contains(stimuli.GetProperty("items").EnumerateArray(), row => row.GetProperty("id").GetGuid() == stimulusId);
    }

    private sealed class FakeIndex : EduPlatform.Shared.Ai.IAiTools
    {
        public Dictionary<string, (string Version, string? TopicId, string Text)> Held = [];
        public Task<EduPlatform.Shared.Ai.AiIndexedDocument> IndexDocumentAsync(string documentId, EduPlatform.Shared.Ai.AiIndexDocument document, CancellationToken cancellationToken)
        {
            Held[documentId] = (document.Version, document.TopicId, document.Text);
            return Task.FromResult(new EduPlatform.Shared.Ai.AiIndexedDocument(documentId, document.Version, 1));
        }
        public Task<IReadOnlyList<EduPlatform.Shared.Ai.AiIndexedDocument>> IndexedDocumentsAsync(CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<EduPlatform.Shared.Ai.AiIndexedDocument>>([.. Held.Select(pair => new EduPlatform.Shared.Ai.AiIndexedDocument(pair.Key, pair.Value.Version, 1))]);
        public Task RemoveDocumentAsync(string documentId, CancellationToken cancellationToken) { Held.Remove(documentId); return Task.CompletedTask; }
        public Task<IReadOnlyList<float[]>> EmbedAsync(IReadOnlyList<string> texts, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<IReadOnlyList<EduPlatform.Shared.Ai.AiSearchHit>> SearchAsync(string query, int take, IReadOnlyList<string>? topicIds, IReadOnlyList<string>? documentIds, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<JsonElement> ConvertDocumentAsync(Stream file, string fileName, string? contentType, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<byte[]> SpeakAsync(IReadOnlyList<EduPlatform.Shared.Ai.AiSpeechSegment> segments, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<EduPlatform.Shared.Ai.AiModerationResult> ModerateAsync(string text, CancellationToken cancellationToken) => throw new NotSupportedException();
    }

    // ADR-005 A3: the search index follows what is published; this service is the source of truth.
    [Fact]
    public async Task Published_lesson_pages_are_kept_in_the_search_index_and_nothing_else_is()
    {
        var admin = Client("SystemAdmin");
        var (questionId, _) = await PublishedQuestionAsync(admin, "İndekse girmeyen soru");
        var created = await Json(await admin.PostAsJsonAsync("/api/content/v1/items", new
        {
            libraryId = ContentSeed.EduivmeLibraryId, type = "Lesson", title = "Kesirlerde toplama", schemaVersion = 1, classification = Placed(),
            body = new { blocks = new object[] { new { id = "b1", type = "text", content = new { type = "doc", content = new object[] {
                new { type = "heading", attrs = new { level = 3 }, content = new[] { new { type = "text", text = "Paydalar eşitse" } } },
                new { type = "paragraph", content = new object[] { new { type = "text", text = "Paylar toplanır: " }, new { type = "inlineMath", attrs = new { latex = "\\frac{1}{4}+\\frac{2}{4}" } } } } } } },
                new { id = "b2", type = "content", contentId = questionId, versionNo = 1 } } }
        }), HttpStatusCode.Created);
        var lessonId = created.GetProperty("id").GetGuid();
        var draft = await Json(await admin.PostAsJsonAsync("/api/content/v1/items", new
        {
            libraryId = ContentSeed.EduivmeLibraryId, type = "Lesson", title = "Taslak ders", schemaVersion = 1, classification = Placed(),
            body = new { blocks = new object[] { new { id = "b1", type = "text", content = Doc("Yayımlanmadı.") } } }
        }), HttpStatusCode.Created);

        var index = new FakeIndex();
        index.Held["content-" + Guid.NewGuid().ToString("N")] = ("eski@1", null, "Artık yayında olmayan ders");
        index.Held["learning-ozet-1"] = ("1", null, "Başka bir servisin belgesi");
        async Task<Content.API.SearchIndexResult> SyncAsync()
        {
            await using var scope = _factory.Services.CreateAsyncScope();
            return await new Content.API.SearchIndexSync(scope.ServiceProvider.GetRequiredService<ContentDbContext>(), index,
                Microsoft.Extensions.Logging.Abstractions.NullLogger<Content.API.SearchIndexSync>.Instance).RunOnceAsync(CancellationToken.None);
        }

        // Nothing published yet: only the stale document of this service goes; another owner's document stays.
        var first = await SyncAsync();
        Assert.Equal(1, first.Removed);
        Assert.Contains("learning-ozet-1", index.Held.Keys);
        Assert.DoesNotContain(index.Held.Values, document => document.Version == "eski@1");
        Assert.DoesNotContain(Content.API.SearchIndexSync.DocumentId(lessonId), index.Held.Keys);

        var revision = created.GetProperty("revision").GetInt32();
        // The writer cannot approve their own version: another admin does.
        var other = Client("SystemAdmin");
        foreach (var action in new[] { "submit", "approve", "publish" })
            revision = (await Json(await (action == "approve" ? other : admin).PostAsJsonAsync($"/api/content/v1/items/{lessonId}/actions/{action}", new { revision }), HttpStatusCode.OK))
                .GetProperty("revision").GetInt32();
        var second = await SyncAsync();
        Assert.True(second.Indexed >= 1);
        Assert.Equal(0, second.Removed);
        var held = index.Held[Content.API.SearchIndexSync.DocumentId(lessonId)];
        Assert.Equal(($"{lessonId:N}@1", FakeCurriculum.Topic.ToString()), (held.Version, held.TopicId));
        Assert.Equal("# Kesirlerde toplama\n\n## Paydalar eşitse\n\nPaylar toplanır: $\\frac{1}{4}+\\frac{2}{4}$\n", held.Text);
        // The embedded question, its answer and the unpublished page are not in the index.
        Assert.DoesNotContain(index.Held.Keys, key => key.Contains(questionId.ToString("N")) || key.Contains(draft.GetProperty("id").GetGuid().ToString("N")));

        var third = await SyncAsync();
        Assert.Equal((0, 0), (third.Indexed, third.Removed));
        Assert.True(third.Unchanged >= 1);
    }

    private async Task<(Guid Id, int Version)> PublishedQuestionAsync(HttpClient author, string title)
    {
        var created = await Json(await author.PostAsJsonAsync("/api/content/v1/items", new
        {
            libraryId = ContentSeed.EduivmeLibraryId, type = "Question", title, schemaVersion = 1, body = QuestionJson("3/4", "2/6"), classification = Placed()
        }), HttpStatusCode.Created);
        var id = created.GetProperty("id").GetGuid();
        var revision = created.GetProperty("revision").GetInt32();
        foreach (var action in new[] { "submit", "approve", "publish" })
            revision = (await Json(await (action == "approve" ? Client("SystemAdmin") : author).PostAsJsonAsync($"/api/content/v1/items/{id}/actions/{action}", new { revision }), HttpStatusCode.OK))
                .GetProperty("revision").GetInt32();
        return (id, 1);
    }

    [Fact]
    public async Task A_mock_exam_is_built_from_a_template_and_the_pool_goes_to_review_only_with_published_questions_and_prints_without_answers()
    {
        var admin = Client("SystemAdmin");
        var template = await Json(await admin.PostAsJsonAsync("/api/content/v1/templates", new
        {
            code = "lgs-deneme", name = "LGS denemesi", examCode = "lgs", timeLimitMinutes = 80, wrongPenalty = 1.0 / 3,
            sections = new[] { new { title = "Matematik", lessonId = FakeCurriculum.Lesson, questionCount = 2 } }
        }), HttpStatusCode.Created);
        Assert.Equal("LGS", template.GetProperty("examCode").GetString());
        Assert.Equal(2, template.GetProperty("questionCount").GetInt32());
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsJsonAsync("/api/content/v1/templates", new
        {
            code = "lgs-deneme", name = "Yine", wrongPenalty = 0, sections = new[] { new { title = "M", lessonId = FakeCurriculum.Lesson, questionCount = 1 } }
        })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Client("Staff", "Permissions.Content.Author").PostAsJsonAsync("/api/content/v1/templates", new
        {
            code = "x1", name = "X", wrongPenalty = 0, sections = new[] { new { title = "M", lessonId = FakeCurriculum.Lesson, questionCount = 1 } }
        })).StatusCode);

        var draftOnly = await Json(await admin.PostAsJsonAsync("/api/content/v1/items", new
        {
            libraryId = ContentSeed.EduivmeLibraryId, type = "Question", title = "Taslak", schemaVersion = 1, body = QuestionJson("a", "b"), classification = Placed()
        }), HttpStatusCode.Created);
        var q1 = await PublishedQuestionAsync(admin, "Havuz 1");
        var q2 = await PublishedQuestionAsync(admin, "Havuz 2");
        var q3 = await PublishedQuestionAsync(admin, "Havuz 3");

        var pick = await Json(await admin.PostAsJsonAsync("/api/content/v1/assemblies/pick", new
        {
            sections = new[] { new { key = "mat", lessonId = FakeCurriculum.Lesson, count = 2, difficulties = new[] { 0, 2 } } },
            excludeIds = new[] { q3.Id }, seed = 7
        }), HttpStatusCode.OK);
        var picked = pick.GetProperty("sections")[0];
        Assert.Equal(0, picked.GetProperty("shortage").GetInt32());
        var pickedIds = picked.GetProperty("items").EnumerateArray().Select(x => x.GetProperty("contentId").GetGuid()).ToHashSet();
        Assert.Equal(new HashSet<Guid> { q1.Id, q2.Id }, pickedIds);
        var again = await Json(await admin.PostAsJsonAsync("/api/content/v1/assemblies/pick", new
        {
            sections = new[] { new { key = "mat", lessonId = FakeCurriculum.Lesson, count = 5 } }, seed = 7
        }), HttpStatusCode.OK);
        Assert.Equal(2, again.GetProperty("sections")[0].GetProperty("shortage").GetInt32());

        object Form(params (Guid Id, int Version)[] items) => new
        {
            kind = "mockExam", templateId = template.GetProperty("id").GetGuid(), timeLimitMinutes = 80,
            settings = new { wrongPenalty = 1.0 / 3, shuffleItems = false, shuffleChoices = true, showResults = "afterClose" },
            sections = new[] { new { id = "mat", title = "Matematik", lessonId = FakeCurriculum.Lesson, items = items.Select(i => new { contentId = i.Id, versionNo = i.Version }).ToArray() } }
        };
        var form = await Json(await admin.PostAsJsonAsync("/api/content/v1/items", new
        {
            libraryId = ContentSeed.EduivmeLibraryId, type = "AssessmentForm", title = "LGS denemesi 1", schemaVersion = 1,
            body = Form(q1, (draftOnly.GetProperty("id").GetGuid(), 1)), classification = Placed()
        }), HttpStatusCode.Created);
        var formId = form.GetProperty("id").GetGuid();
        var revision = form.GetProperty("revision").GetInt32();

        var broken = await admin.PutAsJsonAsync($"/api/content/v1/items/{formId}/draft", new { revision, schemaVersion = 1, body = Form(q1, q1) });
        Assert.Equal(HttpStatusCode.BadRequest, broken.StatusCode);
        Assert.Contains("Assessment.ItemRepeated", await broken.Content.ReadAsStringAsync());

        var early = await admin.PostAsJsonAsync($"/api/content/v1/items/{formId}/actions/submit", new { revision });
        Assert.Equal(HttpStatusCode.BadRequest, early.StatusCode);
        Assert.Contains("Assessment.ItemNotPublished", await early.Content.ReadAsStringAsync());

        revision = (await Json(await admin.PutAsJsonAsync($"/api/content/v1/items/{formId}/draft", new { revision, schemaVersion = 1, body = Form(q1, q2) }), HttpStatusCode.OK))
            .GetProperty("revision").GetInt32();
        revision = (await Json(await admin.PostAsJsonAsync($"/api/content/v1/items/{formId}/actions/submit", new { revision }), HttpStatusCode.OK)).GetProperty("revision").GetInt32();

        var booklet = await Json(await admin.GetAsync($"/api/content/v1/items/{formId}/booklet"), HttpStatusCode.OK);
        Assert.Equal(2, booklet.GetProperty("items").GetArrayLength());
        Assert.Equal(0, booklet.GetProperty("missing").GetArrayLength());
        Assert.DoesNotContain("\"correct\"", booklet.GetProperty("items")[0].GetProperty("body").GetRawText());
        var key = await Json(await admin.GetAsync($"/api/content/v1/items/{formId}/booklet?withAnswers=true"), HttpStatusCode.OK);
        Assert.Contains("\"correct\"", key.GetProperty("items")[0].GetProperty("body").GetRawText());
        Assert.Equal(HttpStatusCode.NotFound, (await admin.GetAsync($"/api/content/v1/items/{q1.Id}/booklet")).StatusCode);
    }

    private static object Doc(string text) => new { type = "doc", content = new[] { new { type = "paragraph", content = new[] { new { type = "text", text } } } } };

    private static object QuestionJson(params string[] choices) => new
    {
        stem = Doc("1/2 + 1/4 = ?"),
        parts = new[]
        {
            new
            {
                id = "a", points = 1,
                interaction = new { type = "single", correct = "c0", choices = choices.Select((text, i) => new { id = $"c{i}", content = Doc(text) }).ToArray() }
            }
        }
    };

    private static object Placed(Guid? outcome = null, Guid? topic = null) => new
    {
        examCodes = new[] { "LGS" }, grade = 6,
        lessonId = FakeCurriculum.Lesson, unitId = FakeCurriculum.Unit, topicId = topic ?? FakeCurriculum.Topic,
        outcomes = new[] { new { nodeId = outcome ?? FakeCurriculum.Outcome, role = "Primary" } },
        difficulty = 2, bloom = "Apply", purpose = "Practice"
    };

    private static int Choices(JsonElement body) =>
        body.GetProperty("parts")[0].GetProperty("interaction").GetProperty("choices").GetArrayLength();

    [Fact]
    public async Task A_question_needs_a_lesson_a_body_that_fits_the_schema_and_nothing_missing_before_review()
    {
        var admin = Client("SystemAdmin");

        var noLesson = await admin.PostAsJsonAsync("/api/content/v1/items", new
        {
            libraryId = ContentSeed.EduivmeLibraryId, type = "Question", title = "x", schemaVersion = 1, body = QuestionJson("a", "b")
        });
        Assert.Contains("Content.LessonRequired", await noLesson.Content.ReadAsStringAsync());

        var broken = await admin.PostAsJsonAsync("/api/content/v1/items", new
        {
            libraryId = ContentSeed.EduivmeLibraryId, type = "Question", title = "x", schemaVersion = 1,
            body = new { stem = new { type = "doc", content = new[] { new { type = "iframe" } } }, parts = Array.Empty<object>() },
            classification = Placed()
        });
        var rejected = await Json(broken, HttpStatusCode.BadRequest);
        Assert.Equal("Content.BodyStructure", rejected.GetProperty("code").GetString());
        var issue = Assert.Single(rejected.GetProperty("issues").EnumerateArray());
        Assert.Equal("$.stem.content[0]", issue.GetProperty("path").GetString());

        var draft = await Json(await admin.PostAsJsonAsync("/api/content/v1/items", new
        {
            libraryId = ContentSeed.EduivmeLibraryId, type = "Question", title = "Yarım soru", schemaVersion = 1,
            body = new { stem = Doc("Soru"), parts = new[] { new { id = "a", points = 1, interaction = new { type = "single", choices = Array.Empty<object>() } } } },
            classification = new { lessonId = FakeCurriculum.Lesson }
        }), HttpStatusCode.Created);
        var codes = draft.GetProperty("reviewIssues").EnumerateArray().Select(item => item.GetProperty("code").GetString()).ToArray();
        Assert.Contains("Question.CorrectMissing", codes);
        Assert.Contains("Classification.PrimaryOutcomeMissing", codes);

        var id = draft.GetProperty("id").GetGuid();
        var submit = await admin.PostAsJsonAsync($"/api/content/v1/items/{id}/actions/submit", new { revision = draft.GetProperty("revision").GetInt32() });
        var notReady = await Json(submit, HttpStatusCode.BadRequest);
        Assert.Equal("Content.NotReadyForReview", notReady.GetProperty("code").GetString());

        var classified = await Json(await admin.PutAsJsonAsync($"/api/content/v1/items/{id}/classification", new
        {
            revision = draft.GetProperty("revision").GetInt32(), classification = Placed()
        }), HttpStatusCode.OK);
        Assert.Equal(6, classified.GetProperty("classification").GetProperty("classification").GetProperty("grade").GetInt32());
        Assert.DoesNotContain(classified.GetProperty("reviewIssues").EnumerateArray(),
            item => item.GetProperty("code").GetString()!.StartsWith("Classification.", StringComparison.Ordinal));
    }

    [Fact]
    public async Task The_place_is_checked_with_curriculum_service_and_a_passive_outcome_keeps_the_question_out_of_review()
    {
        var admin = Client("SystemAdmin");

        var wrong = await Json(await admin.PostAsJsonAsync("/api/content/v1/items", new
        {
            libraryId = ContentSeed.EduivmeLibraryId, type = "Question", title = "Yanlış yer", schemaVersion = 1, body = QuestionJson("a", "b"),
            classification = Placed(topic: FakeCurriculum.OtherLessonTopic)
        }), HttpStatusCode.BadRequest);
        Assert.Equal("Content.PlacementInvalid", wrong.GetProperty("code").GetString());
        Assert.Equal("classification.topic", Assert.Single(wrong.GetProperty("issues").EnumerateArray()).GetProperty("path").GetString());

        var created = await Json(await admin.PostAsJsonAsync("/api/content/v1/items", new
        {
            libraryId = ContentSeed.EduivmeLibraryId, type = "Question", title = "Arşivlenmiş kazanım", schemaVersion = 1, body = QuestionJson("a", "b"),
            classification = Placed(outcome: FakeCurriculum.ArchivedOutcome)
        }), HttpStatusCode.Created);
        Assert.Contains(created.GetProperty("reviewIssues").EnumerateArray(), issue => issue.GetProperty("code").GetString() == "Curriculum.OutcomeArchived");
        var id = created.GetProperty("id").GetGuid();
        var submit = await Json(await admin.PostAsJsonAsync($"/api/content/v1/items/{id}/actions/submit",
            new { revision = created.GetProperty("revision").GetInt32() }), HttpStatusCode.BadRequest);
        Assert.Equal("Content.NotReadyForReview", submit.GetProperty("code").GetString());

        var listed = await Json(await admin.GetAsync($"/api/content/v1/items?outcomeId={FakeCurriculum.ArchivedOutcome}"), HttpStatusCode.OK);
        Assert.Equal(id, Assert.Single(listed.GetProperty("items").EnumerateArray()).GetProperty("id").GetGuid());
    }

    [Fact]
    public async Task When_curriculum_service_is_away_the_place_waits_but_the_item_still_opens()
    {
        var admin = Client("SystemAdmin");
        var created = await Json(await admin.PostAsJsonAsync("/api/content/v1/items", new
        {
            libraryId = ContentSeed.EduivmeLibraryId, type = "Question", title = "Bekleyen yer", schemaVersion = 1, body = QuestionJson("a", "b"),
            classification = Placed()
        }), HttpStatusCode.Created);
        var id = created.GetProperty("id").GetGuid();

        _curriculum.Away = true;
        try
        {
            var classify = await admin.PutAsJsonAsync($"/api/content/v1/items/{id}/classification",
                new { revision = created.GetProperty("revision").GetInt32(), classification = Placed() });
            Assert.Equal(HttpStatusCode.ServiceUnavailable, classify.StatusCode);
            Assert.Contains("Curriculum.Unavailable", await classify.Content.ReadAsStringAsync());

            var opened = await Json(await admin.GetAsync($"/api/content/v1/items/{id}"), HttpStatusCode.OK);
            Assert.True(opened.GetProperty("classification").GetProperty("curriculumUnavailable").GetBoolean());
            Assert.Equal(FakeCurriculum.Topic, opened.GetProperty("classification").GetProperty("classification").GetProperty("topicId").GetGuid());
        }
        finally
        {
            _curriculum.Away = false;
        }
    }

    /// <summary>curriculum-service as the content service sees it: a small tree with one archived outcome.</summary>
    private sealed class FakeCurriculum : ICurriculumDirectory
    {
        public static readonly Guid Lesson = Guid.Parse("7a0c0000-0000-4000-8000-000000000001");
        public static readonly Guid Unit = Guid.Parse("7a0c0000-0000-4000-8000-000000000002");
        public static readonly Guid Topic = Guid.Parse("7a0c0000-0000-4000-8000-000000000003");
        public static readonly Guid Outcome = Guid.Parse("7a0c0000-0000-4000-8000-000000000004");
        public static readonly Guid ArchivedOutcome = Guid.Parse("7a0c0000-0000-4000-8000-000000000005");
        public static readonly Guid OtherLessonTopic = Guid.Parse("7a0c0000-0000-4000-8000-000000000006");

        public volatile bool Away;

        private static readonly Dictionary<Guid, CurriculumNode> Nodes = new()
        {
            [Lesson] = new(Lesson, "lesson", null, "Matematik", true, "Matematik", Lesson, 6, "LGS", null),
            [Unit] = new(Unit, "unit", null, "Kesirlerle işlemler", true, "Matematik › Kesirlerle işlemler", Lesson, 6, "LGS", null),
            [Topic] = new(Topic, "topic", null, "Kesirlerle toplama", true, "Matematik › Kesirlerle işlemler › Kesirlerle toplama", Lesson, 6, "LGS", null),
            [Outcome] = new(Outcome, "outcome", "M.6.1.3.2", "Kesirlerle toplama yapar.", true, "M.6.1.3.2", null, null, null, null),
            [ArchivedOutcome] = new(ArchivedOutcome, "outcome", "M.6.1.3.9", "Eski kazanım.", false, "M.6.1.3.9", null, null, null, null),
            [OtherLessonTopic] = new(OtherLessonTopic, "topic", null, "Cümlenin öğeleri", true, "Türkçe › Cümle › Cümlenin öğeleri", Guid.NewGuid(), 8, "LGS", null)
        };

        public Task<IReadOnlyDictionary<Guid, CurriculumNode>> ResolveAsync(IEnumerable<Guid> ids, CancellationToken cancellationToken)
        {
            if (Away) throw new CurriculumUnavailableException();
            IReadOnlyDictionary<Guid, CurriculumNode> found = ids.Distinct().Where(Nodes.ContainsKey).ToDictionary(id => id, id => Nodes[id]);
            return Task.FromResult(found);
        }

        public Task<PlacementCheck> CheckAsync(ContentClassification classification, CancellationToken cancellationToken)
        {
            if (Away) throw new CurriculumUnavailableException();
            var issues = new List<PlacementIssue>();
            if (classification.TopicId is { } topic && (!Nodes.TryGetValue(topic, out var node) || node.LessonId != classification.LessonId))
                issues.Add(new PlacementIssue("topic", "Curriculum.TopicNotInLesson", "Konu seçilen derste değil.", true));
            for (var i = 0; i < classification.Outcomes.Count; i++)
                if (Nodes.TryGetValue(classification.Outcomes[i].NodeId, out var outcome) && !outcome.IsActive)
                    issues.Add(new PlacementIssue($"outcomes[{i}]", "Curriculum.OutcomeArchived", $"{outcome.Code} kazanımı arşivlenmiş.", false));
            var nodes = classification.NodeIds.Where(Nodes.ContainsKey).Select(id => Nodes[id]).ToArray();
            return Task.FromResult(new PlacementCheck(issues.All(issue => !issue.Blocking), issues, nodes));
        }

        public Task<IReadOnlyList<CurriculumExamOption>> ExamsAsync(CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<CurriculumExamOption>>([new("LGS", "Liselere Geçiş Sistemi")]);

        public Task<IReadOnlyList<CurriculumLessonOption>> LessonsAsync(string? examCode, int? grade, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<CurriculumLessonOption>>(examCode is null or "LGS" ? [new(Lesson, "Matematik", 6, "LGS")] : []);

        public Task<CurriculumLessonTree?> LessonTreeAsync(Guid lessonId, CancellationToken cancellationToken) =>
            Task.FromResult(lessonId != Lesson ? null : new CurriculumLessonTree(new(Lesson, "Matematik", 6, "LGS"),
                [new(Unit, "Kesirlerle işlemler", 1)], [new(Topic, Unit, null, "Kesirlerle toplama", 1)],
                [new(Outcome, "M.6.1.3.2", "Kesirlerle toplama yapar.", null, [Topic])]));

        public Task<IReadOnlyDictionary<string, Guid>> OutcomeCodesAsync(Guid lessonId, CancellationToken cancellationToken)
        {
            if (Away) throw new CurriculumUnavailableException();
            IReadOnlyDictionary<string, Guid> codes = lessonId == Lesson
                ? new Dictionary<string, Guid>(StringComparer.OrdinalIgnoreCase) { ["M.6.1.3.2"] = Outcome }
                : new Dictionary<string, Guid>();
            return Task.FromResult(codes);
        }
    }
}
