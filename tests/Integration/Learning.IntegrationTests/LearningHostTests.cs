using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Claims;
using System.Text;
using Learning.Infrastructure;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using Shared.IntegrationTests.Fixtures;

namespace Learning.IntegrationTests;

/// <summary>The real maxöğren host on a real PostgreSQL with the migrated schema.</summary>
public sealed class LearningHostTests : IAsyncLifetime
{
    internal const string Secret = "learning-tests-secret-0123456789-abcdefghijklmnopqrstuvwxyz";
    internal const string Issuer = "eduplatform.identity";
    internal const string Audience = "eduplatform.api";
    internal const string ServiceKey = "learning-tests-internal-service-key-0123456789";
    private readonly PostgresFixture _postgres = new();
    private WebApplicationFactory<Program> _factory = null!;

    private LearningDbContext Db() =>
        new(new DbContextOptionsBuilder<LearningDbContext>().UseLearningDatabase(_postgres.ConnectionString).Options);

    public async Task InitializeAsync()
    {
        await _postgres.InitializeAsync();
        await using (var db = Db())
        {
            await db.Database.MigrateAsync();
        }

        _factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Testing");
            builder.UseSetting("LEARNING_CONNECTION_STRING", _postgres.ConnectionString);
            builder.UseSetting("JWT_SECRET", Secret);
            builder.UseSetting("JWT_ISSUER", Issuer);
            builder.UseSetting("JWT_AUDIENCE", Audience);
            builder.UseSetting("JWT_KEY_ID", "tests");
            builder.UseSetting("AllowedHosts", "*");
            builder.UseSetting("Learning:Reminders", "false");
            builder.UseSetting("Learning:LibrarySync", "false");
            builder.UseSetting("INTERNAL_SERVICE_API_KEY", ServiceKey);
            builder.ConfigureTestServices(WaitForTheBus);
        });
    }

    /// <summary>
    /// The host waits until the bus has started. Without it a short test stops the host while the in-memory bus is still
    /// starting its endpoints, and MassTransit throws a NullReferenceException from ReceiveEndpoint.Stop (the test itself
    /// had passed; its disposal failed, now and then, in CI).
    /// </summary>
    internal static void WaitForTheBus(IServiceCollection services) =>
        services.Configure<MassTransit.MassTransitHostOptions>(options => options.WaitUntilStarted = true);

    /// <summary>
    /// Stops the host. MassTransit 8 can still throw a NullReferenceException from ReceiveEndpoint.Stop while it tears down an
    /// in-memory endpoint that never finished starting (seen again on 10.12.2026 despite WaitUntilStarted). The test's own
    /// assertions have run by then, so only that one known shutdown fault is ignored; any other exception still fails.
    /// </summary>
    internal static async Task StopHost(WebApplicationFactory<Program> factory)
    {
        try { await factory.DisposeAsync(); }
        catch (NullReferenceException e) when (e.StackTrace?.Contains("MassTransit.Transports.ReceiveEndpoint.Stop", StringComparison.Ordinal) == true) { }
    }

    public async Task DisposeAsync()
    {
        await StopHost(_factory);
        await _postgres.DisposeAsync();
    }

    internal static string Token(params Claim[] claims)
    {
        var key = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(Secret)) { KeyId = "tests" };
        var token = new JwtSecurityToken(Issuer, Audience, claims,
            expires: DateTime.UtcNow.AddMinutes(5), signingCredentials: new SigningCredentials(key, SecurityAlgorithms.HmacSha256));
        return new JwtSecurityTokenHandler().WriteToken(token);
    }

    [Fact]
    public async Task Health_is_open_and_ready_with_the_database()
    {
        var client = _factory.CreateClient();
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/health/live")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/health/ready")).StatusCode);
    }

    [Fact]
    public async Task The_skeleton_exposes_nothing_but_its_health()
    {
        var anonymous = _factory.CreateClient();
        Assert.Equal(HttpStatusCode.NotFound, (await anonymous.GetAsync("/api/learning/v1/anything")).StatusCode);

        var signedIn = _factory.CreateClient();
        signedIn.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer",
            Token(new Claim("sub", Guid.NewGuid().ToString()), new Claim(ClaimTypes.Role, "Student"), new Claim("platform_product", "learning")));
        Assert.Equal(HttpStatusCode.NotFound, (await signedIn.GetAsync("/api/learning/v1/anything")).StatusCode);
    }
}
