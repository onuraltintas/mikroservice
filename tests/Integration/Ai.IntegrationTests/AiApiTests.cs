using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using Ai.Application;
using Ai.Domain;
using Ai.Infrastructure;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.IdentityModel.Tokens;
using Shared.IntegrationTests.Fixtures;

namespace Ai.IntegrationTests;

/// <summary>The real service host on a real PostgreSQL, with a scripted model in place of the providers (ADR-005 A1).</summary>
public sealed class AiApiTests : IAsyncLifetime
{
    private const string Secret = "ai-tests-secret-0123456789-abcdefghijklmnopqrstuvwxyz";
    private const string Issuer = "eduplatform.identity";
    private const string Audience = "eduplatform.api";
    private const string ServiceKey = "ai-tests-internal-service-key-0123456789";
    private const string KeySecret = "ai-tests-key-encryption-secret-0123456789";
    private readonly PostgresFixture _postgres = new();
    private readonly ScriptedChat _chat = new();
    private WebApplicationFactory<Program> _factory = null!;

    /// <summary>Answers for every provider kind; a test sets what it says and can make one model fail.</summary>
    private sealed class ScriptedChat : IChatModel
    {
        public Func<ChatRequest, ChatResult> Answer { get; set; } = _ => new ChatResult("tamam", 10, 2, 0, null);
        public List<(ProviderConnection Connection, ChatRequest Request)> Calls { get; } = [];
        public bool Handles(ProviderKind kind) => true;
        public Task<ChatResult> CompleteAsync(ProviderConnection connection, ChatRequest request, CancellationToken cancellationToken)
        {
            Calls.Add((connection, request));
            return Task.FromResult(Answer(request));
        }
    }

