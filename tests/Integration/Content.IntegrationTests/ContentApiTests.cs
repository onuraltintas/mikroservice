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
}
