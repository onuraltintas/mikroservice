using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using Curriculum.Application;
using Curriculum.Infrastructure;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.Tokens;
using Shared.IntegrationTests.Fixtures;

namespace Curriculum.IntegrationTests;

/// <summary>
/// ADR-003 B2: "Müfredat > Hedefler ve puan modelleri". The system admin manages programmes, schools and the yearly score
/// models in the curriculum service; every write takes a reason and the shown fingerprint and leaves an audit row; targets
/// are switched off, never deleted.
/// </summary>
public sealed class TargetManagementTests : IAsyncLifetime
{
    private const string Secret = "curriculum-tests-secret-0123456789-abcdefghijklmnopqrstuvwxyz";
    private const string Issuer = "eduplatform.identity";
    private const string Audience = "eduplatform.api";
    private const string ServiceKey = "curriculum-tests-internal-service-key-0123456789";
    private const string Root = "/api/curriculum/v1/management";
    private static readonly Guid Admin = Guid.NewGuid();
    private readonly PostgresFixture _postgres = new();
    private WebApplicationFactory<Program> _factory = null!;

    private sealed class Locations : ILocationDirectory
    {
        public Task<IReadOnlyList<LocationProvince>> ProvincesAsync(CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<LocationProvince>>([new("06", "ANKARA"), new("34", "İSTANBUL")]);

        public Task<IReadOnlyList<LocationDistrict>> DistrictsAsync(string provinceId, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<LocationDistrict>>(provinceId == "06" ? [new("0601", "06", "ÇANKAYA")] : []);
    }

    public async Task InitializeAsync()
    {
        await _postgres.InitializeAsync();
        await using (var db = new CurriculumDbContext(new DbContextOptionsBuilder<CurriculumDbContext>()
                         .UseCurriculumDatabase(_postgres.ConnectionString).Options))
            await db.Database.MigrateAsync();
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
            builder.ConfigureTestServices(services => services.AddSingleton<ILocationDirectory>(new Locations()));
        });
    }

    public async Task DisposeAsync()
    {
        await _factory.DisposeAsync();
        await _postgres.DisposeAsync();
    }