    public async Task InitializeAsync()
    {
        await _postgres.InitializeAsync();
        await using (var db = NewDb())
        {
            await db.Database.MigrateAsync();
            // The migration step loads the first uses and prompts; a second run changes nothing.
            await AiBootstrap.SeedAsync(db, new ApiKeyProtector(KeySecret), new AiBootstrapOptions(), DateTimeOffset.UtcNow, CancellationToken.None);
            await AiBootstrap.SeedAsync(db, new ApiKeyProtector(KeySecret), new AiBootstrapOptions(), DateTimeOffset.UtcNow, CancellationToken.None);
        }
        _factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Testing");
            builder.UseSetting("AI_CONNECTION_STRING", _postgres.ConnectionString);
            builder.UseSetting("AI_KEY_ENCRYPTION_KEY", KeySecret);
            builder.UseSetting("JWT_SECRET", Secret);
            builder.UseSetting("JWT_ISSUER", Issuer);
            builder.UseSetting("JWT_AUDIENCE", Audience);
            builder.UseSetting("JWT_KEY_ID", "tests");
            builder.UseSetting("AllowedHosts", "*");
            builder.UseSetting("INTERNAL_SERVICE_API_KEY", ServiceKey);
            builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<IChatModel>();
                services.AddSingleton<IChatModel>(_chat);
            });
        });
    }

    public async Task DisposeAsync()
    {
        await _factory.DisposeAsync();
        await _postgres.DisposeAsync();
    }

    private AiDbContext NewDb() => new(new DbContextOptionsBuilder<AiDbContext>().UseAiDatabase(_postgres.ConnectionString).Options);

    private HttpClient Client(string? role, params string[] permissions)
    {
        var client = _factory.CreateClient();
        if (role is null) return client;
        var key = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(Secret)) { KeyId = "tests" };
        var token = new JwtSecurityToken(Issuer, Audience,
            [new Claim("sub", Guid.NewGuid().ToString()), new Claim("email", "yonetici@example.invalid"), new Claim(ClaimTypes.Role, role),
                ..permissions.Select(permission => new Claim("permission", permission))],
            expires: DateTime.UtcNow.AddMinutes(5), signingCredentials: new SigningCredentials(key, SecurityAlgorithms.HmacSha256));
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", new JwtSecurityTokenHandler().WriteToken(token));
        return client;
    }

    private HttpClient Service(string? caller = "content", string? key = ServiceKey)
    {
        var client = _factory.CreateClient();
        if (key is not null) client.DefaultRequestHeaders.Add("X-Internal-Service-Key", key);
        if (caller is not null) client.DefaultRequestHeaders.Add("X-Caller-Service", caller);
        return client;
    }

    private static async Task<JsonElement> Json(HttpResponseMessage response, HttpStatusCode expected)
    {
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == expected, $"{(int)response.StatusCode}: {text}");
        using var document = JsonDocument.Parse(text);
        return document.RootElement.Clone();
    }

    private static async Task<string?> ProblemCode(HttpResponseMessage response, HttpStatusCode expected)
    {
        var body = await Json(response, expected);
        Assert.Contains("application/problem+json", response.Content.Headers.ContentType?.ToString());
        return body.GetProperty("code").GetString();
    }

    /// <summary>Our GPU server with one model and Anthropic with one, both listed on the seeded use: local first.</summary>
    private async Task<(Guid Local, Guid Claude, Guid UseId)> ArrangeAsync(HttpClient admin, string route = "Auto")
    {
        var gpu = await Json(await admin.PostAsJsonAsync("/api/ai/v1/providers", new { name = "GX10", kind = "OpenAiCompatible", baseUrl = "http://10.8.0.2:8000/v1" }), HttpStatusCode.Created);
        var anthropic = await Json(await admin.PostAsJsonAsync("/api/ai/v1/providers", new { name = "Anthropic", kind = "Anthropic", baseUrl = "https://api.anthropic.com/v1", apiKey = "sk-ant-test-key" }), HttpStatusCode.Created);
        var local = await Json(await admin.PostAsJsonAsync("/api/ai/v1/models", new
        {
            providerId = gpu.GetProperty("id").GetGuid(), name = "Qwen 27B", modelId = "qwen3.8:27b", json = "Limited", canDisableThinking = true, promptCache = true, vision = false,
            inputPricePerMillion = 0, outputPricePerMillion = 0, cachedInputPricePerMillion = 0
        }), HttpStatusCode.Created);
        var claude = await Json(await admin.PostAsJsonAsync("/api/ai/v1/models", new
        {
            providerId = anthropic.GetProperty("id").GetGuid(), name = "Claude", modelId = "claude-x", json = "Full", canDisableThinking = false, promptCache = true, vision = true,
            inputPricePerMillion = 100, outputPricePerMillion = 500, cachedInputPricePerMillion = 10
        }), HttpStatusCode.Created);
        var use = (await Json(await admin.GetAsync("/api/ai/v1/uses"), HttpStatusCode.OK)).EnumerateArray().Single(item => item.GetProperty("key").GetString() == "content.question-draft");
        var ids = (local.GetProperty("id").GetGuid(), claude.GetProperty("id").GetGuid(), use.GetProperty("id").GetGuid());
        await Json(await admin.PutAsJsonAsync($"/api/ai/v1/uses/{ids.Item3}", new
        {
            name = "Soru taslağı", defaultRoute = route, models = new[] { ids.Item1, ids.Item2 }, maxOutputTokens = 4000, temperature = 0.4, thinkingOff = false,
            jsonOutput = true, requiredPaths = new[] { "questions", "questions[].stem" }
        }), HttpStatusCode.OK);
        return ids;
    }

    private static object DraftVariables(object? extra = null) => new
    {
        variables = new Dictionary<string, string>
        {
            ["count"] = "1", ["type_name"] = "tek doğru cevaplı çoktan seçmeli (4 şık)", ["place"] = "Ders: Fizik", ["notes"] = "", ["format"] = "{\"questions\":[]}"
        }
    };

    private const string GoodAnswer = "{\"questions\":[{\"title\":\"Basınç\",\"stem\":\"Basınç nedir?\",\"choices\":[\"a\",\"b\"],\"correct\":\"A\"}]}";

    [Fact]
    public async Task Health_is_open_the_panel_belongs_to_the_admin_and_the_internal_api_needs_the_shared_key_and_a_caller()
    {
        var anonymous = Client(null);
        Assert.Equal(HttpStatusCode.OK, (await anonymous.GetAsync("/health/live")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await anonymous.GetAsync("/health/ready")).StatusCode);

        foreach (var path in new[] { "/api/ai/v1/providers", "/api/ai/v1/models", "/api/ai/v1/usage" })
        {
            Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync(path)).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await Client("Teacher").GetAsync(path)).StatusCode);
            // An editor (content role) sees prompts, not providers, keys or costs.
            Assert.Equal(HttpStatusCode.Forbidden, (await Client("Staff", "Permissions.Content.Author").GetAsync(path)).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await Client("SystemAdmin").GetAsync(path)).StatusCode);
        }
        Assert.Equal(HttpStatusCode.OK, (await Client("Staff", "Permissions.Content.Review").GetAsync("/api/ai/v1/uses")).StatusCode);
        var me = await Json(await Client("Staff", "Permissions.Content.Author").GetAsync("/api/ai/v1/me"), HttpStatusCode.OK);
        Assert.True(me.GetProperty("canEditPrompts").GetBoolean());
        Assert.False(me.GetProperty("canManage").GetBoolean());

        const string complete = "/internal/ai/v1/uses/content.question-draft/complete";
        Assert.Equal(HttpStatusCode.Unauthorized, (await Service(key: null).PostAsJsonAsync(complete, DraftVariables())).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Service(key: "wrong-key-wrong-key-wrong-key-wrong-key").PostAsJsonAsync(complete, DraftVariables())).StatusCode);
        // A user token is not a service key.
        Assert.Equal(HttpStatusCode.Unauthorized, (await Client("SystemAdmin").PostAsJsonAsync(complete, DraftVariables())).StatusCode);
        Assert.Equal("Ai.CallerMissing", await ProblemCode(await Service(caller: null).PostAsJsonAsync(complete, DraftVariables()), HttpStatusCode.BadRequest));
    }

    [Fact]
    public async Task The_first_load_brings_the_question_draft_use_with_its_published_prompt_and_owner_contract_once()
    {
        var admin = Client("SystemAdmin");
        var use = Assert.Single((await Json(await admin.GetAsync("/api/ai/v1/uses"), HttpStatusCode.OK)).EnumerateArray());
        Assert.Equal("content.question-draft", use.GetProperty("key").GetString());
        Assert.Equal("content", use.GetProperty("ownerService").GetString());
        Assert.Equal("D0", use.GetProperty("dataClass").GetString());
        Assert.Equal(1, use.GetProperty("publishedPromptVersion").GetInt32());
        Assert.True(use.GetProperty("jsonOutput").GetBoolean());
        Assert.Equal(new[] { "questions", "questions[].stem" }, use.GetProperty("ownerPaths").EnumerateArray().Select(item => item.GetString()).ToArray());

        var prompt = Assert.Single((await Json(await admin.GetAsync($"/api/ai/v1/uses/{use.GetProperty("id").GetGuid()}/prompts"), HttpStatusCode.OK)).EnumerateArray());
        Assert.Equal("Published", prompt.GetProperty("status").GetString());
        Assert.Equal(new[] { "count", "type_name", "place", "notes", "format" }, prompt.GetProperty("variables").EnumerateArray().Select(item => item.GetString()).ToArray());
        // No provider is invented: without a bootstrap key the panel starts empty.
        Assert.Equal(0, (await Json(await admin.GetAsync("/api/ai/v1/providers"), HttpStatusCode.OK)).GetArrayLength());
    }

    [Fact]
    public async Task A_provider_key_is_never_returned_and_is_stored_encrypted_and_ours_or_cloud_follows_from_the_address()
    {
        var admin = Client("SystemAdmin");
        await ArrangeAsync(admin);
        var providers = (await Json(await admin.GetAsync("/api/ai/v1/providers"), HttpStatusCode.OK)).EnumerateArray().ToList();
        var anthropic = providers.Single(item => item.GetProperty("name").GetString() == "Anthropic");
        Assert.Equal("Cloud", anthropic.GetProperty("hosting").GetString());
        Assert.True(anthropic.GetProperty("hasApiKey").GetBoolean());
        Assert.DoesNotContain("sk-ant-test-key", anthropic.GetRawText());
        Assert.Equal("SelfHosted", providers.Single(item => item.GetProperty("name").GetString() == "GX10").GetProperty("hosting").GetString());
        await using (var db = NewDb())
        {
            var cipher = (await db.Providers.SingleAsync(item => item.Name == "Anthropic")).ApiKeyCipher!;
            Assert.DoesNotContain("sk-ant-test-key", cipher);
            Assert.Equal("sk-ant-test-key", new ApiKeyProtector(KeySecret).Unprotect(cipher));
        }

        // The safe default: a cloud model takes only D0, a model of our own server D0–D2.
        var models = (await Json(await admin.GetAsync("/api/ai/v1/models"), HttpStatusCode.OK)).EnumerateArray().ToList();
        Assert.Equal(new[] { "D0" }, models.Single(item => item.GetProperty("name").GetString() == "Claude").GetProperty("allowedDataClasses").EnumerateArray().Select(item => item.GetString()).ToArray());
        Assert.Equal(3, models.Single(item => item.GetProperty("name").GetString() == "Qwen 27B").GetProperty("allowedDataClasses").GetArrayLength());

        Assert.Equal("Ai.ProviderKey", await ProblemCode(await admin.PostAsJsonAsync("/api/ai/v1/providers", new { name = "OpenAI", kind = "OpenAi", baseUrl = "https://api.openai.com/v1" }), HttpStatusCode.BadRequest));
        Assert.Equal("Ai.ProviderNameTaken", await ProblemCode(await admin.PostAsJsonAsync("/api/ai/v1/providers", new { name = "GX10", kind = "OpenAiCompatible", baseUrl = "http://10.8.0.3:8000/v1" }), HttpStatusCode.Conflict));
        // An update without a key keeps the stored one.
        var id = anthropic.GetProperty("id").GetGuid();
        var updated = await Json(await admin.PutAsJsonAsync($"/api/ai/v1/providers/{id}", new { name = "Anthropic (Claude)", kind = "Anthropic", baseUrl = "https://api.anthropic.com/v1" }), HttpStatusCode.OK);
        Assert.True(updated.GetProperty("hasApiKey").GetBoolean());

        _chat.Answer = _ => new ChatResult("tamam", 5, 1, 0, null);
        var test = await Json(await admin.PostAsync($"/api/ai/v1/models/{models.Single(item => item.GetProperty("name").GetString() == "Claude").GetProperty("id").GetGuid()}/test", null), HttpStatusCode.OK);
        Assert.True(test.GetProperty("ok").GetBoolean());
        Assert.Equal("sk-ant-test-key", _chat.Calls[^1].Connection.ApiKey);
    }

    [Fact]
    public async Task A_service_names_its_use_and_gets_a_checked_answer_from_our_server_first_and_the_ledger_has_the_cost()
    {
        var admin = Client("SystemAdmin");
        var (_, claude, _) = await ArrangeAsync(admin);
        _chat.Answer = request => new ChatResult(GoodAnswer, 1_000_000, 100_000, 0, null);

        var first = await Json(await Service().PostAsJsonAsync("/internal/ai/v1/uses/content.question-draft/complete", DraftVariables()), HttpStatusCode.OK);
        Assert.Equal("Qwen 27B", first.GetProperty("model").GetString());
        Assert.Equal("SelfHosted", first.GetProperty("hosting").GetString());
        Assert.Equal(1, first.GetProperty("promptVersion").GetInt32());
        Assert.Equal("Basınç nedir?", first.GetProperty("json").GetProperty("questions")[0].GetProperty("stem").GetString());
        Assert.Contains("1 adet tek doğru cevaplı çoktan seçmeli (4 şık) soru taslağı yaz", _chat.Calls[^1].Request.UserText);
        Assert.Contains("{\"questions\":[]}", _chat.Calls[^1].Request.UserText);

        // The person picks Claude for this one job: it goes to the cloud and costs 100 + 50 TL.
        var picked = await Json(await Service().PostAsJsonAsync("/internal/ai/v1/uses/content.question-draft/complete",
            new { variables = Variables(), modelId = claude }), HttpStatusCode.OK);
        Assert.Equal("Claude", picked.GetProperty("model").GetString());
        Assert.Equal(150m, picked.GetProperty("cost").GetDecimal());

        var usage = await Json(await admin.GetAsync("/api/ai/v1/usage"), HttpStatusCode.OK);
        Assert.Equal(2, usage.GetProperty("calls").GetInt32());
        Assert.Equal(150m, usage.GetProperty("cost").GetDecimal());
        Assert.Equal(150m, usage.GetProperty("apiCost").GetDecimal());
        var row = usage.GetProperty("rows")[0];
        Assert.Equal(("content.question-draft", "content", "Claude"), (row.GetProperty("useKey").GetString(), row.GetProperty("callerService").GetString(), row.GetProperty("model").GetString()));
    }

    private static Dictionary<string, string> Variables() => new()
    {
        ["count"] = "1", ["type_name"] = "doğru-yanlış", ["place"] = "Ders: Fizik", ["notes"] = "", ["format"] = "{\"questions\":[]}"
    };

    [Fact]
    public async Task Refusals_come_back_as_problem_json_with_their_code_and_are_counted_in_the_ledger()
    {
        var admin = Client("SystemAdmin");
        await ArrangeAsync(admin);
        const string complete = "/internal/ai/v1/uses/content.question-draft/complete";

        Assert.Equal("Ai.UseOwner", await ProblemCode(await Service("coaching").PostAsJsonAsync(complete, DraftVariables()), HttpStatusCode.Forbidden));
        Assert.Equal("Ai.UseUnknown", await ProblemCode(await Service().PostAsJsonAsync("/internal/ai/v1/uses/content.unknown/complete", DraftVariables()), HttpStatusCode.NotFound));
        Assert.Equal("Ai.PromptVariables", await ProblemCode(await Service().PostAsJsonAsync(complete, new { variables = new Dictionary<string, string> { ["count"] = "1" } }), HttpStatusCode.BadRequest));
        // The use carries D0; student text is refused before any model is called.
        Assert.Equal("Ai.DataClassMismatch", await ProblemCode(await Service().PostAsJsonAsync(complete, new { variables = Variables(), dataClass = "D2" }), HttpStatusCode.Forbidden));
        Assert.Empty(_chat.Calls);

        // Our server fails and the cloud answers nonsense twice: no model could answer.
        _chat.Answer = request => request.ModelId == "qwen3.8:27b" ? throw new ChatModelException("Ai.ProviderUnreachable", "ulaşılamadı") : new ChatResult("Üzgünüm.", 10, 5, 0, null);
        Assert.Equal("Ai.AllModelsFailed", await ProblemCode(await Service().PostAsJsonAsync(complete, DraftVariables()), HttpStatusCode.BadGateway));

        var usage = await Json(await admin.GetAsync("/api/ai/v1/usage"), HttpStatusCode.OK);
        Assert.Equal(3, usage.GetProperty("refused").GetInt32());
        Assert.Equal(2, usage.GetProperty("failed").GetInt32());
        await using var db = NewDb();
        Assert.Equal(new[] { "Ai.OutputInvalid", "Ai.ProviderUnreachable" }, (await db.Usage.Where(item => item.Outcome == UsageOutcome.Failed).Select(item => item.ErrorCode!).ToListAsync()).Order().ToArray());
    }

    [Fact]
    public async Task An_editor_drafts_a_prompt_the_admin_publishes_it_and_the_old_version_can_be_brought_back()
    {
        var admin = Client("SystemAdmin");
        var (_, _, useId) = await ArrangeAsync(admin);
        var editor = Client("Staff", "Permissions.Content.Author");

        var draft = await Json(await editor.PutAsJsonAsync($"/api/ai/v1/uses/{useId}/prompts/draft", new { systemText = "Sen bir soru yazarısın.", userTemplate = "{count} soru yaz: {place}", note = "kısaltıldı" }), HttpStatusCode.OK);
        Assert.Equal((2, "Draft"), (draft.GetProperty("version").GetInt32(), draft.GetProperty("status").GetString()));
        // Saving again edits the open draft; it does not open version 3.
        var again = await Json(await editor.PutAsJsonAsync($"/api/ai/v1/uses/{useId}/prompts/draft", new { systemText = "Sen bir soru yazarısın.", userTemplate = "{count} adet soru yaz: {place}" }), HttpStatusCode.OK);
        Assert.Equal(2, again.GetProperty("version").GetInt32());
        Assert.Equal("Ai.PromptEmpty", await ProblemCode(await editor.PutAsJsonAsync($"/api/ai/v1/uses/{useId}/prompts/draft", new { userTemplate = " " }), HttpStatusCode.BadRequest));
        // A1: publishing is the admin's; the editor's turn comes with the evaluation gate (A2).
        Assert.Equal(HttpStatusCode.Forbidden, (await editor.PostAsync($"/api/ai/v1/uses/{useId}/prompts/2/publish", null)).StatusCode);

        // Until it is published the live prompt is still version 1.
        _chat.Answer = _ => new ChatResult(GoodAnswer, 10, 5, 0, null);
        Assert.Equal(1, (await Json(await Service().PostAsJsonAsync("/internal/ai/v1/uses/content.question-draft/complete", DraftVariables()), HttpStatusCode.OK)).GetProperty("promptVersion").GetInt32());

        Assert.Equal("Published", (await Json(await admin.PostAsync($"/api/ai/v1/uses/{useId}/prompts/2/publish", null), HttpStatusCode.OK)).GetProperty("status").GetString());
        var after = await Json(await Service().PostAsJsonAsync("/internal/ai/v1/uses/content.question-draft/complete", DraftVariables()), HttpStatusCode.OK);
        Assert.Equal(2, after.GetProperty("promptVersion").GetInt32());
        Assert.Equal("1 adet soru yaz: Ders: Fizik", _chat.Calls[^1].Request.UserText);
        var statuses = (await Json(await admin.GetAsync($"/api/ai/v1/uses/{useId}/prompts"), HttpStatusCode.OK)).EnumerateArray()
            .ToDictionary(item => item.GetProperty("version").GetInt32(), item => item.GetProperty("status").GetString());
        Assert.Equal(("Retired", "Published"), (statuses[1], statuses[2]));

        // Rollback: version 1 goes live again, version 2 is retired; publishing the live version again changes nothing.
        await Json(await admin.PostAsync($"/api/ai/v1/uses/{useId}/prompts/1/publish", null), HttpStatusCode.OK);
        await Json(await admin.PostAsync($"/api/ai/v1/uses/{useId}/prompts/1/publish", null), HttpStatusCode.OK);
        Assert.Equal(1, (await Json(await Service().PostAsJsonAsync("/internal/ai/v1/uses/content.question-draft/complete", DraftVariables()), HttpStatusCode.OK)).GetProperty("promptVersion").GetInt32());
        Assert.Equal("Ai.PromptUnknown", await ProblemCode(await admin.PostAsync($"/api/ai/v1/uses/{useId}/prompts/9/publish", null), HttpStatusCode.NotFound));
    }

    [Fact]
    public async Task The_owning_service_declares_its_contract_and_the_panel_cannot_remove_it()
    {
        var admin = Client("SystemAdmin");
        var (local, claude, useId) = await ArrangeAsync(admin);

        var declared = await Json(await Service().PutAsJsonAsync("/internal/ai/v1/uses/content.question-draft/contract", new { requiredPaths = new[] { "questions", "questions[].stem", "questions[].correct" } }), HttpStatusCode.OK);
        Assert.Equal(3, declared.GetProperty("ownerPaths").GetArrayLength());
        Assert.Equal("Ai.UseOwner", await ProblemCode(await Service("coaching").PutAsJsonAsync("/internal/ai/v1/uses/content.question-draft/contract", new { requiredPaths = new[] { "x" } }), HttpStatusCode.Forbidden));

        object Configure(string[] paths) => new { name = "Soru taslağı", defaultRoute = "Local", models = new[] { local, claude }, maxOutputTokens = 4000, temperature = 0.4, thinkingOff = false, jsonOutput = true, requiredPaths = paths };
        Assert.Equal("Ai.UseContractBroken", await ProblemCode(await admin.PutAsJsonAsync($"/api/ai/v1/uses/{useId}", Configure(["questions"])), HttpStatusCode.Conflict));
        var kept = await Json(await admin.PutAsJsonAsync($"/api/ai/v1/uses/{useId}", Configure(["questions", "questions[].stem", "questions[].correct", "questions[].solution"])), HttpStatusCode.OK);
        Assert.Equal("Local", kept.GetProperty("defaultRoute").GetString());

        // The answer lacks "correct" twice on our server; with the route on Local there is no cloud to fall back to.
        _chat.Answer = _ => new ChatResult("{\"questions\":[{\"stem\":\"Soru\"}]}", 10, 5, 0, null);
        Assert.Equal("Ai.AllModelsFailed", await ProblemCode(await Service().PostAsJsonAsync("/internal/ai/v1/uses/content.question-draft/complete", DraftVariables()), HttpStatusCode.BadGateway));
        Assert.True(_chat.Calls.All(call => call.Request.ModelId == "qwen3.8:27b"));

        Assert.Equal("Ai.UseModels", await ProblemCode(await admin.PutAsJsonAsync($"/api/ai/v1/uses/{useId}", new { name = "x", defaultRoute = "Auto", models = new[] { Guid.NewGuid() }, maxOutputTokens = 100, temperature = 0.4, thinkingOff = false, jsonOutput = true, requiredPaths = new[] { "questions", "questions[].stem", "questions[].correct" } }), HttpStatusCode.BadRequest));
        Assert.Equal("Ai.UseKeyTaken", await ProblemCode(await admin.PostAsJsonAsync("/api/ai/v1/uses", new { key = "content.question-draft", name = "x", ownerService = "content", dataClass = "D0" }), HttpStatusCode.Conflict));
        Assert.Equal(HttpStatusCode.Created, (await admin.PostAsJsonAsync("/api/ai/v1/uses", new { key = "speed-reading.text-repair", name = "Metin onarımı", ownerService = "speed-reading", dataClass = "D0" })).StatusCode);
    }
}
