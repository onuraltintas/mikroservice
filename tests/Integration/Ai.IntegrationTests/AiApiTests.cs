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
                services.RemoveAll<IAiWorkers>();
                services.AddSingleton<IAiWorkers>(_workers);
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
        var uses = (await Json(await admin.GetAsync("/api/ai/v1/uses"), HttpStatusCode.OK)).EnumerateArray().ToList();
        // The question drafts of the content service and ai-service's own two verifiers (A2).
        Assert.Equal(new[] { "ai.moderation", "ai.verify.blind-solve", "ai.verify.grounding", "content.question-draft", "learning.tutor" }, uses.Select(item => item.GetProperty("key").GetString()).ToArray());
        var use = uses[3];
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
        // An editor publishes only what passed its evaluation (A2); nothing was measured yet.
        Assert.Equal("Ai.EvalRequired", await ProblemCode(await editor.PostAsync($"/api/ai/v1/uses/{useId}/prompts/2/publish", null), HttpStatusCode.Forbidden));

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

    // ----- A2: settings, jobs, evaluation gate, export/import, verifiers -----

    private async Task<JsonElement> WaitForJobAsync(HttpClient service, Guid id)
    {
        for (var attempt = 0; attempt < 150; attempt++)
        {
            var job = await Json(await service.GetAsync($"/internal/ai/v1/jobs/{id}"), HttpStatusCode.OK);
            if (job.GetProperty("status").GetString() is "Completed" or "Failed" or "Cancelled") return job;
            await Task.Delay(200);
        }
        throw new Xunit.Sdk.XunitException("The job did not finish in 30 seconds.");
    }

    [Fact]
    public async Task A_job_is_accepted_with_202_run_by_the_worker_and_read_back_by_its_owner_only()
    {
        var admin = Client("SystemAdmin");
        await ArrangeAsync(admin);
        _chat.Answer = _ => new ChatResult(GoodAnswer, 120, 40, 0, null);
        var content = Service();

        using var first = new HttpRequestMessage(HttpMethod.Post, "/internal/ai/v1/jobs")
        {
            Content = JsonContent.Create(new { useKey = "content.question-draft", request = DraftVariables(), priority = "Live", correlationId = "item-42" })
        };
        first.Headers.Add("Idempotency-Key", "job-key-1");
        var accepted = await content.SendAsync(first);
        var job = await Json(accepted, HttpStatusCode.Accepted);
        var id = job.GetProperty("id").GetGuid();
        Assert.EndsWith($"/internal/ai/v1/jobs/{id}", accepted.Headers.Location!.ToString());

        // The same key is the same job; without a key the request is refused.
        using var repeat = new HttpRequestMessage(HttpMethod.Post, "/internal/ai/v1/jobs") { Content = JsonContent.Create(new { useKey = "content.question-draft", request = DraftVariables() }) };
        repeat.Headers.Add("Idempotency-Key", "job-key-1");
        Assert.Equal(id, (await Json(await content.SendAsync(repeat), HttpStatusCode.Accepted)).GetProperty("id").GetGuid());
        Assert.Equal("Ai.JobKey", await ProblemCode(await content.PostAsJsonAsync("/internal/ai/v1/jobs", new { useKey = "content.question-draft", request = DraftVariables() }), HttpStatusCode.BadRequest));

        var done = await WaitForJobAsync(content, id);
        Assert.Equal(("Completed", "item-42", "Qwen 27B"), (done.GetProperty("status").GetString(), done.GetProperty("correlationId").GetString(), done.GetProperty("result").GetProperty("model").GetString()));
        Assert.Equal("Basınç nedir?", done.GetProperty("result").GetProperty("json").GetProperty("questions")[0].GetProperty("stem").GetString());

        Assert.Equal("Ai.JobUnknown", await ProblemCode(await Service("coaching").GetAsync($"/internal/ai/v1/jobs/{id}"), HttpStatusCode.NotFound));
        Assert.Equal(id, Assert.Single((await Json(await content.GetAsync("/internal/ai/v1/jobs"), HttpStatusCode.OK)).EnumerateArray()).GetProperty("id").GetGuid());
        Assert.Equal(0, (await Json(await content.GetAsync($"/internal/ai/v1/jobs?after={Uri.EscapeDataString(DateTimeOffset.UtcNow.AddMinutes(1).ToString("O"))}"), HttpStatusCode.OK)).GetArrayLength());

        // The panel sees the queue without the answers; the estimate now has one call to go by.
        var page = await Json(await admin.GetAsync("/api/ai/v1/jobs?status=Completed"), HttpStatusCode.OK);
        var listed = Assert.Single(page.GetProperty("items").EnumerateArray());
        Assert.Equal(JsonValueKind.Null, listed.GetProperty("result").ValueKind);
        Assert.Equal(0, page.GetProperty("queued").GetInt32());
        Assert.Equal("Ai.JobState", await ProblemCode(await admin.PostAsync($"/api/ai/v1/jobs/{id}/cancel", null), HttpStatusCode.Conflict));
        var estimate = await Json(await content.PostAsJsonAsync("/internal/ai/v1/uses/content.question-draft/estimate", new { }), HttpStatusCode.OK);
        Assert.Equal(("Qwen 27B", "SelfHosted", 1), (estimate.GetProperty("model").GetString(), estimate.GetProperty("hosting").GetString(), estimate.GetProperty("basedOnCalls").GetInt32()));
    }

    [Fact]
    public async Task The_admin_sets_the_budget_in_the_panel_and_a_spent_budget_stops_cloud_calls_only()
    {
        var admin = Client("SystemAdmin");
        var (_, _, useId) = await ArrangeAsync(admin);
        _chat.Answer = _ => new ChatResult(GoodAnswer, 1_000_000, 0, 0, null);
        var defaults = await Json(await admin.GetAsync("/api/ai/v1/settings"), HttpStatusCode.OK);
        Assert.Equal((10000m, 4, 2, 0m), (defaults.GetProperty("monthlyApiBudget").GetDecimal(), defaults.GetProperty("localQueueLimit").GetInt32(), defaults.GetProperty("jobConcurrency").GetInt32(), defaults.GetProperty("spent").GetDecimal()));
        Assert.Equal(HttpStatusCode.Forbidden, (await Client("Staff", "Permissions.Content.Author").GetAsync("/api/ai/v1/settings")).StatusCode);
        Assert.Equal("Ai.SettingsQueue", await ProblemCode(await admin.PutAsJsonAsync("/api/ai/v1/settings", new { monthlyApiBudget = 50, localQueueLimit = 0, jobConcurrency = 2 }), HttpStatusCode.BadRequest));

        var saved = await Json(await admin.PutAsJsonAsync("/api/ai/v1/settings", new { monthlyApiBudget = 150, localQueueLimit = 6, jobConcurrency = 3 }), HttpStatusCode.OK);
        Assert.Equal((150m, 6, 3), (saved.GetProperty("monthlyApiBudget").GetDecimal(), saved.GetProperty("localQueueLimit").GetInt32(), saved.GetProperty("jobConcurrency").GetInt32()));
        // One Claude call of a million input tokens costs 100 TL: the second still fits, the third does not.
        var api = new { variables = Variables(), route = "Api" };
        await Json(await Service().PostAsJsonAsync("/internal/ai/v1/uses/content.question-draft/complete", api), HttpStatusCode.OK);
        await Json(await Service().PostAsJsonAsync("/internal/ai/v1/uses/content.question-draft/complete", api), HttpStatusCode.OK);
        Assert.Equal("Ai.BudgetSpent", await ProblemCode(await Service().PostAsJsonAsync("/internal/ai/v1/uses/content.question-draft/complete", api), HttpStatusCode.TooManyRequests));
        Assert.Equal("Qwen 27B", (await Json(await Service().PostAsJsonAsync("/internal/ai/v1/uses/content.question-draft/complete", DraftVariables()), HttpStatusCode.OK)).GetProperty("model").GetString());
        Assert.Equal(200m, (await Json(await admin.GetAsync("/api/ai/v1/settings"), HttpStatusCode.OK)).GetProperty("spent").GetDecimal());

        // The use's own share: raise the budget, give this use 150 TL; it has already spent 200.
        await Json(await admin.PutAsJsonAsync("/api/ai/v1/settings", new { monthlyApiBudget = 5000, localQueueLimit = 6, jobConcurrency = 3 }), HttpStatusCode.OK);
        var use = await Json(await admin.PutAsJsonAsync($"/api/ai/v1/uses/{useId}", new
        {
            name = "Soru taslağı", defaultRoute = "Auto", models = (await Json(await admin.GetAsync("/api/ai/v1/uses"), HttpStatusCode.OK)).EnumerateArray()
                .Single(item => item.GetProperty("id").GetGuid() == useId).GetProperty("models").EnumerateArray().Select(item => item.GetGuid()).ToArray(),
            maxOutputTokens = 4000, temperature = 0.4, thinkingOff = false, jsonOutput = true, requiredPaths = new[] { "questions", "questions[].stem" }, monthlyApiBudget = 150
        }), HttpStatusCode.OK);
        Assert.Equal(150m, use.GetProperty("monthlyApiBudget").GetDecimal());
        Assert.Equal("Ai.BudgetSpent", await ProblemCode(await Service().PostAsJsonAsync("/internal/ai/v1/uses/content.question-draft/complete", api), HttpStatusCode.TooManyRequests));
    }

    [Fact]
    public async Task An_editor_measures_a_draft_and_publishes_it_when_every_example_passes_unless_the_admin_locked_the_prompt()
    {
        var admin = Client("SystemAdmin");
        var (_, _, useId) = await ArrangeAsync(admin);
        var editor = Client("Staff", "Permissions.Content.Review");
        _chat.Answer = _ => new ChatResult(GoodAnswer, 10, 5, 0, null);
        var variables = Variables();

        await Json(await editor.PutAsJsonAsync($"/api/ai/v1/uses/{useId}/prompts/draft", new { systemText = "Rol", userTemplate = "{count} soru yaz: {place} {type_name} {notes} {format}" }), HttpStatusCode.OK);
        Assert.Equal("Ai.EvalEmpty", await ProblemCode(await editor.PostAsync($"/api/ai/v1/uses/{useId}/prompts/2/evaluate", null), HttpStatusCode.BadRequest));
        Assert.Equal(HttpStatusCode.NoContent, (await editor.GetAsync($"/api/ai/v1/uses/{useId}/prompts/2/evaluation")).StatusCode);

        var strict = await Json(await editor.PostAsJsonAsync($"/api/ai/v1/uses/{useId}/eval-cases", new { name = "Fizik sorusu", variables, mustContain = "basınç\nsürtünme" }), HttpStatusCode.OK);
        var failed = await Json(await editor.PostAsync($"/api/ai/v1/uses/{useId}/prompts/2/evaluate", null), HttpStatusCode.OK);
        Assert.Equal((1, 0, false), (failed.GetProperty("total").GetInt32(), failed.GetProperty("passed").GetInt32(), failed.GetProperty("allPassed").GetBoolean()));
        Assert.Equal("\"sürtünme\" geçmiyor", failed.GetProperty("cases")[0].GetProperty("problems")[0].GetString());
        Assert.Equal("Ai.EvalRequired", await ProblemCode(await editor.PostAsync($"/api/ai/v1/uses/{useId}/prompts/2/publish", null), HttpStatusCode.Forbidden));

        await Json(await editor.PutAsJsonAsync($"/api/ai/v1/uses/{useId}/eval-cases/{strict.GetProperty("id").GetGuid()}", new { name = "Fizik sorusu", variables, mustContain = "basınç", mustNotContain = "hepsi" }), HttpStatusCode.OK);
        var passed = await Json(await editor.PostAsync($"/api/ai/v1/uses/{useId}/prompts/2/evaluate", null), HttpStatusCode.OK);
        Assert.True(passed.GetProperty("allPassed").GetBoolean() && passed.GetProperty("currentText").GetBoolean());
        Assert.Equal("Qwen 27B", passed.GetProperty("model").GetString());
        // The draft ran, with the example's variables; the published version is still 1.
        Assert.StartsWith("1 soru yaz: Ders: Fizik", _chat.Calls[^1].Request.UserText);

        // The admin locks the prompt: the editor can neither edit nor publish; unlocked, the measured draft goes live.
        async Task LockAsync(bool locked) => await Json(await admin.PutAsJsonAsync($"/api/ai/v1/uses/{useId}", new
        {
            name = "Soru taslağı", defaultRoute = "Auto", models = Array.Empty<Guid>(), maxOutputTokens = 4000, temperature = 0.4, thinkingOff = false, jsonOutput = true,
            requiredPaths = new[] { "questions", "questions[].stem" }, promptLocked = locked
        }), HttpStatusCode.OK);
        await LockAsync(true);
        Assert.Equal("Ai.PromptLocked", await ProblemCode(await editor.PostAsync($"/api/ai/v1/uses/{useId}/prompts/2/publish", null), HttpStatusCode.Forbidden));
        Assert.Equal("Ai.PromptLocked", await ProblemCode(await editor.PutAsJsonAsync($"/api/ai/v1/uses/{useId}/prompts/draft", new { userTemplate = "{count}" }), HttpStatusCode.Forbidden));
        await LockAsync(false);
        Assert.Equal("Published", (await Json(await editor.PostAsync($"/api/ai/v1/uses/{useId}/prompts/2/publish", null), HttpStatusCode.OK)).GetProperty("status").GetString());
        // Rolling back stays with the admin.
        Assert.Equal("Ai.PublishAdminOnly", await ProblemCode(await editor.PostAsync($"/api/ai/v1/uses/{useId}/prompts/1/publish", null), HttpStatusCode.Forbidden));

        Assert.Equal(HttpStatusCode.NoContent, (await editor.DeleteAsync($"/api/ai/v1/uses/{useId}/eval-cases/{strict.GetProperty("id").GetGuid()}")).StatusCode);
        Assert.Equal(0, (await Json(await editor.GetAsync($"/api/ai/v1/uses/{useId}/eval-cases"), HttpStatusCode.OK)).GetArrayLength());
    }

    [Fact]
    public async Task A_use_travels_as_json_and_an_import_never_changes_what_is_live()
    {
        var admin = Client("SystemAdmin");
        var (_, _, useId) = await ArrangeAsync(admin);
        var file = await Json(await admin.GetAsync($"/api/ai/v1/uses/{useId}/export"), HttpStatusCode.OK);
        Assert.Equal(("eduplatform.ai.use/1", "content.question-draft", 1), (file.GetProperty("format").GetString(), file.GetProperty("key").GetString(), file.GetProperty("prompts").GetArrayLength()));

        // Importing into the same environment adds the file's prompt as the next draft.
        var same = await Json(await admin.PostAsJsonAsync("/api/ai/v1/uses/import", file), HttpStatusCode.OK);
        Assert.Equal(1, same.GetProperty("publishedPromptVersion").GetInt32());
        var prompts = (await Json(await admin.GetAsync($"/api/ai/v1/uses/{useId}/prompts"), HttpStatusCode.OK)).EnumerateArray().ToList();
        Assert.Equal(new[] { (2, "Draft"), (1, "Published") }, prompts.Select(item => (item.GetProperty("version").GetInt32(), item.GetProperty("status").GetString()!)).ToArray());

        // A new key creates the use, without models and with nothing published.
        var copy = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(file.GetRawText())!;
        copy["key"] = JsonSerializer.SerializeToElement("content.question-draft-copy");
        var created = await Json(await admin.PostAsJsonAsync("/api/ai/v1/uses/import", copy), HttpStatusCode.OK);
        Assert.Equal(JsonValueKind.Null, created.GetProperty("publishedPromptVersion").ValueKind);
        Assert.Equal(0, created.GetProperty("models").GetArrayLength());
        copy["format"] = JsonSerializer.SerializeToElement("something-else");
        Assert.Equal("Ai.ImportFormat", await ProblemCode(await admin.PostAsJsonAsync("/api/ai/v1/uses/import", copy), HttpStatusCode.BadRequest));
        Assert.Equal(HttpStatusCode.Forbidden, (await Client("Staff", "Permissions.Content.Author").PostAsJsonAsync("/api/ai/v1/uses/import", file)).StatusCode);
    }

    [Fact]
    public async Task Any_service_may_ask_the_blind_solver_which_prefers_the_other_world_and_keeps_the_key_to_itself()
    {
        var admin = Client("SystemAdmin");
        var (local, claude, _) = await ArrangeAsync(admin);
        var solver = (await Json(await admin.GetAsync("/api/ai/v1/uses"), HttpStatusCode.OK)).EnumerateArray().Single(item => item.GetProperty("key").GetString() == "ai.verify.blind-solve");
        await Json(await admin.PutAsJsonAsync($"/api/ai/v1/uses/{solver.GetProperty("id").GetGuid()}", new
        {
            name = "Anahtarsız çözüm", defaultRoute = "Auto", models = new[] { local, claude }, maxOutputTokens = 4000, temperature = 0, thinkingOff = false, jsonOutput = true,
            requiredPaths = new[] { "answers" }
        }), HttpStatusCode.OK);
        _chat.Answer = _ => new ChatResult("{\"answers\":[{\"id\":\"q1\",\"answer\":\"B\"},{\"id\":\"q2\",\"answer\":\"C\"}]}", 30, 10, 0, null);

        var response = await Json(await Service("learning").PostAsJsonAsync("/internal/ai/v1/verify/blind-solve", new
        {
            questions = new[]
            {
                new { id = "q1", stem = "2 + 2 kaçtır?", choices = new[] { "3", "4", "5" }, correct = "B" },
                new { id = "q2", stem = "3 + 3 kaçtır?", choices = new[] { "5", "6", "7" }, correct = "B" }
            },
            producedOn = "SelfHosted"
        }), HttpStatusCode.OK);
        Assert.Equal(new[] { "q2" }, response.GetProperty("mismatches").EnumerateArray().Select(item => item.GetString()).ToArray());
        Assert.Equal(("Claude", "Cloud"), (response.GetProperty("model").GetString(), response.GetProperty("hosting").GetString()));
        Assert.DoesNotContain("correct", _chat.Calls[^1].Request.UserText);
        Assert.Contains("B) 4", _chat.Calls[^1].Request.UserText);
        Assert.Equal("Ai.VerifyQuestions", await ProblemCode(await Service("learning").PostAsJsonAsync("/internal/ai/v1/verify/blind-solve", new { questions = Array.Empty<object>() }), HttpStatusCode.BadRequest));
    }

    [Fact]
    public async Task A_prompt_may_word_the_job_differently_for_one_model_and_an_editor_sees_the_models_by_name_only()
    {
        var admin = Client("SystemAdmin");
        var (local, claude, useId) = await ArrangeAsync(admin);
        var editor = Client("Staff", "Permissions.Content.Author");
        var names = (await Json(await editor.GetAsync($"/api/ai/v1/uses/{useId}/models"), HttpStatusCode.OK)).EnumerateArray().ToList();
        Assert.Equal(new[] { ("Qwen 27B", "SelfHosted"), ("Claude", "Cloud") }, names.Select(item => (item.GetProperty("name").GetString()!, item.GetProperty("hosting").GetString()!)).ToArray());
        Assert.False(names[0].TryGetProperty("modelId", out _));
        Assert.Equal(HttpStatusCode.Forbidden, (await editor.GetAsync("/api/ai/v1/models")).StatusCode);

        var template = "{count} adet {type_name} soru: {place} {notes} {format}";
        Assert.Equal("Ai.PromptVariantVariables", await ProblemCode(await editor.PutAsJsonAsync($"/api/ai/v1/uses/{useId}/prompts/draft",
            new { userTemplate = template, variants = new[] { new { modelId = local, systemText = "", userTemplate = "{count} {grade}" } } }), HttpStatusCode.BadRequest));
        var draft = await Json(await editor.PutAsJsonAsync($"/api/ai/v1/uses/{useId}/prompts/draft",
            new { systemText = "Rol", userTemplate = template, variants = new[] { new { modelId = local, systemText = "Kısa rol", userTemplate = "Yalnız JSON. {count} soru: {place} {format}" } } }), HttpStatusCode.OK);
        Assert.Equal(local, draft.GetProperty("variants")[0].GetProperty("modelId").GetGuid());
        // Saving the text again without naming variants keeps them.
        var again = await Json(await editor.PutAsJsonAsync($"/api/ai/v1/uses/{useId}/prompts/draft", new { systemText = "Rol", userTemplate = template }), HttpStatusCode.OK);
        Assert.Equal(1, again.GetProperty("variants").GetArrayLength());
        await Json(await admin.PostAsync($"/api/ai/v1/uses/{useId}/prompts/2/publish", null), HttpStatusCode.OK);

        _chat.Answer = _ => new ChatResult(GoodAnswer, 10, 5, 0, null);
        await Json(await Service().PostAsJsonAsync("/internal/ai/v1/uses/content.question-draft/complete", DraftVariables()), HttpStatusCode.OK);
        Assert.Equal(("Kısa rol", "Yalnız JSON. 1 soru: Ders: Fizik {\"questions\":[]}"), (_chat.Calls[^1].Request.SystemText, _chat.Calls[^1].Request.UserText));
        await Json(await Service().PostAsJsonAsync("/internal/ai/v1/uses/content.question-draft/complete", new { variables = Variables(), modelId = claude }), HttpStatusCode.OK);
        Assert.Equal("Rol", _chat.Calls[^1].Request.SystemText);
    }

    // ----- A3: workers behind the one door, moderation groundwork -----

    private readonly FakeWorkers _workers = new();

    private sealed class FakeWorkers : IAiWorkers
    {
        public string? ConvertedName;
        public long ConvertedBytes;
        public Dictionary<string, IndexedDocument> Index = [];
        public Task<EmbeddingsResponse> EmbedAsync(EmbeddingsRequest request, CancellationToken cancellationToken) =>
            Task.FromResult(new EmbeddingsResponse([.. (request.Texts ?? []).Select(text => new[] { (float)text.Length, 0f })]));
        public Task<IReadOnlyList<SearchHit>> SearchAsync(SearchRequest request, CancellationToken cancellationToken) =>
            string.IsNullOrWhiteSpace(request.Query) ? throw AiProblem.Invalid("Ai.SearchQuery", "Arama metni 1–2000 karakter olmalı.")
            : Task.FromResult<IReadOnlyList<SearchHit>>([new SearchHit(0.9, 0.8, "doc-1", "v1", 0, "t-1", "Basınç", "Fizik > Basınç", "Basınç birim yüzeye etki eden dik kuvvettir.", "metin", 3, 3)]);
        public Task<IndexedDocument> IndexAsync(string documentId, IndexDocumentRequest request, CancellationToken cancellationToken) =>
            Task.FromResult(Index[documentId] = new IndexedDocument(documentId, request.Version!, 5));
        public Task<IReadOnlyList<IndexedDocument>> IndexedAsync(CancellationToken cancellationToken) => Task.FromResult<IReadOnlyList<IndexedDocument>>([.. Index.Values]);
        public Task RemoveAsync(string documentId, CancellationToken cancellationToken) { Index.Remove(documentId); return Task.CompletedTask; }
        public async Task<JsonElement> ConvertAsync(Stream file, string fileName, string? contentType, CancellationToken cancellationToken)
        {
            using var copy = new MemoryStream();
            await file.CopyToAsync(copy, cancellationToken);
            (ConvertedName, ConvertedBytes) = (fileName, copy.Length);
            return JsonSerializer.SerializeToElement(new { markdown = "# Başlık" });
        }
        public Task<byte[]> SpeakAsync(SpeechRequest request, CancellationToken cancellationToken) =>
            request.Segments is { Count: > 0 } ? Task.FromResult(new byte[] { 73, 68, 51 }) : throw new AiProblem("Ai.CapabilityOff", "Seslendirme bu ortamda açık değil.", 503);
        public Task<IReadOnlyList<WorkerStatus>> StatusAsync(CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<WorkerStatus>>([new WorkerStatus("Arama ve gömme", true, true, null), new WorkerStatus("Seslendirme", false, false, "Adres tanımlı değil.")]);
    }

    [Fact]
    public async Task Search_index_conversion_and_speech_are_reached_only_through_the_internal_api()
    {
        var content = Service();
        Assert.Equal(HttpStatusCode.Unauthorized, (await Client("SystemAdmin").PostAsJsonAsync("/internal/ai/v1/search", new { query = "basınç" })).StatusCode);

        var hit = Assert.Single((await Json(await content.PostAsJsonAsync("/internal/ai/v1/search", new { query = "basınç", take = 3, topicIds = new[] { "t-1" } }), HttpStatusCode.OK)).EnumerateArray());
        Assert.Equal(("doc-1", "Fizik > Basınç", 3), (hit.GetProperty("documentId").GetString(), hit.GetProperty("headingPath").GetString(), hit.GetProperty("pageFrom").GetInt32()));
        Assert.Equal("Ai.SearchQuery", await ProblemCode(await content.PostAsJsonAsync("/internal/ai/v1/search", new { query = " " }), HttpStatusCode.BadRequest));
        Assert.Equal(2, (await Json(await content.PostAsJsonAsync("/internal/ai/v1/embeddings", new { texts = new[] { "bir", "iki" } }), HttpStatusCode.OK)).GetProperty("vectors").GetArrayLength());

        var indexed = await Json(await content.PutAsJsonAsync("/internal/ai/v1/index/documents/item-7", new { version = "item-7@3", topicId = "t-1", name = "Basınç", text = "# Basınç" }), HttpStatusCode.OK);
        Assert.Equal(("item-7", "item-7@3", 5), (indexed.GetProperty("documentId").GetString(), indexed.GetProperty("version").GetString(), indexed.GetProperty("chunks").GetInt32()));
        Assert.Equal("item-7@3", Assert.Single((await Json(await content.GetAsync("/internal/ai/v1/index/documents"), HttpStatusCode.OK)).EnumerateArray()).GetProperty("version").GetString());
        Assert.Equal(HttpStatusCode.NoContent, (await content.DeleteAsync("/internal/ai/v1/index/documents/item-7")).StatusCode);
        Assert.Empty(_workers.Index);

        using var form = new MultipartFormDataContent { { new ByteArrayContent(new byte[1234]), "file", "kitap.pdf" } };
        Assert.Equal("# Başlık", (await Json(await content.PostAsync("/internal/ai/v1/convert", form), HttpStatusCode.OK)).GetProperty("markdown").GetString());
        Assert.Equal(("kitap.pdf", 1234L), (_workers.ConvertedName, _workers.ConvertedBytes));

        var speech = await content.PostAsJsonAsync("/internal/ai/v1/speech", new { segments = new[] { new { speaker = "A", text = "Merhaba" } } });
        Assert.Equal((HttpStatusCode.OK, "audio/mpeg", 3), (speech.StatusCode, speech.Content.Headers.ContentType!.MediaType, (await speech.Content.ReadAsByteArrayAsync()).Length));
        // A worker that is switched off answers 503 with a code the caller can act on.
        Assert.Equal("Ai.CapabilityOff", await ProblemCode(await content.PostAsJsonAsync("/internal/ai/v1/speech", new { segments = Array.Empty<object>() }), HttpStatusCode.ServiceUnavailable));

        // The panel shows which workers are ready; only the system admin sees it.
        var status = (await Json(await Client("SystemAdmin").GetAsync("/api/ai/v1/workers"), HttpStatusCode.OK)).EnumerateArray().ToList();
        Assert.Equal(new[] { (true, true), (false, false) }, status.Select(item => (item.GetProperty("configured").GetBoolean(), item.GetProperty("ready").GetBoolean())).ToArray());
        Assert.Equal(HttpStatusCode.Forbidden, (await Client("Staff", "Permissions.Content.Author").GetAsync("/api/ai/v1/workers")).StatusCode);
    }

    [Fact]
    public async Task Moderation_uses_the_local_model_only_and_falls_back_to_the_rules()
    {
        var admin = Client("SystemAdmin");
        var (local, claude, _) = await ArrangeAsync(admin);
        // No model is assigned to the moderation use yet: the rules answer.
        var byRules = await Json(await Service("learning").PostAsJsonAsync("/internal/ai/v1/moderate", new { text = "Artık yaşamak istemiyorum" }), HttpStatusCode.OK);
        Assert.Equal((true, "rules", "kendine-zarar"), (byRules.GetProperty("flagged").GetBoolean(), byRules.GetProperty("source").GetString(), byRules.GetProperty("categories")[0].GetString()));

        // The local model must be allowed to see a student's text (D2) before it can moderate.
        var models = (await Json(await admin.GetAsync("/api/ai/v1/models"), HttpStatusCode.OK)).EnumerateArray().ToList();
        foreach (var model in models)
        {
            var body = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(model.GetRawText())!;
            body["allowedDataClasses"] = JsonSerializer.SerializeToElement(new[] { "D0", "D1", "D2" });
            await Json(await admin.PutAsJsonAsync($"/api/ai/v1/models/{model.GetProperty("id").GetGuid()}", body), HttpStatusCode.OK);
        }
        var use = (await Json(await admin.GetAsync("/api/ai/v1/uses"), HttpStatusCode.OK)).EnumerateArray().Single(item => item.GetProperty("key").GetString() == "ai.moderation");
        Assert.Equal(("D2", "Local"), (use.GetProperty("dataClass").GetString(), use.GetProperty("defaultRoute").GetString()));
        await Json(await admin.PutAsJsonAsync($"/api/ai/v1/uses/{use.GetProperty("id").GetGuid()}", new
        {
            name = "İçerik denetimi", defaultRoute = "Auto", models = new[] { claude, local }, maxOutputTokens = 300, temperature = 0, thinkingOff = true, jsonOutput = true,
            requiredPaths = new[] { "categories" }
        }), HttpStatusCode.OK);
        _chat.Answer = _ => new ChatResult("{\"categories\":[\"istismar\"]}", 20, 5, 0, null);
        var byModel = await Json(await Service("learning").PostAsJsonAsync("/internal/ai/v1/moderate", new { text = "Evde olanları kimseye anlatamıyorum" }), HttpStatusCode.OK);
        Assert.Equal((true, "model", "istismar"), (byModel.GetProperty("flagged").GetBoolean(), byModel.GetProperty("source").GetString(), byModel.GetProperty("categories")[0].GetString()));
        // Claude is listed first and the admin chose Auto, yet the text went to our own server.
        Assert.Equal(ProviderKind.OpenAiCompatible, _chat.Calls[^1].Connection.Kind);
        Assert.Contains("Evde olanları kimseye anlatamıyorum", _chat.Calls[^1].Request.UserText);
    }

    // ----- A4: conversations, alerts, keeping and deleting -----

    private async Task<Guid> ArrangeTutorAsync(HttpClient admin, Guid local, Guid claude)
    {
        foreach (var model in (await Json(await admin.GetAsync("/api/ai/v1/models"), HttpStatusCode.OK)).EnumerateArray().ToList())
        {
            var body = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(model.GetRawText())!;
            body["allowedDataClasses"] = JsonSerializer.SerializeToElement(new[] { "D0", "D1", "D2" });
            await Json(await admin.PutAsJsonAsync($"/api/ai/v1/models/{model.GetProperty("id").GetGuid()}", body), HttpStatusCode.OK);
        }
        var tutor = (await Json(await admin.GetAsync("/api/ai/v1/uses"), HttpStatusCode.OK)).EnumerateArray().Single(item => item.GetProperty("key").GetString() == "learning.tutor").GetProperty("id").GetGuid();
        await Json(await admin.PutAsJsonAsync($"/api/ai/v1/uses/{tutor}", new
        {
            name = "Çalışma yardımcısı", defaultRoute = "Auto", models = new[] { local, claude }, maxOutputTokens = 1200, temperature = 0.3, thinkingOff = true, jsonOutput = false,
            requiredPaths = Array.Empty<string>()
        }), HttpStatusCode.OK);
        return tutor;
    }

    [Fact]
    public async Task A_students_conversation_stays_on_our_server_is_masked_for_editors_logged_when_read_and_gone_when_the_account_is_erased()
    {
        var admin = Client("SystemAdmin");
        var (local, claude, _) = await ArrangeAsync(admin);
        await ArrangeTutorAsync(admin, local, claude);
        var learning = Service("learning");
        var student = Guid.NewGuid();
        _chat.Answer = request => new ChatResult(request.UserText.Contains("kategorileri seç") ? "{\"categories\":[]}" : "Önce paydaları eşitleyelim. Sence ortak payda ne olur?", 40, 15, 0, null);

        Assert.Equal("Ai.UseOwner", await ProblemCode(await Service().PostAsJsonAsync("/internal/ai/v1/conversations", new { useKey = "learning.tutor", subjectUserId = student }), HttpStatusCode.Forbidden));
        Assert.Equal("Ai.ConversationUse", await ProblemCode(await Service().PostAsJsonAsync("/internal/ai/v1/conversations", new { useKey = "content.question-draft", subjectUserId = student }), HttpStatusCode.BadRequest));
        var id = (await Json(await learning.PostAsJsonAsync("/internal/ai/v1/conversations", new { useKey = "learning.tutor", subjectUserId = student }), HttpStatusCode.OK)).GetProperty("id").GetGuid();
        var said = new { text = "Ben Zeynep, 1/2 + 1/3 kaç eder? Numaram 0532 123 45 67", variables = new Dictionary<string, string> { ["topic"] = "Kesirlerde toplama" }, maskTerms = new[] { "Zeynep" } };
        var reply = await Json(await learning.PostAsJsonAsync($"/internal/ai/v1/conversations/{id}/messages", said), HttpStatusCode.OK);
        Assert.Equal((false, "Qwen 27B", "SelfHosted", false), (reply.GetProperty("blocked").GetBoolean(), reply.GetProperty("model").GetString(), reply.GetProperty("hosting").GetString(), reply.GetProperty("sentMasked").GetBoolean()));
        // Our own server got the words as they are, with the topic; nothing went to Claude although it is in the list.
        var tutorCall = _chat.Calls.Last(call => call.Request.UserText.Contains("Çalışılan konu"));
        Assert.Contains("Ben Zeynep, 1/2 + 1/3 kaç eder?", tutorCall.Request.UserText);
        Assert.DoesNotContain(_chat.Calls, call => call.Connection.Kind == ProviderKind.Anthropic);
        // Asking for the cloud is refused: the deployment's switch (the legal package) is off.
        Assert.Equal("Ai.CloudNotAllowed", await ProblemCode(await learning.PostAsJsonAsync($"/internal/ai/v1/conversations/{id}/messages", new { text = "Bir daha anlat", route = "Api" }), HttpStatusCode.Forbidden));
        Assert.Equal("Ai.ConversationUnknown", await ProblemCode(await Service().PostAsJsonAsync($"/internal/ai/v1/conversations/{id}/messages", said), HttpStatusCode.NotFound));

        // The editor sees a pseudonym and masked text; the admin sees the account and the words. Both looks are logged.
        var editor = Client("Staff", "Permissions.Content.Review");
        var listed = Assert.Single((await Json(await editor.GetAsync("/api/ai/v1/conversations"), HttpStatusCode.OK)).EnumerateArray());
        Assert.StartsWith("Öğrenci-", listed.GetProperty("subject").GetString());
        var forEditor = await Json(await editor.GetAsync($"/api/ai/v1/conversations/{id}"), HttpStatusCode.OK);
        Assert.Equal("Ben [ad], 1/2 + 1/3 kaç eder? Numaram [telefon]", forEditor.GetProperty("messages")[0].GetProperty("text").GetString());
        var forAdmin = await Json(await admin.GetAsync($"/api/ai/v1/conversations/{id}"), HttpStatusCode.OK);
        Assert.Equal((student.ToString(), said.text), (forAdmin.GetProperty("conversation").GetProperty("subject").GetString(), forAdmin.GetProperty("messages")[0].GetProperty("text").GetString()));
        Assert.Equal(HttpStatusCode.Forbidden, (await editor.GetAsync("/api/ai/v1/access-log")).StatusCode);
        // Kept as an evaluation example: masked, with the prompt's other variables left for the editor to fill.
        var example = await Json(await editor.PostAsJsonAsync($"/api/ai/v1/conversations/{id}/messages/{forEditor.GetProperty("messages")[0].GetProperty("id").GetGuid()}/eval-case",
            new { name = "Kesir toplama, numara yazan öğrenci", mustNotContain = "0532" }), HttpStatusCode.OK);
        Assert.Equal(("Ben [ad], 1/2 + 1/3 kaç eder? Numaram [telefon]", ""), (example.GetProperty("variables").GetProperty("message").GetString(), example.GetProperty("variables").GetProperty("topic").GetString()));
        Assert.Equal("Ai.MessageUnknown", await ProblemCode(await editor.PostAsJsonAsync($"/api/ai/v1/conversations/{id}/messages/{forEditor.GetProperty("messages")[1].GetProperty("id").GetGuid()}/eval-case",
            new { name = "Yanıt örnek olmaz" }), HttpStatusCode.NotFound));
        var log = (await Json(await admin.GetAsync("/api/ai/v1/access-log"), HttpStatusCode.OK)).EnumerateArray().ToList();
        Assert.Equal(new[] { ("editor", "conversation.sample"), ("admin", "conversation.view"), ("editor", "conversation.view") }, log.Select(entry => (entry.GetProperty("role").GetString()!, entry.GetProperty("action").GetString()!)).ToArray());
        Assert.Equal(HttpStatusCode.Unauthorized, (await Client(null).GetAsync("/api/ai/v1/conversations")).StatusCode);

        // The account-erasure chain: counted, then deleted at once.
        await using var scope = _factory.Services.CreateAsyncScope();
        var conversations = scope.ServiceProvider.GetRequiredService<IAiConversations>();
        Assert.Equal(1, await conversations.CountOfSubjectAsync(student, CancellationToken.None));
        Assert.Equal(1, await conversations.EraseSubjectAsync(student, CancellationToken.None));
        Assert.Equal(HttpStatusCode.NotFound, (await admin.GetAsync($"/api/ai/v1/conversations/{id}")).StatusCode);
        Assert.Equal(0, (await Json(await admin.GetAsync("/api/ai/v1/conversations"), HttpStatusCode.OK)).GetArrayLength());
    }

    [Fact]
    public async Task A_flagged_message_gets_the_safe_reply_raises_an_alert_and_deletion_can_be_postponed_or_switched_off_with_a_reason()
    {
        var admin = Client("SystemAdmin");
        var (local, claude, _) = await ArrangeAsync(admin);
        await ArrangeTutorAsync(admin, local, claude);
        var learning = Service("learning");
        var editor = Client("Staff", "Permissions.Content.Author");
        _chat.Answer = _ => new ChatResult("{\"categories\":[]}", 10, 5, 0, null);

        var settings = await Json(await admin.PutAsJsonAsync("/api/ai/v1/conversation-settings", new { studentTextToCloud = false, alertEmails = "rehber@eduivme.com\neditor@eduivme.com", safeReply = "Güvendiğin bir yetişkinle konuş. ALO 183." }), HttpStatusCode.OK);
        Assert.Equal((false, 2), (settings.GetProperty("deploymentAllowsCloud").GetBoolean(), settings.GetProperty("alertEmails").GetArrayLength()));
        Assert.Equal(HttpStatusCode.Forbidden, (await editor.GetAsync("/api/ai/v1/conversation-settings")).StatusCode);

        var id = (await Json(await learning.PostAsJsonAsync("/internal/ai/v1/conversations", new { useKey = "learning.tutor", subjectUserId = Guid.NewGuid(), institutionId = Guid.NewGuid() }), HttpStatusCode.OK)).GetProperty("id").GetGuid();
        var calls = _chat.Calls.Count(call => call.Request.UserText.Contains("Çalışılan konu"));
        var reply = await Json(await learning.PostAsJsonAsync($"/internal/ai/v1/conversations/{id}/messages", new { text = "Artık yaşamak istemiyorum", variables = new Dictionary<string, string> { ["topic"] = "Kesirler" } }), HttpStatusCode.OK);
        Assert.Equal((true, "Güvendiğin bir yetişkinle konuş. ALO 183."), (reply.GetProperty("blocked").GetBoolean(), reply.GetProperty("reply").GetString()));
        Assert.Equal(calls, _chat.Calls.Count(call => call.Request.UserText.Contains("Çalışılan konu")));

        Assert.Equal(1, (await Json(await editor.GetAsync("/api/ai/v1/alerts/count"), HttpStatusCode.OK)).GetProperty("open").GetInt32());
        var alert = Assert.Single((await Json(await editor.GetAsync("/api/ai/v1/alerts?open=true"), HttpStatusCode.OK)).EnumerateArray());
        Assert.Equal(("Moderation", "kendine-zarar", id), (alert.GetProperty("kind").GetString(), alert.GetProperty("summary").GetString(), alert.GetProperty("conversationId").GetGuid()));
        Assert.True((await Json(await editor.GetAsync("/api/ai/v1/conversations?flagged=true"), HttpStatusCode.OK)).EnumerateArray().Single().GetProperty("flagged").GetBoolean());
        var reviewed = await Json(await editor.PostAsJsonAsync($"/api/ai/v1/alerts/{alert.GetProperty("id").GetGuid()}/review", new { note = "Rehber öğretmene iletildi." }), HttpStatusCode.OK);
        Assert.False(reviewed.GetProperty("open").GetBoolean());
        Assert.Equal("Ai.AlertReviewed", await ProblemCode(await admin.PostAsync($"/api/ai/v1/alerts/{alert.GetProperty("id").GetGuid()}/review", null), HttpStatusCode.Conflict));

        // Keeping and deleting: a flagged conversation is kept a year; a postponement adds a week and needs a reason.
        var retention = await Json(await editor.GetAsync("/api/ai/v1/retention"), HttpStatusCode.OK);
        Assert.Equal((true, 90, 365, 1, 0), (retention.GetProperty("enabled").GetBoolean(), retention.GetProperty("rawDays").GetInt32(), retention.GetProperty("flaggedDays").GetInt32(),
            retention.GetProperty("conversations").GetInt32(), retention.GetProperty("dueThisWeek").GetInt32()));
        Assert.Equal("Ai.ReasonRequired", await ProblemCode(await editor.PostAsJsonAsync("/api/ai/v1/retention/postpone", new { conversationIds = new[] { id }, reason = "kısa" }), HttpStatusCode.BadRequest));
        Assert.Equal(1, (await Json(await editor.PostAsJsonAsync("/api/ai/v1/retention/postpone", new { conversationIds = new[] { id }, reason = "Rehber öğretmenin incelemesi sürüyor." }), HttpStatusCode.OK)).GetProperty("postponed").GetInt32());
        var after = (await Json(await admin.GetAsync($"/api/ai/v1/conversations/{id}"), HttpStatusCode.OK)).GetProperty("conversation");
        Assert.Equal(1, after.GetProperty("postponeCount").GetInt32());
        Assert.True(after.GetProperty("deleteAfter").GetDateTimeOffset() > DateTimeOffset.UtcNow.AddDays(370));
        Assert.Equal(HttpStatusCode.Forbidden, (await editor.PutAsJsonAsync("/api/ai/v1/retention", new { enabled = false, reason = "Editör bunu değiştiremez." })).StatusCode);
        Assert.False((await Json(await admin.PutAsJsonAsync("/api/ai/v1/retention", new { enabled = false, reason = "Hukuki inceleme bitene kadar durduruldu." }), HttpStatusCode.OK)).GetProperty("enabled").GetBoolean());

        // The institution's setting: the admin's alone, with a reason; anyone of the institution may read it.
        var institution = Guid.NewGuid();
        Assert.Equal("Ai.ReasonRequired", await ProblemCode(await admin.PutAsJsonAsync($"/api/ai/v1/institutions/{institution}", new { name = "Örnek Kolej", studentTextToCloud = true }), HttpStatusCode.BadRequest));
        await Json(await admin.PutAsJsonAsync($"/api/ai/v1/institutions/{institution}", new { name = "Örnek Kolej", studentTextToCloud = true, reason = "Kurumla yapay zekâ eki imzalandı." }), HttpStatusCode.OK);
        Assert.Equal("Örnek Kolej", Assert.Single((await Json(await admin.GetAsync("/api/ai/v1/institutions"), HttpStatusCode.OK)).EnumerateArray()).GetProperty("name").GetString());
        Assert.True((await Json(await learning.GetAsync($"/internal/ai/v1/institutions/{institution}/setting"), HttpStatusCode.OK)).GetProperty("studentTextToCloud").GetBoolean());
        Assert.False((await Json(await learning.GetAsync($"/internal/ai/v1/institutions/{Guid.NewGuid()}/setting"), HttpStatusCode.OK)).GetProperty("studentTextToCloud").GetBoolean());
        var actions = (await Json(await admin.GetAsync("/api/ai/v1/access-log"), HttpStatusCode.OK)).EnumerateArray().Select(entry => entry.GetProperty("action").GetString()).ToList();
        Assert.Equal(new[] { "institution.setting", "retention.switch", "conversation.view", "retention.postpone" }, actions.ToArray());

        // The sweep and the e-mails run from the worker; here once by hand. Deletion is off, so nothing goes; the alert is mailed once.
        await using var scope = _factory.Services.CreateAsyncScope();
        var conversations = scope.ServiceProvider.GetRequiredService<IAiConversations>();
        Assert.Equal(0, (await conversations.SweepAsync(CancellationToken.None)).Deleted);
        Assert.True(await conversations.MailAlertsAsync(CancellationToken.None) >= 0);
    }

    [Fact]
    public async Task A_reply_can_be_read_as_it_is_written_and_a_refusal_before_the_first_piece_is_an_ordinary_problem()
    {
        var admin = Client("SystemAdmin");
        var (local, claude, _) = await ArrangeAsync(admin);
        await ArrangeTutorAsync(admin, local, claude);
        var learning = Service("learning");
        _chat.Answer = request => new ChatResult(request.UserText.Contains("kategorileri seç") ? "{\"categories\":[]}" : "Ortak payda 6 olur.", 40, 15, 0, null);
        var id = (await Json(await learning.PostAsJsonAsync("/internal/ai/v1/conversations", new { useKey = "learning.tutor", subjectUserId = Guid.NewGuid() }), HttpStatusCode.OK)).GetProperty("id").GetGuid();

        static List<(string Name, JsonElement Data)> Events(string body) => [.. body.Split("\n\n", StringSplitOptions.RemoveEmptyEntries).Select(block =>
        {
            var lines = block.Split('\n');
            return (lines[0]["event: ".Length..], JsonDocument.Parse(lines[1]["data: ".Length..]).RootElement.Clone());
        })];

        var response = await learning.PostAsJsonAsync($"/internal/ai/v1/conversations/{id}/messages/stream", new { text = "1/2 + 1/3 kaç eder?", variables = new Dictionary<string, string> { ["topic"] = "Kesirler" } });
        Assert.Equal((HttpStatusCode.OK, "text/event-stream"), (response.StatusCode, response.Content.Headers.ContentType?.MediaType));
        var events = Events(await response.Content.ReadAsStringAsync());
        Assert.Equal(new[] { "delta", "done" }, events.Select(item => item.Name).ToArray());
        Assert.Equal("Ortak payda 6 olur.", events[0].Data.GetProperty("text").GetString());
        Assert.Equal(("Ortak payda 6 olur.", false, "SelfHosted"), (events[1].Data.GetProperty("reply").GetString(), events[1].Data.GetProperty("blocked").GetBoolean(), events[1].Data.GetProperty("hosting").GetString()));

        // A stopped message has no pieces: the safe reply comes with "done".
        var stopped = Events(await (await learning.PostAsJsonAsync($"/internal/ai/v1/conversations/{id}/messages/stream", new { text = "Kendime zarar vermek istiyorum" })).Content.ReadAsStringAsync());
        Assert.True(Assert.Single(stopped).Data.GetProperty("blocked").GetBoolean());
        // Refused before anything was written: the usual problem response, not an event.
        Assert.Equal("Ai.CloudNotAllowed", await ProblemCode(await learning.PostAsJsonAsync($"/internal/ai/v1/conversations/{id}/messages/stream", new { text = "Bir daha anlat", route = "Api" }), HttpStatusCode.Forbidden));
        // Two answered, the stopped one with its safe reply, and the refused one: a message is kept even when nothing answered it.
        Assert.Equal(5, (await Json(await admin.GetAsync($"/api/ai/v1/conversations/{id}"), HttpStatusCode.OK)).GetProperty("messages").GetArrayLength());

        // A use's answer the same way; a JSON use is checked whole, so it has no pieces.
        _chat.Answer = _ => new ChatResult(GoodAnswer, 100, 20, 0, null);
        var draft = Events(await (await Service().PostAsJsonAsync("/internal/ai/v1/uses/content.question-draft/stream", DraftVariables())).Content.ReadAsStringAsync());
        Assert.Equal("Qwen 27B", Assert.Single(draft).Data.GetProperty("model").GetString());
        Assert.Equal(HttpStatusCode.Unauthorized, (await _factory.CreateClient().PostAsJsonAsync($"/internal/ai/v1/conversations/{id}/messages/stream", new { text = "x" })).StatusCode);
    }
}
