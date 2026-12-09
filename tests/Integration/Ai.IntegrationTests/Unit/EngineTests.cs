using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using Ai.Application;
using Ai.Application.Providers;
using Ai.Domain;
using Microsoft.Extensions.Logging.Abstractions;

namespace Ai.IntegrationTests.Unit;

/// <summary>A provider that answers from a script and remembers what it was sent.</summary>
internal sealed class ScriptedHandler(params Func<HttpRequestMessage, string, HttpResponseMessage>[] steps) : HttpMessageHandler
{
    private int _next;
    public List<(HttpRequestMessage Request, JsonObject Body)> Calls { get; } = [];

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var body = request.Content is null ? "{}" : await request.Content.ReadAsStringAsync(cancellationToken);
        Calls.Add((request, (JsonObject)JsonNode.Parse(body)!));
        var step = steps[Math.Min(_next++, steps.Length - 1)];
        return step(request, body);
    }

    public static HttpResponseMessage Json(string json, HttpStatusCode status = HttpStatusCode.OK) =>
        new(status) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
}

public sealed class ProviderAdapterTests
{
    private static readonly ModelCapabilities Caps = new(JsonSupport.Full, true, true, true);

    [Fact]
    public async Task The_openai_format_sends_the_messages_and_reads_the_text_and_the_token_counts()
    {
        var handler = new ScriptedHandler((_, _) => ScriptedHandler.Json("""
            {"model":"qwen3.8:27b","choices":[{"message":{"role":"assistant","content":"Merhaba"}}],
             "usage":{"prompt_tokens":120,"completion_tokens":8,"prompt_tokens_details":{"cached_tokens":100}}}
            """));
        var adapter = new OpenAiCompatibleChatModel(new HttpClient(handler));
        var result = await adapter.CompleteAsync(new ProviderConnection(ProviderKind.OpenAiCompatible, "http://10.8.0.2:8000/v1/", null),
            new ChatRequest("qwen3.8:27b", "Sistem", "Soru", 400, 0.2, ThinkingOff: true, JsonOutput: true, Caps), CancellationToken.None);

        Assert.Equal("Merhaba", result.Text);
        Assert.Equal((120, 8, 100), (result.InputTokens, result.OutputTokens, result.CachedInputTokens));
        var (request, body) = Assert.Single(handler.Calls);
        Assert.Equal("http://10.8.0.2:8000/v1/chat/completions", request.RequestUri!.ToString());
        Assert.Null(request.Headers.Authorization);
        Assert.Equal("system", body["messages"]![0]!["role"]!.GetValue<string>());
        Assert.Equal("Soru", body["messages"]![1]!["content"]!.GetValue<string>());
        Assert.Equal(400, body["max_tokens"]!.GetValue<int>());
        Assert.Equal("none", body["reasoning_effort"]!.GetValue<string>());
        Assert.Equal("json_object", body["response_format"]!["type"]!.GetValue<string>());
    }

    [Fact]
    public void Openai_itself_names_the_token_limit_differently_and_thinking_is_only_switched_off_where_it_can_be()
    {
        var request = new ChatRequest("gpt-x", "", "Soru", 300, 0.4, ThinkingOff: true, JsonOutput: false, Caps with { CanDisableThinking = false },
            Images: ["data:image/png;base64,AAAA"]);
        var body = OpenAiCompatibleChatModel.BuildBody(ProviderKind.OpenAi, request);
        Assert.Equal(300, body["max_completion_tokens"]!.GetValue<int>());
        Assert.Null(body["max_tokens"]);
        Assert.Null(body["reasoning_effort"]);
        Assert.Null(body["response_format"]);
        // No system text: one user message, with the image as a part.
        var message = Assert.Single(body["messages"]!.AsArray());
        Assert.Equal("image_url", message!["content"]![1]!["type"]!.GetValue<string>());
    }

