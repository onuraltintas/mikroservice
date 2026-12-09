using System.Text.RegularExpressions;

namespace Ai.Domain;

/// <summary>
/// ADR-005 decision 6: a registered job ("kullanım alanı"), e.g. content.question-draft. It says who owns it, what data
/// it may carry, where it goes by default, which models in which order, and what the caller expects back.
/// Everything here is managed in the panel.
/// </summary>
public sealed partial class AiUse
{
    public const int MaxKeyLength = 80;
    public const int MaxNameLength = 120;
    public const int MaxModels = 8;

    private AiUse() { }

    public Guid Id { get; private set; }
    /// <summary>Lower case, dotted: "content.question-draft".</summary>
    public string Key { get; private set; } = "";
    public string Name { get; private set; } = "";
    /// <summary>The service that owns the prompt and the output contract.</summary>
    public string OwnerService { get; private set; } = "";
    /// <summary>The highest data class a request for this use may carry.</summary>
    public DataClass DataClass { get; private set; }
    public RouteMode DefaultRoute { get; private set; }
    /// <summary>Model ids in the order to try them, comma separated.</summary>
    public string ModelOrder { get; private set; } = "";
    public int MaxOutputTokens { get; private set; }
    public double Temperature { get; private set; }
    public bool ThinkingOff { get; private set; }
    /// <summary>The answer must be JSON.</summary>
    public bool JsonOutput { get; private set; }
    /// <summary>Paths the caller relies on ("questions", "questions[].stem"); an answer without them is refused.</summary>
    public string RequiredOutputPaths { get; private set; } = "";
    /// <summary>The part of the required paths that the owning service declared; the panel cannot remove these.</summary>
    public string OwnerOutputPaths { get; private set; } = "";
    public bool IsActive { get; private set; }
    /// <summary>ADR-005 decision 12 (A2): this use's own share of the monthly cloud budget, in Turkish lira; null means no own limit.</summary>
    public decimal? MonthlyApiBudget { get; private set; }
    /// <summary>ADR-005 decision 8 (A2): the system admin locked the prompt; editors can neither change nor publish it.</summary>
    public bool PromptLocked { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset UpdatedAt { get; private set; }

    public IReadOnlyList<Guid> Models => ModelOrder.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
        .Select(part => Guid.TryParse(part, out var id) ? id : Guid.Empty).Where(id => id != Guid.Empty).ToList();

    public IReadOnlyList<string> RequiredPaths => RequiredOutputPaths.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    public IReadOnlyList<string> OwnerPaths => OwnerOutputPaths.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    [GeneratedRegex("^[a-z0-9]+(?:[.-][a-z0-9]+)*$")]
    private static partial Regex KeyPattern();

    public static AiUse Create(string key, string name, string ownerService, DataClass dataClass, DateTimeOffset now)
    {
        key = (key ?? "").Trim().ToLowerInvariant();
        if (key.Length is 0 or > MaxKeyLength || !KeyPattern().IsMatch(key))
            throw AiProblem.Invalid("Ai.UseKey", "Anahtar küçük harf, rakam, nokta ve tireden oluşmalı (örn. content.question-draft).");
        ownerService = (ownerService ?? "").Trim().ToLowerInvariant();
        if (ownerService.Length is 0 or > 60) throw AiProblem.Invalid("Ai.UseOwner", "Sahip servis gerekli.");
        if (dataClass == DataClass.D3) throw AiProblem.Invalid("Ai.UseD3", "Özel nitelikli veri (D3) için kullanım alanı açılamaz.");
        var use = new AiUse
        {
            Id = Guid.NewGuid(), Key = key, OwnerService = ownerService, DataClass = dataClass, DefaultRoute = RouteMode.Auto,
            MaxOutputTokens = 1000, Temperature = 0.4, IsActive = true, CreatedAt = now
        };
        use.Rename(name, now);
        return use;
    }

    public void Rename(string name, DateTimeOffset now)
    {
        name = (name ?? "").Trim();
        if (name.Length is 0 or > MaxNameLength) throw AiProblem.Invalid("Ai.UseName", $"Ad 1–{MaxNameLength} karakter olmalı.");
        Name = name;
        UpdatedAt = now;
    }

    public void Configure(RouteMode defaultRoute, IReadOnlyList<Guid> models, int maxOutputTokens, double temperature, bool thinkingOff,
        bool jsonOutput, IReadOnlyList<string> requiredPaths, bool isActive, DateTimeOffset now)
    {
        if (models.Count > MaxModels) throw AiProblem.Invalid("Ai.UseModels", $"En çok {MaxModels} model sıralanabilir.");
        if (models.Distinct().Count() != models.Count) throw AiProblem.Invalid("Ai.UseModels", "Aynı model iki kez sıralanamaz.");
        if (maxOutputTokens is < 16 or > 200_000) throw AiProblem.Invalid("Ai.UseTokens", "En fazla çıktı token'ı 16–200000 arasında olmalı.");
        if (temperature is < 0 or > 2 || double.IsNaN(temperature)) throw AiProblem.Invalid("Ai.UseTemperature", "Sıcaklık 0–2 arasında olmalı.");
        var paths = requiredPaths.Select(path => (path ?? "").Trim()).Where(path => path.Length > 0).Distinct().ToList();
        if (paths.Count > 0 && !jsonOutput) throw AiProblem.Invalid("Ai.UseContract", "Çıktı sözleşmesi yalnız JSON çıktıda tanımlanır.");
        if (paths.Any(path => !JsonContract.IsValidPath(path))) throw AiProblem.Invalid("Ai.UseContract", "Sözleşme yolları alan adlarından oluşmalı (örn. questions[].stem).");
        var removed = OwnerPaths.Except(paths).ToList();
        if (removed.Count > 0)
            throw AiProblem.Conflict("Ai.UseContractBroken", $"Sahip servisin beklediği alanlar kaldırılamaz: {string.Join(", ", removed)}.");

        DefaultRoute = defaultRoute;
        ModelOrder = string.Join(",", models);
        MaxOutputTokens = maxOutputTokens;
        Temperature = temperature;
        ThinkingOff = thinkingOff;
        JsonOutput = jsonOutput;
        RequiredOutputPaths = string.Join("\n", paths);
        IsActive = isActive;
        UpdatedAt = now;
    }

    public void SetQuota(decimal? monthlyApiBudget, DateTimeOffset now)
    {
        if (monthlyApiBudget is < 0 or > 10_000_000m) throw AiProblem.Invalid("Ai.UseQuota", "Aylık API kotası 0 ile 10.000.000 TL arasında olmalı.");
        MonthlyApiBudget = monthlyApiBudget;
        UpdatedAt = now;
    }

    public void LockPrompt(bool locked, DateTimeOffset now)
    {
        PromptLocked = locked;
        UpdatedAt = now;
    }

    /// <summary>
    /// ADR-005 decision 8: the owning service declares the paths it relies on. They join the required paths and the
    /// panel can never remove them (see <see cref="Configure"/>).
    /// </summary>
    public void DeclareContract(IReadOnlyList<string> ownerPaths, DateTimeOffset now)
    {
        var paths = ownerPaths.Select(path => (path ?? "").Trim()).Where(path => path.Length > 0).Distinct().ToList();
        if (paths.Any(path => !JsonContract.IsValidPath(path))) throw AiProblem.Invalid("Ai.UseContract", "Sözleşme yolları alan adlarından oluşmalı (örn. questions[].stem).");
        OwnerOutputPaths = string.Join("\n", paths);
        if (paths.Count > 0)
        {
            JsonOutput = true;
            RequiredOutputPaths = string.Join("\n", RequiredPaths.Union(paths));
        }
        UpdatedAt = now;
    }
}

/// <summary>ADR-005 decision 8: a numbered prompt of a use. One published version at a time; old versions stay.</summary>
public sealed class AiPromptVersion
{
    public const int MaxTextLength = 40_000;
    public const int MaxVariants = 10;

