using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using Content.Infrastructure;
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
            [new Claim("sub", Guid.NewGuid().ToString()), new Claim("email", "yazar@example.invalid"), new Claim(ClaimTypes.Role, role)],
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
            body = new { stem = "1/2 + 1/4 = ?", choices = new[] { "3/4", "2/6" } }
        }), HttpStatusCode.Created);
        var id = created.GetProperty("id").GetGuid();
        Assert.Equal("Draft", created.GetProperty("working").GetProperty("version").GetProperty("status").GetString());
        Assert.Equal("eduivme özgün", created.GetProperty("license").GetString());
        var revision = created.GetProperty("revision").GetInt32();

        var edited = await Json(await admin.PutAsJsonAsync($"/api/content/v1/items/{id}/draft", new
        {
            revision, schemaVersion = 1, body = new { stem = "1/2 + 1/4 = ?", choices = new[] { "3/4", "2/6", "1/8" } }
        }), HttpStatusCode.OK);
        Assert.Equal(3, edited.GetProperty("working").GetProperty("body").GetProperty("choices").GetArrayLength());
        revision = edited.GetProperty("revision").GetInt32();

        var stale = await admin.PutAsJsonAsync($"/api/content/v1/items/{id}/draft", new { revision = revision - 1, schemaVersion = 1, body = new { stem = "x" } });
        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);

        foreach (var action in new[] { "submit", "approve", "publish" })
            revision = (await Json(await admin.PostAsJsonAsync($"/api/content/v1/items/{id}/actions/{action}", new { revision }), HttpStatusCode.OK))
                .GetProperty("revision").GetInt32();

        var draft = await Json(await admin.PostAsJsonAsync($"/api/content/v1/items/{id}/actions/new-draft", new { revision }), HttpStatusCode.OK);
        Assert.Equal(1, draft.GetProperty("publishedVersionNo").GetInt32());
        Assert.Equal(2, draft.GetProperty("working").GetProperty("version").GetProperty("versionNo").GetInt32());
        Assert.Equal(2, draft.GetProperty("versions").GetArrayLength());

        var first = await Json(await admin.GetAsync($"/api/content/v1/items/{id}/versions/1"), HttpStatusCode.OK);
        Assert.Equal("Published", first.GetProperty("version").GetProperty("status").GetString());
        Assert.Equal(3, first.GetProperty("body").GetProperty("choices").GetArrayLength());

        var list = await Json(await admin.GetAsync("/api/content/v1/items?type=Question&status=Draft&search=kesir"), HttpStatusCode.OK);
        var row = Assert.Single(list.GetProperty("items").EnumerateArray());
        Assert.Equal(2, row.GetProperty("latestVersionNo").GetInt32());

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
            libraryId = Guid.NewGuid(), type = "Question", title = "x", schemaVersion = 1, body = new { stem = "x" }
        });
        Assert.Contains("Content.LibraryNotFound", await missingLibrary.Content.ReadAsStringAsync());

        var created = await Json(await admin.PostAsJsonAsync("/api/content/v1/items", new
        {
            libraryId = ContentSeed.EduivmeLibraryId, type = "Stimulus", title = "Okuma metni", schemaVersion = 1, body = new { text = "..." }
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
            libraryId = ContentSeed.EduivmeLibraryId, type = "Question", title = "Tek açık sürüm", schemaVersion = 1, body = new { stem = "x" }
        }), HttpStatusCode.Created);
        var id = created.GetProperty("id").GetGuid();

        await using var db = new ContentDbContext(new DbContextOptionsBuilder<ContentDbContext>().UseContentDatabase(_postgres.ConnectionString).Options);
        var error = await Assert.ThrowsAnyAsync<Exception>(() => db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO content.versions ("Id", "ContentItemId", "VersionNo", "SchemaVersion", "Body", "ContentHash", "Status", "CreatedBy", "CreatedAt")
            VALUES ({Guid.NewGuid()}, {id}, 2, 1, CAST({"{}"} AS jsonb), {new string('0', 64)}, 'Draft', {Guid.NewGuid()}, now())
            """));
        Assert.Contains("ux_versions_one_open", error.ToString());
    }
}
