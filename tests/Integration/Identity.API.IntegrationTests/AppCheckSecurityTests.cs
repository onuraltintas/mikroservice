using System.Net;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text.Json;
using FluentAssertions;
using Identity.API.Security;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace Identity.API.IntegrationTests;

// The maxkoç mobile app signs in with Firebase App Check instead of the web CAPTCHA.
public sealed class AppCheckSecurityTests
{
    private const string Project = "1234567890", App = "1:1234567890:android:abc123";
    private static readonly DateTimeOffset Now = new(2026, 12, 17, 12, 0, 0, TimeSpan.Zero);
    private static readonly RSA Key = RSA.Create(2048), OtherKey = RSA.Create(2048);

    [Fact]
    public async Task AcceptsOnlyAValidTokenOfTheConfiguredApp()
    {
        var verifier = Verifier(new KeyServer());
        (await verifier.VerifyAsync(Token(), default)).Should().BeTrue();

        foreach (var bad in new[]
        {
            Token(key: OtherKey), Token(issuer: "https://firebaseappcheck.googleapis.com/999"), Token(audience: "projects/999"),
            Token(app: "1:1234567890:android:other"), Token(expires: Now.AddSeconds(-1)), Token(type: "at+jwt"), Unsigned(), "not-a-token", "", new string('a', 5000)
        })
            (await verifier.VerifyAsync(bad, default)).Should().BeFalse(bad[..Math.Min(40, bad.Length)]);
    }

    [Fact]
    public async Task KeysAreReused_AndAnUnknownKeyCannotFloodFirebase()
    {
        var server = new KeyServer(); var clock = new Clock(); var verifier = Verifier(server, clock);
        await verifier.VerifyAsync(Token(), default); await verifier.VerifyAsync(Token(), default);
        server.Calls.Should().Be(1);
        for (var i = 0; i < 3; i++) (await verifier.VerifyAsync(Token(keyId: "unknown"), default)).Should().BeFalse();
        server.Calls.Should().Be(1);
        clock.Value = Now.AddMinutes(6);
        (await verifier.VerifyAsync(Token(keyId: "unknown"), default)).Should().BeFalse();
        server.Calls.Should().Be(2);
        // Firebase is down when the keys are due: the ones already loaded still work.
        server.Down = true; clock.Value = Now.AddHours(7);
        (await verifier.VerifyAsync(Token(expires: Now.AddHours(8)), default)).Should().BeTrue();
    }

    [Fact]
    public async Task RefusesWhenKeysCannotBeLoadedOrTheCheckIsOff()
    {
        (await Verifier(new KeyServer { Down = true }).VerifyAsync(Token(), default)).Should().BeFalse();
        (await Verifier(new KeyServer(), options: new AppCheckOptions()).VerifyAsync(Token(), default)).Should().BeFalse();
    }

    [Theory]
    [InlineData("/api/auth/coaching/login", true, 200)]
    [InlineData("/api/auth/forgot-password", true, 200)]
    [InlineData("/api/auth/coaching/login", false, 403)]
    // The maxkampüs guardian app (18.12.2026).
    [InlineData("/api/auth/course-management/login", true, 200)]
    [InlineData("/api/auth/course-management/register", true, 403)]
    // The app's proof opens nothing else.
    [InlineData("/api/auth/login", true, 403)]
    [InlineData("/api/auth/staff/login", true, 403)]
    [InlineData("/api/auth/coaching/register/student", true, 403)]
    public async Task AnAppTokenIsJudgedAlone_AndOnlyForTheAppsCalls(string path, bool valid, int expected)
    {
        // The web verifier would accept: it must not rescue a refused app token.
        var (status, captcha) = await SendAsync(path, new FixedAppCheck(valid), appToken: "app-token");
        status.Should().Be(expected); captcha.Calls.Should().Be(0);
    }

    [Fact]
    public async Task WithoutAnAppTokenTheWebCaptchaStillDecides()
    {
        var (status, captcha) = await SendAsync("/api/auth/coaching/login", new FixedAppCheck(true), appToken: null, captchaAccepts: false);
        status.Should().Be(403); captcha.Calls.Should().Be(1);
    }

