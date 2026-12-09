namespace Ai.Domain;

/// <summary>What a model can do and what it costs (ADR-005 decision 4).</summary>
/// <param name="Json">How well it keeps to a JSON schema.</param>
/// <param name="CanDisableThinking">Accepts "no thinking" (reasoning effort none) for a faster first answer.</param>
/// <param name="PromptCache">Reuses a long shared prompt start (Claude cache_control, vLLM prefix cache).</param>
/// <param name="Vision">Reads images.</param>
public sealed record ModelCapabilities(JsonSupport Json, bool CanDisableThinking, bool PromptCache, bool Vision);

/// <summary>Prices in Turkish lira per one million tokens.</summary>
public sealed record ModelPrices(decimal InputPerMillion, decimal OutputPerMillion, decimal CachedInputPerMillion)
{
    public static readonly ModelPrices Free = new(0, 0, 0);

    public decimal Cost(int inputTokens, int outputTokens, int cachedInputTokens)
    {
        var fresh = Math.Max(0, inputTokens - cachedInputTokens);
        return Math.Round((fresh * InputPerMillion + cachedInputTokens * CachedInputPerMillion + outputTokens * OutputPerMillion) / 1_000_000m, 6);
    }
}

/// <summary>A model of a provider, as the panel lists it. Every field is managed in the panel.</summary>
public sealed class AiModel
{
    public const int MaxNameLength = 80;
    public const int MaxModelIdLength = 120;

    private AiModel() { }

    public Guid Id { get; private set; }
    public Guid ProviderId { get; private set; }
    /// <summary>The name in the panel, e.g. "Qwen 3.8 27B (GX10)".</summary>
    public string Name { get; private set; } = "";
    /// <summary>The provider's model id, e.g. "claude-sonnet-5-5".</summary>
    public string ModelId { get; private set; } = "";
    public JsonSupport Json { get; private set; }
    public bool CanDisableThinking { get; private set; }
    public bool PromptCache { get; private set; }
    public bool Vision { get; private set; }
    public decimal InputPricePerMillion { get; private set; }
    public decimal OutputPricePerMillion { get; private set; }
    public decimal CachedInputPricePerMillion { get; private set; }
    /// <summary>The data classes this model may receive, e.g. "D0,D1,D2".</summary>
    public string AllowedDataClasses { get; private set; } = "D0";
    public int MaxOutputTokens { get; private set; }
    public bool IsActive { get; private set; }
    public DateTimeOffset UpdatedAt { get; private set; }

    public ModelCapabilities Capabilities => new(Json, CanDisableThinking, PromptCache, Vision);
    public ModelPrices Prices => new(InputPricePerMillion, OutputPricePerMillion, CachedInputPricePerMillion);
    public IReadOnlySet<DataClass> Allowed => ParseClasses(AllowedDataClasses);

    public static AiModel Create(Guid providerId, string name, string modelId, ModelCapabilities capabilities, ModelPrices prices,
        IEnumerable<DataClass> allowed, int maxOutputTokens, DateTimeOffset now)
    {
        var model = new AiModel { Id = Guid.NewGuid(), ProviderId = providerId, IsActive = true };
        model.Update(name, modelId, capabilities, prices, allowed, maxOutputTokens, true, now);
        return model;
    }

    public void Update(string name, string modelId, ModelCapabilities capabilities, ModelPrices prices, IEnumerable<DataClass> allowed,
        int maxOutputTokens, bool isActive, DateTimeOffset now)
    {
        name = (name ?? "").Trim();
        modelId = (modelId ?? "").Trim();
        if (name.Length is 0 or > MaxNameLength) throw AiProblem.Invalid("Ai.ModelName", $"Model adı 1–{MaxNameLength} karakter olmalı.");
        if (modelId.Length is 0 or > MaxModelIdLength) throw AiProblem.Invalid("Ai.ModelId", "Sağlayıcının model kimliği gerekli.");
        if (prices.InputPerMillion < 0 || prices.OutputPerMillion < 0 || prices.CachedInputPerMillion < 0)
            throw AiProblem.Invalid("Ai.ModelPrice", "Fiyat eksi olamaz.");
        if (maxOutputTokens is < 16 or > 200_000) throw AiProblem.Invalid("Ai.ModelTokens", "En fazla çıktı token'ı 16–200000 arasında olmalı.");
        var classes = allowed.Distinct().OrderBy(item => item).ToList();
        if (classes.Count == 0) throw AiProblem.Invalid("Ai.ModelClasses", "Model en az bir veri sınıfına açık olmalı.");
        if (classes.Contains(DataClass.D3)) throw AiProblem.Invalid("Ai.ModelD3", "Özel nitelikli veri (D3) hiçbir modele gönderilmez.");

        Name = name;
        ModelId = modelId;
        Json = capabilities.Json;
        CanDisableThinking = capabilities.CanDisableThinking;
        PromptCache = capabilities.PromptCache;
        Vision = capabilities.Vision;
        InputPricePerMillion = prices.InputPerMillion;
        OutputPricePerMillion = prices.OutputPerMillion;
        CachedInputPricePerMillion = prices.CachedInputPerMillion;
        AllowedDataClasses = string.Join(",", classes);
        MaxOutputTokens = maxOutputTokens;
        IsActive = isActive;
        UpdatedAt = now;
    }

    public static IReadOnlySet<DataClass> ParseClasses(string value) =>
        (value ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(part => Enum.TryParse<DataClass>(part, out var parsed) ? parsed : (DataClass?)null)
            .Where(item => item is not null).Select(item => item!.Value).ToHashSet();
}
