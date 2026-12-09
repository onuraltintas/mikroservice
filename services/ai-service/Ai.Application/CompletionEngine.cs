using System.Diagnostics;
using System.Text.Json;
using Ai.Domain;
using Microsoft.Extensions.Logging;

namespace Ai.Application;

public sealed class AiOptions
{
    public const string Section = "Ai";
    /// <summary>ADR-005 decision 12: Turkish lira a month for cloud APIs; 0 switches the cloud off.</summary>
    public decimal MonthlyApiBudget { get; set; } = 10_000m;
    /// <summary>
    /// ADR-005 decision 5: D1 and D2 go to a cloud only when this is on. It stays off until the legal package
    /// (standard contracts, notices) is done; masking and the institution setting come with A4.
    /// </summary>
    public bool PersonalDataToCloud { get; set; }
    public int ProviderTimeoutSeconds { get; set; } = 120;
    /// <summary>Seconds the job worker sleeps when the queue is empty.</summary>
    public int JobPollSeconds { get; set; } = 2;
}

/// <summary>
/// ADR-005 decision 7: how many calls our own server has in flight right now. One instance for the whole service; the
/// engine counts every local call, the router reads it for "Auto" requests and the job worker for batch work.
/// </summary>
public sealed class LocalLoad
{
    private int _inFlight;
    public int InFlight => Volatile.Read(ref _inFlight);
    public IDisposable Enter()
    {
        Interlocked.Increment(ref _inFlight);
        return new Leave(this);
    }

    private sealed class Leave(LocalLoad load) : IDisposable
    {
        private int _done;
        public void Dispose()
        {
            if (Interlocked.Exchange(ref _done, 1) == 0) Interlocked.Decrement(ref load._inFlight);
        }
    }
}

/// <param name="Prompt">Run this version instead of the published one (evaluation of a draft).</param>
/// <param name="AnyCaller">The use belongs to ai-service itself (verifiers, evaluation): any service may reach it.</param>
/// <param name="Avoid">Prefer a model that does not run where the checked text was produced (decision 9).</param>
/// <param name="PersonalDataToCloud">Narrows the deployment's switch for this call (the panel's and the institution's settings); it can never widen it.</param>
/// <param name="OnText">The answer piece by piece as the model writes it (A4). Not for JSON uses: their answer is checked whole first.</param>
public sealed record CompletionOptions(AiPromptVersion? Prompt = null, bool AnyCaller = false, ProviderHosting? Avoid = null, bool? PersonalDataToCloud = null,
    Func<string, ValueTask>? OnText = null);

/// <summary>What the engine reads and writes; the database sits behind it.</summary>
public interface IAiStore
{
    Task<AiUse?> FindUseAsync(string key, CancellationToken cancellationToken);
    Task<AiPromptVersion?> PublishedPromptAsync(Guid useId, CancellationToken cancellationToken);
    Task<IReadOnlyList<ModelWithProvider>> ModelsAsync(IReadOnlyList<Guid> modelIds, CancellationToken cancellationToken);
    /// <summary>Cloud spending since <paramref name="from"/>, in Turkish lira.</summary>
    Task<decimal> ApiCostSinceAsync(DateTimeOffset from, CancellationToken cancellationToken);
    /// <summary>Cloud spending of one use since <paramref name="from"/>.</summary>
    Task<decimal> ApiCostSinceAsync(DateTimeOffset from, string useKey, CancellationToken cancellationToken);
    /// <summary>The panel's settings; null until the admin saves them for the first time.</summary>
    Task<AiSettings?> SettingsAsync(CancellationToken cancellationToken);
    Task RecordAsync(AiUsageRecord record, CancellationToken cancellationToken);
}

public sealed record ModelWithProvider(AiModel Model, AiProvider Provider);