    [Fact]
    public async Task Claude_goes_through_the_messages_api_with_its_key_and_a_long_system_text_is_cached()
    {
        var handler = new ScriptedHandler((_, _) => ScriptedHandler.Json("""
            {"model":"claude-x","content":[{"type":"text","text":"{\"questions\":[]}"}],
             "usage":{"input_tokens":20,"cache_creation_input_tokens":0,"cache_read_input_tokens":3000,"output_tokens":15}}
            """));
        var adapter = new AnthropicChatModel(new HttpClient(handler));
        var system = new string('k', AnthropicChatModel.CacheFromCharacters);
        var result = await adapter.CompleteAsync(new ProviderConnection(ProviderKind.Anthropic, "https://api.anthropic.com/v1", "sk-test"),
            new ChatRequest("claude-x", system, "Soru", 900, 0.4, false, true, Caps, ["data:image/jpeg;base64,/9j/AA"]), CancellationToken.None);

        Assert.Equal((3020, 15, 3000), (result.InputTokens, result.OutputTokens, result.CachedInputTokens));
        var (request, body) = Assert.Single(handler.Calls);
        Assert.Equal("https://api.anthropic.com/v1/messages", request.RequestUri!.ToString());
        Assert.Equal("sk-test", request.Headers.GetValues("x-api-key").Single());
        Assert.Equal(AnthropicChatModel.ApiVersion, request.Headers.GetValues("anthropic-version").Single());
        Assert.Equal("ephemeral", body["system"]![0]!["cache_control"]!["type"]!.GetValue<string>());
        Assert.Equal("image/jpeg", body["messages"]![0]!["content"]![0]!["source"]!["media_type"]!.GetValue<string>());
        Assert.Equal("Soru", body["messages"]![0]!["content"]![1]!["text"]!.GetValue<string>());
        // A short system text is not worth a cache entry.
        Assert.Null(AnthropicChatModel.BuildBody(new ChatRequest("claude-x", "Kısa", "Soru", 100, 0.4, false, false, Caps))["system"]![0]!["cache_control"]);
    }