    private HttpClient Client(string role = "SystemAdmin")
    {
        var client = _factory.CreateClient();
        var key = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(Secret)) { KeyId = "tests" };
        var token = new JwtSecurityToken(Issuer, Audience, [new Claim("sub", Admin.ToString()), new Claim(ClaimTypes.Role, role)],
            expires: DateTime.UtcNow.AddMinutes(5), signingCredentials: new SigningCredentials(key, SecurityAlgorithms.HmacSha256));
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", new JwtSecurityTokenHandler().WriteToken(token));
        return client;
    }

    private async Task<(HttpStatusCode Status, JsonElement Body)> Send(HttpMethod method, string path, object? body = null)
    {
        using var request = new HttpRequestMessage(method, Root + path) { Content = body is null ? null : JsonContent.Create(body) };
        using var response = await Client().SendAsync(request);
        var text = await response.Content.ReadAsStringAsync();
        return (response.StatusCode, text.Length == 0 || !text.TrimStart().StartsWith('{') && !text.TrimStart().StartsWith('[')
            ? default : JsonDocument.Parse(text).RootElement.Clone());
    }

    [Fact]
    public async Task Programmes_are_added_edited_with_the_shown_fingerprint_and_switched_off_with_an_audit_trail()
    {
        Assert.Equal(HttpStatusCode.Forbidden, (await Client("Teacher").GetAsync($"{Root}/targets/programs")).StatusCode);

        var (created, program) = await Send(HttpMethod.Post, "/targets/programs", new
        {
            reason = "Kılavuzda yok, elle eklendi", universityName = "ÖRNEK ÜNİVERSİTESİ", name = "Yazılım Mühendisliği", programCode = "999001",
            programType = "Lisans", scoreType = "say", city = "ANKARA", minimumScore = 450.5m, isActive = true
        });
        Assert.Equal(HttpStatusCode.OK, created);
        var id = program.GetProperty("data").GetProperty("id").GetGuid();
        var fingerprint = program.GetProperty("fingerprint").GetString();
        Assert.Equal(("SAY", "Bachelor", "admin-manual"), (program.GetProperty("data").GetProperty("scoreType").GetString(),
            program.GetProperty("data").GetProperty("programType").GetString(), program.GetProperty("data").GetProperty("source").GetString()));

        Assert.Equal(HttpStatusCode.Conflict, (await Send(HttpMethod.Post, "/targets/programs", new
            { reason = "Aynı kodla ikinci program", universityName = "BAŞKA", name = "Program", programCode = "999001", scoreType = "SAY", isActive = true })).Status);
        Assert.Equal(HttpStatusCode.Conflict, (await Send(HttpMethod.Put, $"/targets/programs/{id}", new
            { reason = "Taban puan düzeltildi", fingerprint = "eski", minimumScore = 455m })).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await Send(HttpMethod.Put, $"/targets/programs/{id}", new { reason = "kısa", fingerprint })).Status);

        var (updated, edited) = await Send(HttpMethod.Put, $"/targets/programs/{id}", new
            { reason = "Taban puan düzeltildi", fingerprint, minimumScore = 455m, rank = 30000, year = 2025 });
        Assert.Equal(HttpStatusCode.OK, updated);
        Assert.Equal(455m, edited.GetProperty("data").GetProperty("minimumScore").GetDecimal());
        var (_, off) = await Send(HttpMethod.Patch, $"/targets/programs/{id}/status", new
            { fingerprint = edited.GetProperty("fingerprint").GetString(), isActive = false, reason = "Program kapandı" });
        Assert.False(off.GetProperty("data").GetProperty("isActive").GetBoolean());

        var (_, audit) = await Send(HttpMethod.Get, $"/targets/audit?kind=Program&entityId={id}");
        Assert.Equal(new[] { "ProgramDeactivate", "ProgramUpdate", "ProgramCreate" }, audit.EnumerateArray().Select(x => x.GetProperty("action").GetString()));
        Assert.Equal(fingerprint, audit[1].GetProperty("before").GetString());
        var (_, inactive) = await Send(HttpMethod.Get, "/targets/programs?active=false&search=yaz");
        Assert.Equal(1, inactive.GetProperty("total").GetInt32());
    }

    [Fact]
    public async Task Schools_are_placed_with_the_shared_location_directory_and_cannot_move()
    {
        Assert.Equal(HttpStatusCode.BadRequest, (await Send(HttpMethod.Post, "/targets/schools", new
            { reason = "Yeni okul eklendi", name = "Deneme Lisesi", provinceId = "34", districtId = "0601" })).Status);
        var (created, school) = await Send(HttpMethod.Post, "/targets/schools", new
            { reason = "Yeni okul eklendi", name = "Deneme Lisesi", provinceId = "06", districtId = "0601", minimumScore = 420.25m, scoreYear = 2025, isActive = true });
        Assert.Equal(HttpStatusCode.OK, created);
        var data = school.GetProperty("data");
        Assert.Equal(("ANKARA", "ÇANKAYA", "06", "0601"), (data.GetProperty("city").GetString(), data.GetProperty("district").GetString(),
            data.GetProperty("provinceId").GetString(), data.GetProperty("districtId").GetString()));
        var id = data.GetProperty("id").GetGuid();
        var fingerprint = school.GetProperty("fingerprint").GetString();
        Assert.Equal(HttpStatusCode.BadRequest, (await Send(HttpMethod.Put, $"/targets/schools/{id}", new
            { reason = "Okul taşındı", fingerprint, provinceId = "34", districtId = "3401" })).Status);
        var (_, edited) = await Send(HttpMethod.Put, $"/targets/schools/{id}", new { reason = "Taban puan güncellendi", fingerprint, minimumScore = 430m, scoreYear = 2026 });
        Assert.Equal(430m, edited.GetProperty("data").GetProperty("minimumScore").GetDecimal());

        var service = _factory.CreateClient();
        service.DefaultRequestHeaders.Add("X-Internal-Service-Key", ServiceKey);
        using var read = JsonDocument.Parse(await service.GetStringAsync("/internal/curriculum/v1/targets/schools?search=deneme"));
        Assert.Equal(id, read.RootElement.GetProperty("items")[0].GetProperty("id").GetGuid());
    }

    [Fact]
    public async Task Score_models_are_previewed_applied_restored_and_deleted_with_their_history_and_scores_follow()
    {
        var template = await Client().GetStringAsync($"{Root}/score-models/template");
        Assert.StartsWith("tur;puan_turu;sinav;ders;deger;siralama;yuzdelik", template.TrimStart('\uFEFF'));

        static string Csv(int baseScore) => "tur;puan_turu;sinav;ders;deger;siralama;yuzdelik\n" + $"taban;LGS;;;{baseScore};;\n" +
            string.Join("\n", new[] { ("TUR", 4), ("MAT", 4), ("FEN", 4), ("INK", 2), ("DIN", 2), ("ENG", 2) }.Select(x => $"katsayi;LGS;LGS;{x.Item1};{x.Item2};;")) +
            "\nsiralama;LGS;;;500;1;0,01\nsiralama;LGS;;;400;80000;8";

        var (_, broken) = await Send(HttpMethod.Post, "/score-models/preview", new { year = 2025, csv = Csv(200).Replace("katsayi;LGS;LGS;ENG;2;;", "") });
        Assert.Contains(broken.GetProperty("errors").EnumerateArray(), x => x.GetProperty("message").GetString()!.Contains("İngilizce"));
        var (_, preview) = await Send(HttpMethod.Post, "/score-models/preview", new { year = 2025, csv = Csv(200) });
        Assert.Empty(preview.GetProperty("errors").EnumerateArray());
        Assert.Equal(HttpStatusCode.Conflict, (await Send(HttpMethod.Post, "/score-models/apply", new { year = 2025, csv = Csv(210), fingerprint = preview.GetProperty("fingerprint").GetString() })).Status);
        var (applied, result) = await Send(HttpMethod.Post, "/score-models/apply", new { year = 2025, csv = Csv(200), fingerprint = preview.GetProperty("fingerprint").GetString() });
        Assert.Equal((HttpStatusCode.OK, 1), (applied, result.GetProperty("models").GetInt32()));

        var service = _factory.CreateClient();
        service.DefaultRequestHeaders.Add("X-Internal-Service-Key", ServiceKey);
        var nets = new[] { ("TUR", 10m), ("MAT", 10m), ("FEN", 10m), ("INK", 5m), ("DIN", 5m), ("ENG", 5m) };
        async Task<HttpResponseMessage> Score() => await service.PostAsJsonAsync("/internal/curriculum/v1/score", new
            { scoreType = "LGS", sittings = new[] { new { examCode = "LGS", sections = nets.Select(x => new { code = x.Item1, net = x.Item2 }) } } });
        Assert.Equal(350m, JsonDocument.Parse(await (await Score()).Content.ReadAsStringAsync()).RootElement.GetProperty("score").GetDecimal());

        var (_, second) = await Send(HttpMethod.Post, "/score-models/preview", new { year = 2025, csv = Csv(210) });
        Assert.True(second.GetProperty("models")[0].GetProperty("replaces").GetBoolean());
        await Send(HttpMethod.Post, "/score-models/apply", new { year = 2025, csv = Csv(210), fingerprint = second.GetProperty("fingerprint").GetString() });
        Assert.Equal(360m, JsonDocument.Parse(await (await Score()).Content.ReadAsStringAsync()).RootElement.GetProperty("score").GetDecimal());

        var (_, history) = await Send(HttpMethod.Get, "/score-models/history?year=2025");
        var uploads = history.EnumerateArray().ToArray();
        Assert.Equal(2, uploads.Length);
        Assert.True(uploads[0].GetProperty("isCurrent").GetBoolean());
        var (restored, model) = await Send(HttpMethod.Post, $"/score-models/history/{uploads[1].GetProperty("id").GetGuid()}/restore", new { reason = "İlk yükleme doğruydu" });
        Assert.Equal((HttpStatusCode.OK, 200m), (restored, model.GetProperty("baseScore").GetDecimal()));
        Assert.Equal(350m, JsonDocument.Parse(await (await Score()).Content.ReadAsStringAsync()).RootElement.GetProperty("score").GetDecimal());

        Assert.Equal(HttpStatusCode.NoContent, (await Send(HttpMethod.Post, "/score-models/2025/LGS/delete", new { reason = "Yanlış yıl yüklendi" })).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await Score()).StatusCode);
        var (_, after) = await Send(HttpMethod.Get, "/score-models/history?year=2025");
        Assert.Equal(new[] { "Delete", "Restore", "Upload", "Upload" }, after.EnumerateArray().Select(x => x.GetProperty("action").GetString()));
        var (_, audit) = await Send(HttpMethod.Get, "/targets/audit?kind=ScoreModel");
        Assert.Equal(4, audit.GetArrayLength());
    }
}
