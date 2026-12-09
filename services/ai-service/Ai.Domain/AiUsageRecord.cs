namespace Ai.Domain;

public enum UsageOutcome
{
    Ok,
    /// <summary>The provider failed or answered something unusable.</summary>
    Failed,
    /// <summary>Refused before any model was called (policy, budget, no model).</summary>
    Refused
}

/// <summary>
/// One line of the usage and cost ledger (ADR-005): every attempt, including fallbacks and failures. It holds no
/// prompt or answer text and no person's name, so it can be kept for two years.
/// </summary>
public sealed class AiUsageRecord
{
    private AiUsageRecord() { }

    public Guid Id { get; private set; }
    public DateTimeOffset At { get; private set; }
    public string CallerService { get; private set; } = "";
    public string UseKey { get; private set; } = "";
    public int PromptVersion { get; private set; }
    public Guid? ProviderId { get; private set; }
    public Guid? ModelId { get; private set; }
    public string ProviderName { get; private set; } = "";
    public string ModelName { get; private set; } = "";
    public ProviderHosting? Hosting { get; private set; }
    public DataClass DataClass { get; private set; }
    public Guid? InstitutionId { get; private set; }
    public int InputTokens { get; private set; }
    public int OutputTokens { get; private set; }
    public int CachedInputTokens { get; private set; }
    /// <summary>Turkish lira, from the model's prices at the time of the call.</summary>
    public decimal Cost { get; private set; }
    public int DurationMs { get; private set; }
    /// <summary>0 for the first model tried, 1 for the first fallback, and so on.</summary>
    public int Attempt { get; private set; }
    public UsageOutcome Outcome { get; private set; }
    public string? ErrorCode { get; private set; }
    public string? TraceId { get; private set; }

    public static AiUsageRecord Refused(DateTimeOffset at, string callerService, string useKey, DataClass dataClass, Guid? institutionId, string errorCode, string? traceId) => new()
    {
        Id = Guid.NewGuid(), At = at, CallerService = Clip(callerService, 60), UseKey = Clip(useKey, AiUse.MaxKeyLength), DataClass = dataClass,
        InstitutionId = institutionId, Outcome = UsageOutcome.Refused, ErrorCode = Clip(errorCode, 80), TraceId = traceId is null ? null : Clip(traceId, 64)
    };

    public static AiUsageRecord Attempted(DateTimeOffset at, string callerService, AiUse use, int promptVersion, AiProvider provider, AiModel model,
        DataClass dataClass, Guid? institutionId, int attempt, int inputTokens, int outputTokens, int cachedInputTokens, int durationMs,
        string? errorCode, string? traceId) => new()
    {
        Id = Guid.NewGuid(), At = at, CallerService = Clip(callerService, 60), UseKey = use.Key, PromptVersion = promptVersion,
        ProviderId = provider.Id, ModelId = model.Id, ProviderName = provider.Name, ModelName = model.Name, Hosting = provider.Hosting,
        DataClass = dataClass, InstitutionId = institutionId, Attempt = attempt,
        InputTokens = Math.Max(0, inputTokens), OutputTokens = Math.Max(0, outputTokens), CachedInputTokens = Math.Max(0, cachedInputTokens),
        Cost = model.Prices.Cost(Math.Max(0, inputTokens), Math.Max(0, outputTokens), Math.Max(0, cachedInputTokens)),
        DurationMs = Math.Max(0, durationMs), Outcome = errorCode is null ? UsageOutcome.Ok : UsageOutcome.Failed,
        ErrorCode = errorCode is null ? null : Clip(errorCode, 80), TraceId = traceId is null ? null : Clip(traceId, 64)
    };

    private static string Clip(string value, int length) => value.Length <= length ? value : value[..length];
}