    [Fact]
    public async Task Provider_failures_come_back_with_stable_codes()
    {
        async Task<ChatModelException> Fail(HttpStatusCode status) => await Assert.ThrowsAsync<ChatModelException>(() =>
            new OpenAiCompatibleChatModel(new HttpClient(new ScriptedHandler((_, _) => ScriptedHandler.Json("{\"error\":\"x\"}", status))))
                .CompleteAsync(new ProviderConnection(ProviderKind.OpenAi, "https://api.openai.com/v1", "k"), new ChatRequest("m", "", "s", 10, 0, false, false, Caps), CancellationToken.None));
        Assert.Equal("Ai.ProviderAuth", (await Fail(HttpStatusCode.Unauthorized)).Code);
        Assert.Equal("Ai.ProviderRateLimited", (await Fail(HttpStatusCode.TooManyRequests)).Code);
        Assert.Equal("Ai.ProviderNotFound", (await Fail(HttpStatusCode.NotFound)).Code);
        Assert.Equal("Ai.ProviderError", (await Fail(HttpStatusCode.BadGateway)).Code);

        var empty = await Assert.ThrowsAsync<ChatModelException>(() =>
            new OpenAiCompatibleChatModel(new HttpClient(new ScriptedHandler((_, _) => ScriptedHandler.Json("{\"choices\":[{\"message\":{\"content\":\"\"}}]}"))))
                .CompleteAsync(new ProviderConnection(ProviderKind.OpenAi, "https://api.openai.com/v1", "k"), new ChatRequest("m", "", "s", 10, 0, false, false, Caps), CancellationToken.None));
        Assert.Equal("Ai.ProviderEmpty", empty.Code);
        var unreadable = await Assert.ThrowsAsync<ChatModelException>(() =>
            new AnthropicChatModel(new HttpClient(new ScriptedHandler((_, _) => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("<html>") })))
                .CompleteAsync(new ProviderConnection(ProviderKind.Anthropic, "https://api.anthropic.com/v1", "k"), new ChatRequest("m", "", "s", 10, 0, false, false, Caps), CancellationToken.None));
        Assert.Equal("Ai.ProviderUnreadable", unreadable.Code);
    }

    private static HttpResponseMessage Events(string text) => new(HttpStatusCode.OK) { Content = new StringContent(text.Replace("\r\n", "\n"), Encoding.UTF8, "text/event-stream") };

    [Fact]
    public async Task Adapters_hand_the_answer_over_piece_by_piece_and_still_count_the_tokens()
    {
        var openAi = new ScriptedHandler((_, _) => Events("""
            data: {"model":"qwen3.8:27b","choices":[{"delta":{"role":"assistant","content":""}}]}

            data: {"choices":[{"delta":{"content":"Önce "}}]}

            : keep-alive

            data: {"choices":[{"delta":{"content":"paydaları eşitle."}}]}

            data: {"choices":[],"usage":{"prompt_tokens":40,"completion_tokens":6,"prompt_tokens_details":{"cached_tokens":8}}}

            data: [DONE]

            """));
        List<string> pieces = [];
        var result = await new OpenAiCompatibleChatModel(new HttpClient(openAi)).StreamAsync(new ProviderConnection(ProviderKind.OpenAiCompatible, "http://10.8.0.2:8000/v1", null),
            new ChatRequest("qwen3.8:27b", "Sistem", "Soru", 900, 0.3, true, false, Caps), piece => { pieces.Add(piece); return ValueTask.CompletedTask; }, CancellationToken.None);
        Assert.Equal(new[] { "Önce ", "paydaları eşitle." }, pieces.ToArray());
        Assert.Equal(("Önce paydaları eşitle.", 40, 6, 8, "qwen3.8:27b"), (result.Text, result.InputTokens, result.OutputTokens, result.CachedInputTokens, result.ModelReported));
        var body = Assert.Single(openAi.Calls).Body;
        Assert.True(body["stream"]!.GetValue<bool>());
        Assert.True(body["stream_options"]!["include_usage"]!.GetValue<bool>());

        var anthropic = new ScriptedHandler((_, _) => Events("""
            event: message_start
            data: {"type":"message_start","message":{"model":"claude-x","usage":{"input_tokens":20,"cache_creation_input_tokens":5,"cache_read_input_tokens":100,"output_tokens":1}}}

            event: content_block_start
            data: {"type":"content_block_start","index":0,"content_block":{"type":"text","text":""}}

            event: ping
            data: {"type":"ping"}

            event: content_block_delta
            data: {"type":"content_block_delta","index":0,"delta":{"type":"text_delta","text":"Ortak payda "}}

            event: content_block_delta
            data: {"type":"content_block_delta","index":0,"delta":{"type":"text_delta","text":"6 olur."}}

            event: message_delta
            data: {"type":"message_delta","delta":{"stop_reason":"end_turn"},"usage":{"output_tokens":9}}

            event: message_stop
            data: {"type":"message_stop"}

            """));
        pieces.Clear();
        result = await new AnthropicChatModel(new HttpClient(anthropic)).StreamAsync(new ProviderConnection(ProviderKind.Anthropic, "https://api.anthropic.com/v1", "sk-test"),
            new ChatRequest("claude-x", "Sistem", "Soru", 900, 0.3, false, false, Caps), piece => { pieces.Add(piece); return ValueTask.CompletedTask; }, CancellationToken.None);
        Assert.Equal(new[] { "Ortak payda ", "6 olur." }, pieces.ToArray());
        Assert.Equal(("Ortak payda 6 olur.", 125, 9, 100, "claude-x"), (result.Text, result.InputTokens, result.OutputTokens, result.CachedInputTokens, result.ModelReported));
        Assert.True(Assert.Single(anthropic.Calls).Body["stream"]!.GetValue<bool>());

        // A provider that reports an error half way, or refuses at the door, fails with a stable code.
        var broken = await Assert.ThrowsAsync<ChatModelException>(() => new AnthropicChatModel(new HttpClient(new ScriptedHandler((_, _) => Events("""
            event: content_block_delta
            data: {"type":"content_block_delta","index":0,"delta":{"type":"text_delta","text":"Yarım"}}

            event: error
            data: {"type":"error","error":{"type":"overloaded_error","message":"Overloaded"}}

            """)))).StreamAsync(new ProviderConnection(ProviderKind.Anthropic, "https://api.anthropic.com/v1", "k"), new ChatRequest("m", "", "s", 10, 0, false, false, Caps),
            _ => ValueTask.CompletedTask, CancellationToken.None));
        Assert.Equal("Ai.ProviderError", broken.Code);
        var limited = await Assert.ThrowsAsync<ChatModelException>(() => new OpenAiCompatibleChatModel(new HttpClient(new ScriptedHandler((_, _) => ScriptedHandler.Json("{}", HttpStatusCode.TooManyRequests))))
            .StreamAsync(new ProviderConnection(ProviderKind.OpenAi, "https://api.openai.com/v1", "k"), new ChatRequest("m", "", "s", 10, 0, false, false, Caps), _ => ValueTask.CompletedTask, CancellationToken.None));
        Assert.Equal("Ai.ProviderRateLimited", limited.Code);
    }

    [Fact]
    public void A_provider_key_is_stored_encrypted_and_needs_the_deployment_secret_to_read()
    {
        var protector = new ApiKeyProtector("ai-tests-key-encryption-secret-0123456789");
        var cipher = protector.Protect("sk-ant-very-secret");
        Assert.True(cipher.StartsWith("v1.", StringComparison.Ordinal));
        Assert.DoesNotContain("very-secret", cipher);
        Assert.NotEqual(cipher, protector.Protect("sk-ant-very-secret"));
        Assert.Equal("sk-ant-very-secret", protector.Unprotect(cipher));
        Assert.Null(protector.Unprotect(null));
        Assert.Throws<System.Security.Cryptography.AuthenticationTagMismatchException>(() =>
            new ApiKeyProtector("another-deployment-secret-0123456789-abcdef").Unprotect(cipher));
        Assert.Throws<InvalidOperationException>(() => new ApiKeyProtector("short"));
    }
}

