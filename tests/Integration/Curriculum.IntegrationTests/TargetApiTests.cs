using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Curriculum.Domain;
using Curriculum.Infrastructure;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Shared.IntegrationTests.Fixtures;

namespace Curriculum.IntegrationTests;

/// <summary>
/// ADR-003 B2 (07.12.2026): targets and placement live in the curriculum service. Services read exam formats, the target
/// catalog and score models, and ask for a score, on the internal routes with the service key.
/// </summary>
public sealed class TargetApiTests : IAsyncLifetime
{
    private const string ServiceKey = "curriculum-tests-internal-service-key-0123456789";
    private readonly PostgresFixture _postgres = new();
    private WebApplicationFactory<Program> _factory = null!;
    private Guid _program;
    private Guid _quota;
    private Guid _school;

    public async Task InitializeAsync()
    {
        await _postgres.InitializeAsync();
        await using (var db = new CurriculumDbContext(new DbContextOptionsBuilder<CurriculumDbContext>()
                         .UseCurriculumDatabase(_postgres.ConnectionString).Options))
        {
            await db.Database.MigrateAsync();
            var program = TargetUniversityProgram.Create("101110", "ORTA DOĞU TEKNİK ÜNİVERSİTESİ", "Bilgisayar Mühendisliği", "Mühendislik Fakültesi",
                "Lisans", "SAY");
            program.SetActive(true);
            program.EditAdmin("Bilgisayar Mühendisliği", "Mühendislik Fakültesi", 512.5m, 540m, 1200, 120, 120, 2025);
            var quota = TargetUniversityProgram.Create("101111", "HACETTEPE ÜNİVERSİTESİ", "Ergoterapi (KKTC Uyruklu)", null, "Lisans", "SAY");
            quota.SetActive(true);
            var school = TargetSchool.Create("meb-lgs", "964571", "Ankara Fen Lisesi", "ANKARA", "ÇANKAYA", 490.12m, 2025);
            school.SetActive(true);
            school.SetVerifiedLocation("06", "0601");
            var weights = new Dictionary<string, decimal> { ["TUR"] = 4, ["MAT"] = 4, ["FEN"] = 4, ["INK"] = 2, ["DIN"] = 2, ["ENG"] = 2 };
            db.AddRange(program, quota, school, ScoreModel.Create(2025, "LGS", 200, 0,
                weights.Select(x => new ScoreModelCoefficient("LGS", x.Key, x.Value)).ToArray(), [new(500, 1, 0.01m), new(400, 80000, 8)],
                Guid.NewGuid(), DateTime.UtcNow));
            await db.SaveChangesAsync();
            (_program, _quota, _school) = (program.Id, quota.Id, school.Id);
        }

        _factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Testing");
            builder.UseSetting("CURRICULUM_CONNECTION_STRING", _postgres.ConnectionString);
            builder.UseSetting("JWT_SECRET", "curriculum-tests-secret-0123456789-abcdefghijklmnopqrstuvwxyz");
            builder.UseSetting("JWT_ISSUER", "eduplatform.identity");
            builder.UseSetting("JWT_AUDIENCE", "eduplatform.api");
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

    private HttpClient Service()
    {
        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Add("X-Internal-Service-Key", ServiceKey);
        return client;
    }

    private static async Task<JsonElement> Json(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement.Clone();
    }

    [Fact]
    public async Task Exam_formats_and_score_types_come_from_the_curriculum_service_with_the_service_key_only()
    {
        Assert.Equal(HttpStatusCode.Unauthorized, (await _factory.CreateClient().GetAsync("/internal/curriculum/v1/exam-formats")).StatusCode);
        var formats = await Json(await Service().GetAsync("/internal/curriculum/v1/exam-formats"));
        var lgs = formats.EnumerateArray().Single(x => x.GetProperty("code").GetString() == "LGS");
        Assert.Equal(6, lgs.GetProperty("sections").GetArrayLength());
        var types = await Json(await Service().GetAsync("/internal/curriculum/v1/score-types"));
        Assert.Contains(types.EnumerateArray(), x => x.GetProperty("code").GetString() == "P2_16");
    }

    [Fact]
    public async Task Programmes_are_searched_without_nationality_quotas_and_resolved_by_id_with_them()
    {
        var page = await Json(await Service().GetAsync("/internal/curriculum/v1/targets/programs?scoreType=say&search=bilgisayar"));
        Assert.Equal(1, page.GetProperty("total").GetInt32());
        var item = page.GetProperty("items")[0];
        Assert.Equal((_program, "Bachelor", 512.5m), (item.GetProperty("id").GetGuid(), item.GetProperty("programType").GetString(),
            item.GetProperty("minimumScore").GetDecimal()));
        Assert.Equal(1, (await Json(await Service().GetAsync("/internal/curriculum/v1/targets/programs?university=hacettepe&openToEveryone=false")))
            .GetProperty("total").GetInt32());
        Assert.Equal(0, (await Json(await Service().GetAsync("/internal/curriculum/v1/targets/programs?university=hacettepe")))
            .GetProperty("total").GetInt32());

        var schools = await Json(await Service().GetAsync("/internal/curriculum/v1/targets/schools?provinceId=06"));
        Assert.Equal("ÇANKAYA", schools.GetProperty("items")[0].GetProperty("district").GetString());

        var resolved = await Json(await Service().PostAsJsonAsync("/internal/curriculum/v1/targets/resolve", new { ids = new[] { _quota, _school, Guid.NewGuid() } }));
        Assert.False(Assert.Single(resolved.GetProperty("programs").EnumerateArray()).GetProperty("openToEveryone").GetBoolean());
        Assert.Equal(_school, Assert.Single(resolved.GetProperty("schools").EnumerateArray()).GetProperty("id").GetGuid());
    }

    [Fact]
    public async Task A_score_is_computed_from_the_sittings_nets_with_the_latest_model()
    {
        var models = await Json(await Service().GetAsync("/internal/curriculum/v1/score-models"));
        Assert.Equal(6, Assert.Single(models.EnumerateArray()).GetProperty("coefficients").GetArrayLength());

        var half = new[] { ("TUR", 10m), ("MAT", 10m), ("FEN", 10m), ("INK", 5m), ("DIN", 5m), ("ENG", 5m) };
        var score = await Json(await Service().PostAsJsonAsync("/internal/curriculum/v1/score", new
        {
            scoreType = "LGS",
            sittings = new[] { new { examCode = "LGS", sections = half.Select(x => new { code = x.Item1, net = x.Item2 }) } }
        }));
        Assert.Equal((true, 350m, 80000), (score.GetProperty("computed").GetBoolean(), score.GetProperty("score").GetDecimal(),
            score.GetProperty("rank").GetInt32()));

        Assert.Equal(HttpStatusCode.NotFound, (await Service().PostAsJsonAsync("/internal/curriculum/v1/score", new
            { scoreType = "SAY", sittings = new[] { new { examCode = "TYT", sections = Array.Empty<object>() } } })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Service().PostAsJsonAsync("/internal/curriculum/v1/score", new
            { scoreType = "LGS", sittings = new[] { new { examCode = "LGS", sections = new[] { new { code = "XYZ", net = 1m } } } } })).StatusCode);
    }
}