/// <summary>
/// ADR-005: one request from a service, start to finish. Find the use and its published prompt, fill the variables,
/// let the router pick the models the data may go to, call them in order, check the answer against the output
/// contract, and write every attempt to the ledger.
/// </summary>
public sealed class CompletionEngine(IAiStore store, IEnumerable<IChatModel> chatModels, IApiKeyProtector keys, AiOptions options,
    TimeProvider clock, ILogger<CompletionEngine> logger, LocalLoad? localLoad = null) : IAiCompletions
{
    public const string StreamBroken = "Ai.StreamBroken";
    public const string JsonReminder = "\n\nYanıtın yalnız geçerli bir JSON nesnesi olmalı; başka metin yazma.";

    private readonly LocalLoad _load = localLoad ?? new LocalLoad();

    public async Task<CompleteResponse> CompleteAsync(string callerService, string useKey, CompleteRequest request, string? traceId, CancellationToken cancellationToken,
        CompletionOptions? call = null)
    {
        var dataClass = request.DataClass ?? DataClass.D0;
        var use = await store.FindUseAsync((useKey ?? "").Trim().ToLowerInvariant(), cancellationToken)
            ?? throw AiProblem.NotFound("Ai.UseUnknown", "Bu kullanım alanı kayıtlı değil.");
        try
        {
            if (call?.AnyCaller != true && !string.Equals(use.OwnerService, callerService, StringComparison.OrdinalIgnoreCase))
                throw AiProblem.Forbidden("Ai.UseOwner", "Bu kullanım alanı başka bir servise ait.");
            var prompt = call?.Prompt ?? await store.PublishedPromptAsync(use.Id, cancellationToken)
                ?? throw new AiProblem("Ai.PromptMissing", "Bu kullanım alanının yayımlanmış bir istemi yok.", 503);
            var variables = request.Variables ?? [];
            var userText = PromptTemplate.Render(prompt.UserTemplate, variables);
            var systemText = PromptTemplate.Render(prompt.SystemText, variables);
            var images = request.Images is { Count: > 0 } ? request.Images : null;

            var models = await store.ModelsAsync(use.Models, cancellationToken);
            var monthStart = MonthStart(clock.GetUtcNow());
            var settings = await store.SettingsAsync(cancellationToken) ?? AiSettings.Default(options.MonthlyApiBudget);
            var budgetLeft = settings.MonthlyApiBudget > 0 && await store.ApiCostSinceAsync(monthStart, cancellationToken) < settings.MonthlyApiBudget;
            // The use's own share of the budget (decision 12): spent, it behaves like a spent budget for this use only.
            if (budgetLeft && use.MonthlyApiBudget is { } quota)
                budgetLeft = quota > 0 && await store.ApiCostSinceAsync(monthStart, use.Key, cancellationToken) < quota;
            var plan = ModelRouter.Plan(use,
                new RouteRequest(request.Route ?? use.DefaultRoute, request.ModelId, dataClass, images is not null,
                    options.PersonalDataToCloud && (call?.PersonalDataToCloud ?? true), budgetLeft,
                    _load.InFlight >= settings.LocalQueueLimit, call?.Avoid),
                [.. models.Select(item => new RouteCandidate(item.Model.Id, item.Provider.Hosting, item.Model.IsActive && item.Provider.IsActive,
                    item.Model.Allowed, item.Model.Capabilities))]);

            var byId = models.ToDictionary(item => item.Model.Id);
            ChatModelException? last = null;
            for (var attempt = 0; attempt < plan.Count; attempt++)
            {
                var (model, provider) = byId[plan[attempt]];
                var adapter = chatModels.FirstOrDefault(candidate => candidate.Handles(provider.Kind));
                if (adapter is null) continue;
                // A model with its own variant of the prompt gets that wording (decision 8); the variables are the same.
                var (ownSystem, ownUser) = prompt.TextFor(model.Id);
                if (!ReferenceEquals(ownUser, prompt.UserTemplate))
                    (systemText, userText) = (PromptTemplate.Render(ownSystem, variables), PromptTemplate.Render(ownUser, variables));
                else if (attempt > 0)
                    (systemText, userText) = (PromptTemplate.Render(prompt.SystemText, variables), PromptTemplate.Render(prompt.UserTemplate, variables));
                var chat = new ChatRequest(model.ModelId, systemText, userText, Math.Min(use.MaxOutputTokens, model.MaxOutputTokens), use.Temperature,
                    use.ThinkingOff, use.JsonOutput, model.Capabilities, images);
                var connection = new ProviderConnection(provider.Kind, provider.BaseUrl, keys.Unprotect(provider.ApiKeyCipher));
                var watch = Stopwatch.StartNew();
                int input = 0, output = 0, cached = 0;
                using var slot = provider.Hosting == ProviderHosting.SelfHosted ? _load.Enter() : null;
                var streamed = false;
                Func<string, ValueTask>? emit = call?.OnText is { } onText && !use.JsonOutput ? piece => { streamed = true; return onText(piece); } : null;
                try
                {
                    var result = await CallAsync(adapter, connection, chat, cancellationToken, emit);
                    (input, output, cached) = (result.InputTokens, result.OutputTokens, result.CachedInputTokens);
                    JsonElement? json = null;
                    if (use.JsonOutput)
                    {
                        // A model that slips once usually keeps to JSON when told again; a second miss moves to the next model.
                        if (!TryReadJson(result.Text, use, out json, out var problem))
                        {
                            logger.LogWarning("AI answer for {Use} from {Model} broke the output contract: {Problem}", use.Key, model.Name, problem);
                            var again = await CallAsync(adapter, connection, chat with { UserText = userText + JsonReminder }, cancellationToken);
                            (input, output, cached) = (input + again.InputTokens, output + again.OutputTokens, cached + again.CachedInputTokens);
                            if (!TryReadJson(again.Text, use, out json, out problem))
                                throw new ChatModelException("Ai.OutputInvalid", $"Model yanıtı beklenen biçimde değil: {problem}");
                            result = again;
                        }
                    }
                    var record = AiUsageRecord.Attempted(clock.GetUtcNow(), callerService, use, prompt.Version, provider, model, dataClass, request.InstitutionId,
                        attempt, input, output, cached, (int)watch.ElapsedMilliseconds, null, traceId);
                    await store.RecordAsync(record, cancellationToken);
                    Tag(use, provider, model, record);
                    return new CompleteResponse(result.Text, json, provider.Name, model.Name, provider.Hosting, prompt.Version, input, output, record.Cost,
                        record.DurationMs, attempt, traceId);
                }
                catch (ChatModelException exception)
                {
                    last = exception;
                    logger.LogWarning(exception, "AI call for {Use} to {Provider}/{Model} failed with {Code}", use.Key, provider.Name, model.Name, exception.Code);
                    await store.RecordAsync(AiUsageRecord.Attempted(clock.GetUtcNow(), callerService, use, prompt.Version, provider, model, dataClass,
                        request.InstitutionId, attempt, input, output, cached, (int)watch.ElapsedMilliseconds, exception.Code, traceId), cancellationToken);
                    // Half an answer is already on the reader's screen: another model cannot take over from the middle.
                    if (streamed) throw new AiProblem(StreamBroken, "Yanıt yarıda kesildi; yeniden deneyin.", 502);
                }
            }
            throw new AiProblem("Ai.AllModelsFailed", last is null ? "Bu sağlayıcı türü için bağdaştırıcı yok."
                : "Yapay zekâ servisi şu an yanıt veremedi; biraz sonra yeniden deneyin.", 502);
        }
        catch (AiProblem problem) when (problem.Code is not ("Ai.AllModelsFailed" or StreamBroken))
        {
            await store.RecordAsync(AiUsageRecord.Refused(clock.GetUtcNow(), callerService, use.Key, dataClass, request.InstitutionId, problem.Code, traceId), cancellationToken);
            throw;
        }
    }

    private async Task<ChatResult> CallAsync(IChatModel adapter, ProviderConnection connection, ChatRequest chat, CancellationToken cancellationToken,
        Func<string, ValueTask>? emit = null)
    {
        using var limited = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limited.CancelAfter(TimeSpan.FromSeconds(Math.Clamp(options.ProviderTimeoutSeconds, 5, 900)));
        try
        {
            if (emit is null) return await adapter.CompleteAsync(connection, chat, limited.Token);
            if (adapter is IStreamingChatModel streaming) return await streaming.StreamAsync(connection, chat, emit, limited.Token);
            // An adapter that cannot stream answers whole; the reader gets it in one piece.
            var whole = await adapter.CompleteAsync(connection, chat, limited.Token);
            await emit(whole.Text);
            return whole;
        }
        catch (OperationCanceledException exception) when (!cancellationToken.IsCancellationRequested)
        {
            throw new ChatModelException("Ai.ProviderTimeout", "Sağlayıcı zamanında yanıt vermedi.", inner: exception);
        }
    }

    private static bool TryReadJson(string text, AiUse use, out JsonElement? json, out string problem)
    {
        json = null;
        problem = "";
        if (!JsonContract.TryExtract(text, out var document) || document is null)
        {
            problem = "JSON bulunamadı";
            return false;
        }
        using (document)
        {
            var missing = JsonContract.Missing(document.RootElement, use.RequiredPaths);
            if (missing.Count > 0)
            {
                problem = "eksik alanlar: " + string.Join(", ", missing);
                return false;
            }
            json = document.RootElement.Clone();
            return true;
        }
    }

    /// <summary>OpenTelemetry GenAI names on the current span, so traces and dashboards read them without custom parsing.</summary>
    private static void Tag(AiUse use, AiProvider provider, AiModel model, AiUsageRecord record)
    {
        var activity = Activity.Current;
        if (activity is null) return;
        activity.SetTag("gen_ai.operation.name", "chat");
        activity.SetTag("gen_ai.provider.name", provider.Kind.ToString().ToLowerInvariant());
        activity.SetTag("gen_ai.request.model", model.ModelId);
        activity.SetTag("gen_ai.usage.input_tokens", record.InputTokens);
        activity.SetTag("gen_ai.usage.output_tokens", record.OutputTokens);
        activity.SetTag("eduplatform.ai.use", use.Key);
        activity.SetTag("eduplatform.ai.hosting", provider.Hosting.ToString());
    }

    public static DateTimeOffset MonthStart(DateTimeOffset now) => new(now.Year, now.Month, 1, 0, 0, 0, TimeSpan.Zero);
}