public sealed class CompletionEngineTests
{
    internal static readonly DateTimeOffset Now = new(2026, 12, 9, 10, 0, 0, TimeSpan.Zero);

    internal sealed class FixedClock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => Now;
    }

    internal sealed class PlainKeys : IApiKeyProtector
    {
        public string Protect(string apiKey) => "plain:" + apiKey;
        public string? Unprotect(string? cipher) => cipher?["plain:".Length..];
    }

    internal sealed class FakeStore : IAiStore
    {
        public AiUse? Use;
        public AiPromptVersion? Prompt;
        public List<ModelWithProvider> Models = [];
        public decimal ApiCost;
        public List<AiUsageRecord> Ledger = [];

        public Task<AiUse?> FindUseAsync(string key, CancellationToken cancellationToken) => Task.FromResult(Use?.Key == key ? Use : null);
        public Task<AiPromptVersion?> PublishedPromptAsync(Guid useId, CancellationToken cancellationToken) => Task.FromResult(Prompt);
        public Task<IReadOnlyList<ModelWithProvider>> ModelsAsync(IReadOnlyList<Guid> modelIds, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<ModelWithProvider>>(Models.Where(item => modelIds.Contains(item.Model.Id)).ToList());
        public Task<decimal> ApiCostSinceAsync(DateTimeOffset from, CancellationToken cancellationToken) => Task.FromResult(ApiCost);
        public decimal UseApiCost;
        public AiSettings? Settings;
        public Task<decimal> ApiCostSinceAsync(DateTimeOffset from, string useKey, CancellationToken cancellationToken) => Task.FromResult(UseApiCost);
        public Task<AiSettings?> SettingsAsync(CancellationToken cancellationToken) => Task.FromResult(Settings);
        public Task RecordAsync(AiUsageRecord record, CancellationToken cancellationToken) { Ledger.Add(record); return Task.CompletedTask; }
    }

    /// <summary>An adapter that answers per model id, so a test can script "the GPU is down, Claude answers".</summary>
    internal sealed class FakeChat(Func<ChatRequest, ChatResult> answer) : IChatModel
    {
        public List<(ProviderConnection Connection, ChatRequest Request)> Calls { get; } = [];
        public bool Handles(ProviderKind kind) => true;
        public Task<ChatResult> CompleteAsync(ProviderConnection connection, ChatRequest request, CancellationToken cancellationToken)
        {
            Calls.Add((connection, request));
            return Task.FromResult(answer(request));
        }
    }

    internal static (FakeStore Store, AiModel Local, AiModel Claude) World(DataClass useClass = DataClass.D0, bool json = true)
    {
        var gpu = AiProvider.Create("GX10", ProviderKind.OpenAiCompatible, "http://10.8.0.2:8000/v1", null, Now);
        var anthropic = AiProvider.Create("Anthropic", ProviderKind.Anthropic, "https://api.anthropic.com/v1", "plain:sk-test", Now);
        var all = new[] { DataClass.D0, DataClass.D1, DataClass.D2 };
        var local = AiModel.Create(gpu.Id, "Qwen", "qwen3.8:27b", new ModelCapabilities(JsonSupport.Limited, true, true, false), ModelPrices.Free, all, 2000, Now);
        var claude = AiModel.Create(anthropic.Id, "Claude", "claude-x", new ModelCapabilities(JsonSupport.Full, false, true, true), new ModelPrices(100m, 500m, 10m), all, 8000, Now);
        var use = AiUse.Create("content.question-draft", "Soru taslağı", "content", useClass, Now);
        use.Configure(RouteMode.Auto, [local.Id, claude.Id], 4000, 0.4, true, json, json ? ["questions", "questions[].stem"] : [], true, Now);
        var prompt = AiPromptVersion.Draft(use.Id, 3, "Sen bir soru yazarısın.", "{count} adet soru yaz. Ders: {lesson}", null, null, Now);
        prompt.Publish(null, Now);
        return (new FakeStore { Use = use, Prompt = prompt, Models = [new(local, gpu), new(claude, anthropic)] }, local, claude);
    }

    internal static CompletionEngine Engine(FakeStore store, IChatModel chat, AiOptions? options = null, LocalLoad? load = null) =>
        new(store, [chat], new PlainKeys(), options ?? new AiOptions(), new FixedClock(), NullLogger<CompletionEngine>.Instance, load);

    internal static CompleteRequest Request(RouteMode? route = null, DataClass? dataClass = null, Guid? model = null) =>
        new(new Dictionary<string, string> { ["count"] = "2", ["lesson"] = "Fizik" }, route, model, dataClass, null, null, null);

    internal const string Good = "{\"questions\":[{\"stem\":\"Basınç nedir?\"}]}";

    [Fact]
    public async Task A_request_fills_the_published_prompt_goes_to_our_server_first_and_lands_in_the_ledger()
    {
        var (store, local, _) = World();
        var chat = new FakeChat(_ => new ChatResult(Good, 300, 40, 0, null));
        var response = await Engine(store, chat).CompleteAsync("content", "Content.Question-Draft", Request(), "trace-1", CancellationToken.None);

        Assert.Equal("Qwen", response.Model);
        Assert.Equal(ProviderHosting.SelfHosted, response.Hosting);
        Assert.Equal(3, response.PromptVersion);
        Assert.Equal("Basınç nedir?", response.Json!.Value.GetProperty("questions")[0].GetProperty("stem").GetString());
        var (connection, sent) = Assert.Single(chat.Calls);
        Assert.Equal("2 adet soru yaz. Ders: Fizik", sent.UserText);
        Assert.Equal("qwen3.8:27b", sent.ModelId);
        // The use allows 4000 tokens, the model 2000: the smaller wins.
        Assert.Equal(2000, sent.MaxOutputTokens);
        Assert.Null(connection.ApiKey);
        var line = Assert.Single(store.Ledger);
        Assert.Equal((UsageOutcome.Ok, "content", "content.question-draft", 300, 40, 0m, local.Id), (line.Outcome, line.CallerService, line.UseKey, line.InputTokens, line.OutputTokens, line.Cost, line.ModelId!.Value));
        Assert.Equal("trace-1", line.TraceId);
    }

    [Fact]
    public async Task When_our_server_fails_content_falls_back_to_the_cloud_and_both_attempts_are_recorded_with_the_cost()
    {
        var (store, _, claude) = World();
        var chat = new FakeChat(request => request.ModelId == "qwen3.8:27b"
            ? throw new ChatModelException("Ai.ProviderUnreachable", "ulaşılamadı")
            : new ChatResult(Good, 1_000_000, 100_000, 400_000, "claude-x"));
        var response = await Engine(store, chat).CompleteAsync("content", "content.question-draft", Request(), null, CancellationToken.None);

        Assert.Equal("Claude", response.Model);
        Assert.Equal(1, response.Attempt);
        // 600k fresh × 100 + 400k cached × 10 + 100k out × 500, per million tokens.
        Assert.Equal(60m + 4m + 50m, response.Cost);
        Assert.Equal("sk-test", chat.Calls[1].Connection.ApiKey);
        Assert.Equal(2, store.Ledger.Count);
        Assert.Equal((UsageOutcome.Failed, "Ai.ProviderUnreachable", 0), (store.Ledger[0].Outcome, store.Ledger[0].ErrorCode, store.Ledger[0].Attempt));
        Assert.Equal((UsageOutcome.Ok, claude.Id, 114m), (store.Ledger[1].Outcome, store.Ledger[1].ModelId!.Value, store.Ledger[1].Cost));
    }

    private sealed class StreamingChat(Func<ChatRequest, Func<string, ValueTask>, Task<ChatResult>> stream) : IStreamingChatModel
    {
        public int Whole { get; private set; }
        public bool Handles(ProviderKind kind) => true;
        public Task<ChatResult> CompleteAsync(ProviderConnection connection, ChatRequest request, CancellationToken cancellationToken)
        {
            Whole++;
            return Task.FromResult(new ChatResult(Good, 10, 5, 0, null));
        }
        public Task<ChatResult> StreamAsync(ProviderConnection connection, ChatRequest request, Func<string, ValueTask> onText, CancellationToken cancellationToken) => stream(request, onText);
    }

    [Fact]
    public async Task A_streamed_answer_arrives_in_pieces_and_a_break_half_way_never_moves_to_another_model()
    {
        var (store, local, _) = World(json: false);
        List<string> pieces = [];
        ValueTask Collect(string piece) { pieces.Add(piece); return ValueTask.CompletedTask; }
        var chat = new StreamingChat(async (_, emit) => { await emit("Mer"); await emit("haba"); return new ChatResult("Merhaba", 30, 4, 0, null); });
        var response = await Engine(store, chat).CompleteAsync("content", "content.question-draft", Request(), null, CancellationToken.None, new CompletionOptions(OnText: Collect));
        Assert.Equal(("Merhaba", "Qwen"), (response.Text, response.Model));
        Assert.Equal(new[] { "Mer", "haba" }, pieces.ToArray());
        Assert.Equal((UsageOutcome.Ok, 30, 4), (Assert.Single(store.Ledger).Outcome, store.Ledger[0].InputTokens, store.Ledger[0].OutputTokens));

        // An adapter that cannot stream answers whole: one piece.
        pieces.Clear();
        await Engine(store, new FakeChat(_ => new ChatResult("Tek parça", 5, 2, 0, null))).CompleteAsync("content", "content.question-draft", Request(), null, CancellationToken.None,
            new CompletionOptions(OnText: Collect));
        Assert.Equal(new[] { "Tek parça" }, pieces.ToArray());

        // Failing before the first piece falls back as usual; failing after it stops: the reader already saw half.
        store.Ledger.Clear(); pieces.Clear();
        var calls = 0;
        var early = new StreamingChat(async (request, emit) =>
        {
            if (++calls == 1) throw new ChatModelException("Ai.ProviderUnreachable", "ulaşılamadı");
            await emit("Bulut");
            return new ChatResult("Bulut", 10, 1, 0, null);
        });
        Assert.Equal("Claude", (await Engine(store, early).CompleteAsync("content", "content.question-draft", Request(), null, CancellationToken.None, new CompletionOptions(OnText: Collect))).Model);
        Assert.Equal(new[] { "Bulut" }, pieces.ToArray());

        store.Ledger.Clear(); calls = 0;
        var late = new StreamingChat(async (_, emit) => { calls++; await emit("Yarım"); throw new ChatModelException("Ai.ProviderUnreachable", "koptu"); });
        var problem = await Assert.ThrowsAsync<AiProblem>(() => Engine(store, late).CompleteAsync("content", "content.question-draft", Request(), null, CancellationToken.None,
            new CompletionOptions(OnText: Collect)));
        Assert.Equal((CompletionEngine.StreamBroken, 502, 1), (problem.Code, problem.Status, calls));
        Assert.Equal((UsageOutcome.Failed, "Ai.ProviderUnreachable", local.Id), (Assert.Single(store.Ledger).Outcome, store.Ledger[0].ErrorCode, store.Ledger[0].ModelId!.Value));

        // A JSON use is checked whole before anyone sees it: no pieces, the ordinary call.
        var (jsonStore, _, _) = World();
        pieces.Clear();
        var jsonChat = new StreamingChat((_, _) => throw new InvalidOperationException("a JSON use must not stream"));
        await Engine(jsonStore, jsonChat).CompleteAsync("content", "content.question-draft", Request(), null, CancellationToken.None, new CompletionOptions(OnText: Collect));
        Assert.Equal((1, 0), (jsonChat.Whole, pieces.Count));
    }

    [Fact]
    public async Task Student_text_never_falls_back_to_the_cloud_when_our_server_fails()
    {
        var (store, _, _) = World(DataClass.D2, json: false);
        var chat = new FakeChat(_ => throw new ChatModelException("Ai.ProviderTimeout", "zaman aşımı"));
        var problem = await Assert.ThrowsAsync<AiProblem>(() => Engine(store, chat).CompleteAsync("content", "content.question-draft", Request(dataClass: DataClass.D2), null, CancellationToken.None));

        Assert.Equal("Ai.AllModelsFailed", problem.Code);
        Assert.Equal(502, problem.Status);
        // Only the local model was tried; Claude was never called.
        Assert.Equal("qwen3.8:27b", Assert.Single(chat.Calls).Request.ModelId);
        Assert.Equal(UsageOutcome.Failed, Assert.Single(store.Ledger).Outcome);

        // Asking for the API with student text is refused before any model is called, and the refusal is recorded.
        chat.Calls.Clear(); store.Ledger.Clear();
        var refused = await Assert.ThrowsAsync<AiProblem>(() => Engine(store, chat).CompleteAsync("content", "content.question-draft", Request(RouteMode.Api, DataClass.D2), null, CancellationToken.None));
        Assert.Equal("Ai.CloudNotAllowed", refused.Code);
        Assert.Empty(chat.Calls);
        Assert.Equal((UsageOutcome.Refused, "Ai.CloudNotAllowed"), (store.Ledger[0].Outcome, store.Ledger[0].ErrorCode));
    }

    [Fact]
    public async Task An_answer_that_breaks_the_contract_is_asked_again_once_and_then_the_next_model_is_tried()
    {
        var (store, _, _) = World();
        var localCalls = 0;
        var chat = new FakeChat(request =>
        {
            if (request.ModelId != "qwen3.8:27b") return new ChatResult(Good, 50, 20, 0, null);
            localCalls++;
            return new ChatResult(localCalls == 1 ? "Elbette! İşte sorular: Basınç nedir?" : "{\"questions\":[{\"kök\":\"eksik alan\"}]}", 100, 10, 0, null);
        });
        var response = await Engine(store, chat).CompleteAsync("content", "content.question-draft", Request(), null, CancellationToken.None);

        Assert.Equal("Claude", response.Model);
        Assert.Equal(3, chat.Calls.Count);
        Assert.Contains("yalnız geçerli bir JSON", chat.Calls[1].Request.UserText);
        // The failed model's two calls are one ledger line with both calls' tokens.
        Assert.Equal((UsageOutcome.Failed, "Ai.OutputInvalid", 200, 20), (store.Ledger[0].Outcome, store.Ledger[0].ErrorCode, store.Ledger[0].InputTokens, store.Ledger[0].OutputTokens));

        // A second try that keeps the contract is accepted from the same model.
        var (store2, _, _) = World();
        var tries = 0;
        var chat2 = new FakeChat(_ => new ChatResult(++tries == 1 ? "bozuk" : Good, 100, 10, 0, null));
        var second = await Engine(store2, chat2).CompleteAsync("content", "content.question-draft", Request(), null, CancellationToken.None);
        Assert.Equal(("Qwen", 200, 20), (second.Model, second.InputTokens, second.OutputTokens));
    }

    [Fact]
    public async Task A_spent_budget_keeps_auto_on_our_server_and_refuses_a_request_for_the_api()
    {
        var (store, _, claude) = World();
        store.ApiCost = 10_000m;
        var chat = new FakeChat(_ => new ChatResult(Good, 10, 10, 0, null));
        Assert.Equal("Qwen", (await Engine(store, chat).CompleteAsync("content", "content.question-draft", Request(), null, CancellationToken.None)).Model);
        var problem = await Assert.ThrowsAsync<AiProblem>(() => Engine(store, chat).CompleteAsync("content", "content.question-draft", Request(RouteMode.Api), null, CancellationToken.None));
        Assert.Equal(("Ai.BudgetSpent", 429), (problem.Code, problem.Status));
        // Below the budget the person's pick goes to Claude directly.
        store.ApiCost = 9_999m;
        Assert.Equal("Claude", (await Engine(store, chat).CompleteAsync("content", "content.question-draft", Request(model: claude.Id), null, CancellationToken.None)).Model);
        // A budget of zero switches the cloud off.
        Assert.Equal("Ai.BudgetSpent", (await Assert.ThrowsAsync<AiProblem>(() => Engine(store, chat, new AiOptions { MonthlyApiBudget = 0 })
            .CompleteAsync("content", "content.question-draft", Request(RouteMode.Api), null, CancellationToken.None))).Code);
    }

    [Fact]
    public async Task Only_the_owning_service_calls_a_use_and_unknown_uses_missing_prompts_and_variables_are_refused()
    {
        var (store, _, _) = World();
        var chat = new FakeChat(_ => new ChatResult(Good, 10, 10, 0, null));
        var engine = Engine(store, chat);
        Assert.Equal(("Ai.UseOwner", 403), await Code(() => engine.CompleteAsync("coaching", "content.question-draft", Request(), null, CancellationToken.None)));
        Assert.Equal(("Ai.UseUnknown", 404), await Code(() => engine.CompleteAsync("content", "content.unknown", Request(), null, CancellationToken.None)));
        Assert.Equal(("Ai.PromptVariables", 400), await Code(() => engine.CompleteAsync("content", "content.question-draft",
            new CompleteRequest(new Dictionary<string, string> { ["count"] = "2" }, null, null, null, null, null, null), null, CancellationToken.None)));
        Assert.Equal(("Ai.DataClassMismatch", 403), await Code(() => engine.CompleteAsync("content", "content.question-draft", Request(dataClass: DataClass.D2), null, CancellationToken.None)));
        store.Prompt = null;
        Assert.Equal(("Ai.PromptMissing", 503), await Code(() => engine.CompleteAsync("content", "content.question-draft", Request(), null, CancellationToken.None)));
        Assert.Empty(chat.Calls);
        // Every refusal of a known use is in the ledger; the unknown use is not (there is nothing to attribute it to).
        Assert.Equal(4, store.Ledger.Count);
        Assert.True(store.Ledger.All(line => line.Outcome == UsageOutcome.Refused));

        static async Task<(string, int)> Code(Func<Task> call)
        {
            var problem = await Assert.ThrowsAsync<AiProblem>(call);
            return (problem.Code, problem.Status);
        }
    }
}
