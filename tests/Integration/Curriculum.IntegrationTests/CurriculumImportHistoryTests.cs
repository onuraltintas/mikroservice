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
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using Shared.IntegrationTests.Fixtures;

namespace Curriculum.IntegrationTests;

/// <summary>ADR-003 A4: bulk import of the lesson–unit–topic tree (preview, apply with the fingerprint) and the change history.</summary>
public sealed class CurriculumImportHistoryTests : IAsyncLifetime
{
    private const string Secret = "curriculum-import-tests-secret-0123456789-abcdefghijklmnopqrstuvwxyz";
    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);
    private readonly PostgresFixture _postgres = new();
    private WebApplicationFactory<Program> _factory = null!;

    public async Task InitializeAsync()
    {
        await _postgres.InitializeAsync();
        await using (var db = new CurriculumDbContext(new DbContextOptionsBuilder<CurriculumDbContext>().UseCurriculumDatabase(_postgres.ConnectionString).Options))
            await db.Database.MigrateAsync();
        _factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Testing");
            builder.UseSetting("CURRICULUM_CONNECTION_STRING", _postgres.ConnectionString);
            builder.UseSetting("JWT_SECRET", Secret);
            builder.UseSetting("JWT_ISSUER", "eduplatform.identity");
            builder.UseSetting("JWT_AUDIENCE", "eduplatform.api");
            builder.UseSetting("JWT_KEY_ID", "tests");
            builder.UseSetting("AllowedHosts", "*");
            builder.UseSetting("INTERNAL_SERVICE_API_KEY", "curriculum-import-tests-internal-service-key-0123456789");
        });
    }

    public async Task DisposeAsync()
    {
        await _factory.DisposeAsync();
        await _postgres.DisposeAsync();
    }

    private HttpClient Admin()
    {
        var client = _factory.CreateClient();
        var key = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(Secret)) { KeyId = "tests" };
        var token = new JwtSecurityToken("eduplatform.identity", "eduplatform.api",
            [new Claim("sub", Guid.NewGuid().ToString()), new Claim(ClaimTypes.Role, "SystemAdmin")],
            expires: DateTime.UtcNow.AddMinutes(5), signingCredentials: new SigningCredentials(key, SecurityAlgorithms.HmacSha256));
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", new JwtSecurityTokenHandler().WriteToken(token));
        return client;
    }

    private const string Root = "/api/curriculum/v1/management";

    private static async Task<T> Read<T>(HttpResponseMessage response)
    {
        Assert.True(response.IsSuccessStatusCode, $"{(int)response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
        return (await response.Content.ReadFromJsonAsync<T>(Web))!;
    }

    private static CurriculumImportPackage Package(string topicName = "EBOB ve EKOK", string unitOfSecond = "u1") => new("curriculum-tree/v1", "test-2026", [
        new("mat-8", "Matematik", "LGS", 8, [
            new("u1", "Çarpanlar ve Katlar", 1, unitOfSecond == "u1"
                ? [new("t1", "Çarpanlar", 1, null, null, [new("t1-a", "Asal çarpanlar", 1, 40, 3, null), new("t1-b", topicName, 2, 60, 4, null)])]
                : [new("t1", "Çarpanlar", 1, null, null, [new("t1-a", "Asal çarpanlar", 1, 40, 3, null)])]),
            new("u2", "Üslü İfadeler", 2, unitOfSecond == "u2" ? [new("t1-b", topicName, 1, 60, 4, null)] : [])
        ])
    ]);

    [Fact]
    public async Task A_tree_is_previewed_applied_inactive_with_its_fingerprint_and_recorded_in_the_history()
    {
        var client = Admin();
        var template = await Read<CurriculumImportPackage>(await client.GetAsync($"{Root}/imports/template"));
        Assert.True((await Read<CurriculumImportPreview>(await client.PostAsJsonAsync($"{Root}/imports/preview", template))).CanApply);

        var preview = await Read<CurriculumImportPreview>(await client.PostAsJsonAsync($"{Root}/imports/preview", Package()));
        Assert.True(preview.CanApply, string.Join("; ", preview.Issues.Select(x => $"{x.Path}: {x.Message}")));
        Assert.Equal((1, 2, 3), (preview.Lessons.New, preview.Units.New, preview.Topics.New));
        Assert.Equal(6, preview.TotalChanges);

        Assert.Equal(HttpStatusCode.Conflict, (await client.PostAsJsonAsync($"{Root}/imports/apply",
            new CurriculumImportRequest(Package(), "0000", "Toplu aktarım testi"))).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await client.PostAsJsonAsync($"{Root}/imports/apply",
            new CurriculumImportRequest(Package("Başka ad"), preview.Fingerprint, "Toplu aktarım testi"))).StatusCode);
        var applied = await Read<CurriculumImportResult>(await client.PostAsJsonAsync($"{Root}/imports/apply",
            new CurriculumImportRequest(Package(), preview.Fingerprint, "Toplu aktarım testi")));
        Assert.NotNull(applied.ChangeSet);

        await using (var db = new CurriculumDbContext(new DbContextOptionsBuilder<CurriculumDbContext>().UseCurriculumDatabase(_postgres.ConnectionString).Options))
        {
            Assert.All(await db.Topics.Where(x => x.Source == "test-2026").ToListAsync(), x => Assert.False(x.IsActive));
            var child = await db.Topics.SingleAsync(x => x.Source == "test-2026" && x.SourceId == "t1-b");
            var parent = await db.Topics.SingleAsync(x => x.Source == "test-2026" && x.SourceId == "t1");
            Assert.Equal((parent.Id, 60, 4), (child.ParentId!.Value, child.EstimatedMinutes!.Value, child.YieldWeight));
        }

        var again = await Read<CurriculumImportPreview>(await client.PostAsJsonAsync($"{Root}/imports/preview", Package()));
        Assert.Equal((0, 0, 1, 2, 3), (again.TotalChanges, again.Topics.New, again.Lessons.Unchanged, again.Units.Unchanged, again.Topics.Unchanged));

        var renamed = await Read<CurriculumImportPreview>(await client.PostAsJsonAsync($"{Root}/imports/preview", Package("EBOB-EKOK")));
        var change = Assert.Single(renamed.Changes);
        Assert.Equal(("topic", "Changed"), (change.Kind, change.Action));
        var renamedApplied = await Read<CurriculumImportResult>(await client.PostAsJsonAsync($"{Root}/imports/apply",
            new CurriculumImportRequest(Package("EBOB-EKOK"), renamed.Fingerprint, "Konu adı düzeltildi")));

        var history = await Read<CurriculumChangeSetPage>(await client.GetAsync($"{Root}/change-sets?pageSize=5"));
        var last = history.Items[0];
        Assert.Equal((renamedApplied.ChangeSet!.Value, "changes"), (last.Sequence, last.Kind));
        Assert.Contains("Konu adı düzeltildi", last.Summary);
        Assert.Equal(1, last.Upserts["topics"]);
        var first = Assert.Single(history.Items, x => x.Sequence == applied.ChangeSet);
        Assert.Equal((1, 2, 3), (first.Upserts["lessons"], first.Upserts["units"], first.Upserts["topics"]));

        var detail = await Read<CurriculumChangeSetDetail>(await client.GetAsync($"{Root}/change-sets/{applied.ChangeSet}"));
        Assert.Equal(6, detail.Rows.Count);
        Assert.Contains(detail.Rows, x => x.List == "topics" && x.Name == "EBOB ve EKOK" && x.IsActive == false);
        Assert.False(detail.Truncated);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"{Root}/change-sets/999999")).StatusCode);

        var byList = await Read<CurriculumChangeSetPage>(await client.GetAsync($"{Root}/change-sets?list=units"));
        Assert.Contains(byList.Items, x => x.Sequence == applied.ChangeSet);
        Assert.DoesNotContain(byList.Items, x => x.Sequence == renamedApplied.ChangeSet);
        var bySearch = await Read<CurriculumChangeSetPage>(await client.GetAsync($"{Root}/change-sets?search=düzeltildi"));
        Assert.Equal(renamedApplied.ChangeSet, Assert.Single(bySearch.Items).Sequence);
    }

    [Fact]
    public async Task A_package_with_problems_is_listed_and_never_applied()
    {
        var client = Admin();
        var first = await Read<CurriculumImportPreview>(await client.PostAsJsonAsync($"{Root}/imports/preview", Package()));
        await Read<CurriculumImportResult>(await client.PostAsJsonAsync($"{Root}/imports/apply", new CurriculumImportRequest(Package(), first.Fingerprint, "İlk aktarım")));

        // A known topic under another unit is a move: the import refuses it.
        var moved = await Read<CurriculumImportPreview>(await client.PostAsJsonAsync($"{Root}/imports/preview", Package(unitOfSecond: "u2")));
        Assert.False(moved.CanApply);
        Assert.Contains(moved.Issues, x => x.Path.EndsWith(".topics[0]") && x.Message.Contains("taşımaz"));

        var broken = new CurriculumImportPackage("curriculum-tree/v1", "test-2026", [
            new("mat-x", "Matematik", "XYZ", null, []),
            new("dup", "A", "LGS", 8, [new("u-dup", "Ü", 1, [new("t-dup", "K", 1, 99999, null, null), new("t-dup", "K2", 2, null, 9, null)])])
        ]);
        var problems = await Read<CurriculumImportPreview>(await client.PostAsJsonAsync($"{Root}/imports/preview", broken));
        Assert.False(problems.CanApply);
        Assert.Contains(problems.Issues, x => x.Path == "lessons[0].examCode");
        Assert.Contains(problems.Issues, x => x.Path.EndsWith("estimatedMinutes"));
        Assert.Contains(problems.Issues, x => x.Message.Contains("iki kez"));
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync($"{Root}/imports/apply",
            new CurriculumImportRequest(broken, problems.Fingerprint, "Sorunlu paket"))).StatusCode);

        var wrongFormat = await Read<CurriculumImportPreview>(await client.PostAsJsonAsync($"{Root}/imports/preview",
            new CurriculumImportPackage("other/v1", "Büyük Harf", [])));
        Assert.Equal(3, wrongFormat.Issues.Count);

        Assert.Equal(HttpStatusCode.Unauthorized, (await _factory.CreateClient().PostAsJsonAsync($"{Root}/imports/preview", Package())).StatusCode);
    }
}