    private AiPromptVersion() { }

    public Guid Id { get; private set; }
    public Guid UseId { get; private set; }
    public int Version { get; private set; }
    public string SystemText { get; private set; } = "";
    /// <summary>The user message with {variables}.</summary>
    public string UserTemplate { get; private set; } = "";
    public PromptStatus Status { get; private set; }
    /// <summary>
    /// ADR-005 decision 8: the same job worded differently for one model (a small local model often needs a shorter, stricter
    /// prompt than a cloud model). A JSON list of <see cref="PromptVariant"/>; a model without a variant gets the main text.
    /// </summary>
    public string VariantsJson { get; private set; } = "[]";
    public string? Note { get; private set; }
    public Guid? CreatedBy { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public Guid? PublishedBy { get; private set; }
    public DateTimeOffset? PublishedAt { get; private set; }

    public static AiPromptVersion Draft(Guid useId, int version, string systemText, string userTemplate, string? note, Guid? author, DateTimeOffset now)
    {
        var prompt = new AiPromptVersion { Id = Guid.NewGuid(), UseId = useId, Version = version, Status = PromptStatus.Draft, CreatedBy = author, CreatedAt = now };
        prompt.Edit(systemText, userTemplate, note);
        return prompt;
    }

    public void Edit(string systemText, string userTemplate, string? note)
    {
        if (Status != PromptStatus.Draft) throw AiProblem.Conflict("Ai.PromptNotDraft", "Yalnız taslak sürüm düzenlenir; yayımlanan sürüm değişmez.");
        systemText = (systemText ?? "").Trim();
        userTemplate = (userTemplate ?? "").Trim();
        if (userTemplate.Length == 0) throw AiProblem.Invalid("Ai.PromptEmpty", "İstem metni boş olamaz.");
        if (systemText.Length > MaxTextLength || userTemplate.Length > MaxTextLength)
            throw AiProblem.Invalid("Ai.PromptLong", $"İstem metni en çok {MaxTextLength} karakter olabilir.");
        SystemText = systemText;
        UserTemplate = userTemplate;
        Note = string.IsNullOrWhiteSpace(note) ? null : note.Trim()[..Math.Min(note.Trim().Length, 500)];
    }

    public IReadOnlyList<PromptVariant> Variants => System.Text.Json.JsonSerializer.Deserialize<List<PromptVariant>>(VariantsJson) ?? [];

    public void SetVariants(IReadOnlyList<PromptVariant>? variants)
    {
        if (Status != PromptStatus.Draft) throw AiProblem.Conflict("Ai.PromptNotDraft", "Yalnız taslak sürüm düzenlenir; yayımlanan sürüm değişmez.");
        var list = (variants ?? []).Select(variant => new PromptVariant(variant.ModelId, (variant.SystemText ?? "").Trim(), (variant.UserTemplate ?? "").Trim())).ToList();
        if (list.Count > MaxVariants) throw AiProblem.Invalid("Ai.PromptVariants", $"Bir istemin en çok {MaxVariants} model varyantı olabilir.");
        if (list.Any(variant => variant.ModelId == Guid.Empty) || list.Select(variant => variant.ModelId).Distinct().Count() != list.Count)
            throw AiProblem.Invalid("Ai.PromptVariants", "Her varyant ayrı bir modele ait olmalı.");
        var known = PromptTemplate.Variables(SystemText).Concat(PromptTemplate.Variables(UserTemplate)).ToHashSet();
        foreach (var variant in list)
        {
            if (variant.UserTemplate.Length == 0) throw AiProblem.Invalid("Ai.PromptEmpty", "Varyantın istem metni boş olamaz.");
            if (variant.SystemText.Length > MaxTextLength || variant.UserTemplate.Length > MaxTextLength)
                throw AiProblem.Invalid("Ai.PromptLong", $"İstem metni en çok {MaxTextLength} karakter olabilir.");
            // The caller sends the main text's variables; a variant cannot ask for one nobody sends.
            var extra = PromptTemplate.Variables(variant.SystemText).Concat(PromptTemplate.Variables(variant.UserTemplate)).Where(name => !known.Contains(name)).Distinct().ToList();
            if (extra.Count > 0) throw AiProblem.Invalid("Ai.PromptVariantVariables", $"Varyant, ana istemde olmayan değişken kullanıyor: {string.Join(", ", extra)}.");
        }
        VariantsJson = System.Text.Json.JsonSerializer.Serialize(list);
    }

    /// <summary>The text one model is given: its own variant, or the main text.</summary>
    public (string SystemText, string UserTemplate) TextFor(Guid modelId) =>
        VariantsJson.Length > 2 && Variants.FirstOrDefault(variant => variant.ModelId == modelId) is { } own ? (own.SystemText, own.UserTemplate) : (SystemText, UserTemplate);

    public void Publish(Guid? by, DateTimeOffset now)
    {
        if (Status != PromptStatus.Draft) throw AiProblem.Conflict("Ai.PromptNotDraft", "Yalnız taslak sürüm yayımlanır.");
        Status = PromptStatus.Published;
        PublishedBy = by;
        PublishedAt = now;
    }

    public void Retire()
    {
        if (Status == PromptStatus.Published) Status = PromptStatus.Retired;
    }

    /// <summary>Rollback: an old version goes live again.</summary>
    public void Republish(Guid? by, DateTimeOffset now)
    {
        if (Status != PromptStatus.Retired) throw AiProblem.Conflict("Ai.PromptNotRetired", "Yalnız eski bir sürüm geri alınır.");
        Status = PromptStatus.Published;
        PublishedBy = by;
        PublishedAt = now;
    }
}

public sealed record PromptVariant(Guid ModelId, string SystemText, string UserTemplate);

public enum PromptStatus
{
    Draft,
    Published,
    Retired
}