    [Fact]
    public void SettingsMustNameTheProjectAndItsApps()
    {
        new AppCheckOptions().Validate().Enabled.Should().BeFalse();
        Options().Validate().AppIds.Should().Equal(App);
        foreach (var bad in new[] { Options() with { ProjectNumber = "maxkoc" }, Options() with { AppIds = [] }, Options() with { AppIds = ["1:999:android:abc"] } })
            bad.Invoking(x => x.Validate()).Should().Throw<InvalidOperationException>();
    }

    private static async Task<(int Status, CountingCaptcha Captcha)> SendAsync(string path, IAppCheckVerifier appCheck, string? appToken, bool captchaAccepts = true)
    {
        var captcha = new CountingCaptcha(captchaAccepts);
        var context = new DefaultHttpContext(); context.Request.Method = "POST"; context.Request.Path = path;
        if (appToken is not null) context.Request.Headers[AuthRecaptchaMiddleware.AppCheckHeaderName] = appToken;
        await new AuthRecaptchaMiddleware(_ => Task.CompletedTask, captcha, NullLogger<AuthRecaptchaMiddleware>.Instance, appCheck).InvokeAsync(context);
        return (context.Response.StatusCode, captcha);
    }

    private static AppCheckOptions Options() => new() { Enabled = true, ProjectNumber = Project, AppIds = [App] };

    private static FirebaseAppCheckVerifier Verifier(KeyServer server, Clock? clock = null, AppCheckOptions? options = null) =>
        new(new HttpClient(server) { BaseAddress = new Uri("https://firebaseappcheck.googleapis.com/") }, options ?? Options(), clock ?? new Clock(),
            NullLogger<FirebaseAppCheckVerifier>.Instance);

    private static string Token(RSA? key = null, string? issuer = null, string? audience = null, string app = App, DateTimeOffset? expires = null,
        string type = "JWT", string keyId = "k1") => new JsonWebTokenHandler { SetDefaultTimesOnTokenCreation = false }.CreateToken(new SecurityTokenDescriptor
        {
            Issuer = issuer ?? $"https://firebaseappcheck.googleapis.com/{Project}",
            Audiences = { audience ?? $"projects/{Project}", "projects/maxkoc" },
            Subject = new ClaimsIdentity([new Claim("sub", app)]),
            IssuedAt = Now.UtcDateTime.AddMinutes(-5), Expires = (expires ?? Now.AddHours(1)).UtcDateTime, TokenType = type,
            SigningCredentials = new SigningCredentials(new RsaSecurityKey(key ?? Key) { KeyId = keyId }, SecurityAlgorithms.RsaSha256)
        });

    private static string Unsigned()
    {
        var parts = Token().Split('.');
        return $"{Base64UrlEncoder.Encode("""{"alg":"none","typ":"JWT","kid":"k1"}""")}.{parts[1]}.";
    }

    private sealed class KeyServer : HttpMessageHandler
    {
        public int Calls { get; private set; }
        public bool Down { get; set; }
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Calls++;
            request.RequestUri!.AbsolutePath.Should().Be("/v1/jwks");
            if (Down) throw new HttpRequestException("down");
            var key = Key.ExportParameters(false);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(JsonSerializer.Serialize(new { keys = new[] { new { kty = "RSA", use = "sig", alg = "RS256", kid = "k1",
                    n = Base64UrlEncoder.Encode(key.Modulus), e = Base64UrlEncoder.Encode(key.Exponent) } } }))
            });
        }
    }

    private sealed class Clock : TimeProvider { public DateTimeOffset Value { get; set; } = Now; public override DateTimeOffset GetUtcNow() => Value; }
    private sealed class FixedAppCheck(bool valid) : IAppCheckVerifier { public Task<bool> VerifyAsync(string token, CancellationToken cancellationToken) => Task.FromResult(valid); }
    private sealed class CountingCaptcha(bool accepts) : IAuthRecaptchaVerifier
    {
        public int Calls { get; private set; }
        public Task<bool> VerifyAsync(string? token, string action, CancellationToken cancellationToken) { Calls++; return Task.FromResult(accepts); }
    }
}
