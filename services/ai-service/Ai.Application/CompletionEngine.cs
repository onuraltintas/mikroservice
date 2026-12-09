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
}

/// <summary>What the engine reads and writes; the database sits behind it.</summary>
public interface IAiStore
{
    Task<AiUse?> FindUseAsync(string key, CancellationToken cancellationToken);
    Task<AiPromptVersion?> PublishedPromptAsync(Guid useId, CancellationToken cancellationToken);
    Task<IReadOnlyList<ModelWithProvider>> ModelsAsync(IReadOnlyList<Guid> modelIds, CancellationToken cancellationToken);
    /// <summary>Cloud spending since <paramref name="from"/>, in Turkish lira.</summary>
    Task<decimal> ApiCostSinceAsync(DateTimeOffset from, CancellationToken cancellationToken);
    Task RecordAsync(AiUsageRecord record, CancellationToken cancellationToken);
}

public sealed record ModelWithProvider(AiModel Model, AiProvider Provider);

/// <summary>
/// ADR-005: one request from a service, start to finish. Find the use and its published prompt, fill the variables,
/// let the router pick the models the data may go to, call them in order, check the answer against the output
/// contract, and write every attempt to the ledger.
/// </summary>
public sealed class CompletionEngine(IAiStore store, IEnumerable<IChatModel> chatModels, IApiKeyProtector keys, AiOptions options,
    TimeProvider clock, ILogger<CompletionEngine> logger) : IAiCompletions
{
    public const string JsonReminder = "\n\nYanıtın yalnız geçerli bir JSON nesnesi olmalı; başka metin yazma.";

    public async Task<CompleteResponse> CompleteAsync(string callerService, string useKey, CompleteRequest request, string? traceId, CancellationToken cancellationToken)
    {
        var dataClass = request.DataClass ?? DataClass.D0;
        var use = await store.FindUseAsync((useKey ?? "").Trim().ToLowerInvariant(), cancellationToken)
            ?? throw AiProblem.NotFound("Ai.UseUnknown", "Bu kullanım alanı kayıtlı değil.");
        try
        {
            if (!string.Equals(use.OwnerService, callerService, StringComparison.OrdinalIgnoreCase))
                throw AiProblem.Forbidden("Ai.UseOwner", "Bu kullanım alanı başka bir servise ait.");
            var prompt = await store.PublishedPromptAsync(use.Id, cancellationToken)
                ?? throw new AiProblem("Ai.PromptMissing", "Bu kullanım alanının yayımlanmış bir istemi yok.", 503);
            var variables = request.Variables ?? [];
            var userText = PromptTemplate.Render(prompt.UserTemplate, variables);
            var systemText = PromptTemplate.Render(prompt.SystemText, variables);
            var images = request.Images is { Count: > 0 } ? request.Images : null;

            var models = await store.ModelsAsync(use.Models, cancellationToken);
            var monthStart = MonthStart(clock.GetUtcNow());
            var budgetLeft = options.MonthlyApiBudget > 0 && await store.ApiCostSinceAsync(monthStart, cancellationToken) < options.MonthlyApiBudget;
            var plan = ModelRouter.Plan(use,
                new RouteRequest(request.Route ?? use.DefaultRoute, request.ModelId, dataClass, images is not null, options.PersonalDataToCloud, budgetLeft),
                [.. models.Select(item => new RouteCandidate(item.Model.Id, item.Provider.Hosting, item.Model.IsActive && item.Provider.IsActive,
                    item.Model.Allowed, item.Model.Capabilities))]);

            var byId = models.ToDictionary(item => item.Model.Id);
            ChatModelException? last = null;
            for (var attempt = 0; attempt < plan.Count; attempt++)
            {
                var (model, provider) = byId[plan[attempt]];
                var adapter = chatModels.FirstOrDefault(candidate => candidate.Handles(provider.Kind));
                if (adapter is null) continue;
                var chat = new ChatRequest(model.ModelId, systemText, userText, Math.Min(use.MaxOutputTokens, model.MaxOutputTokens), use.Temperature,
                    use.ThinkingOff, use.JsonOutput, model.Capabilities, images);
                var connection = new ProviderConnection(provider.Kind, provider.BaseUrl, keys.Unprotect(provider.ApiKeyCipher));
                var watch = Stopwatch.StartNew();
                int input = 0, output = 0, cached = 0;
                try
                {
                    var result = await CallAsync(adapter, connection, chat, cancellationToken);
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
                }
            }
            throw new AiProblem("Ai.AllModelsFailed", last is null ? "Bu sağlayıcı türü için bağdaştırıcı yok."
                : "Yapay zekâ servisi şu an yanıt veremedi; biraz sonra yeniden deneyin.", 502);
        }
        catch (AiProblem problem) when (problem.Code != "Ai.AllModelsFailed")
        {
            await store.RecordAsync(AiUsageRecord.Refused(clock.GetUtcNow(), callerService, use.Key, dataClass, request.InstitutionId, problem.Code, traceId), cancellationToken);
            throw;
        }
    }

    private async Task<ChatResult> CallAsync(IChatModel adapter, ProviderConnection connection, ChatRequest chat, CancellationToken cancellationToken)
    {
        using var limited = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limited.CancelAfter(TimeSpan.FromSeconds(Math.Clamp(options.ProviderTimeoutSeconds, 5, 900)));
        try
        {
            return await adapter.CompleteAsync(connection, chat, limited.Token);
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
