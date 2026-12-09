namespace Ai.Domain;

/// <summary>
/// A model provider: our GPU server (vLLM / Ollama) or a cloud API. The key is stored encrypted and never returned
/// (ai_teach `LlmSaglayici`). Whether it is ours or a cloud is decided from the kind and the address, not declared,
/// so student data can never go abroad because someone ticked the wrong box (ai_teach `SaglayiciKurallari`).
/// </summary>
public sealed class AiProvider
{
    public const int MaxNameLength = 80;
    public const int MaxUrlLength = 300;

    private AiProvider() { }

    public Guid Id { get; private set; }
    public string Name { get; private set; } = "";
    public ProviderKind Kind { get; private set; }
    public ProviderHosting Hosting { get; private set; }
    public string BaseUrl { get; private set; } = "";
    public string? ApiKeyCipher { get; private set; }
    public bool IsActive { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset UpdatedAt { get; private set; }

    public bool HasApiKey => !string.IsNullOrEmpty(ApiKeyCipher);

    public static AiProvider Create(string name, ProviderKind kind, string baseUrl, string? apiKeyCipher, DateTimeOffset now)
    {
        var provider = new AiProvider { Id = Guid.NewGuid(), Kind = kind, CreatedAt = now, IsActive = true };
        provider.Apply(name, baseUrl, now);
        provider.ApiKeyCipher = string.IsNullOrWhiteSpace(apiKeyCipher) ? null : apiKeyCipher;
        provider.RequireKeyForCloud();
        return provider;
    }

    /// <summary>
    /// One change from the panel: name, address, on/off and the key together, checked once at the end. A new key
    /// replaces the old one; an empty one keeps it; <paramref name="removeKey"/> deletes it.
    /// </summary>
    public void Change(string name, string baseUrl, bool isActive, string? apiKeyCipher, bool removeKey, DateTimeOffset now)
    {
        Apply(name, baseUrl, now);
        IsActive = isActive;
        if (removeKey) ApiKeyCipher = null;
        else if (!string.IsNullOrWhiteSpace(apiKeyCipher)) ApiKeyCipher = apiKeyCipher;
        RequireKeyForCloud();
    }

    private void Apply(string name, string baseUrl, DateTimeOffset now)
    {
        name = (name ?? "").Trim();
        if (name.Length is 0 or > MaxNameLength)
            throw AiProblem.Invalid("Ai.ProviderName", $"Sağlayıcı adı 1–{MaxNameLength} karakter olmalı.");
        if (!ProviderRules.TryNormalizeUrl(baseUrl, out var url) || url.Length > MaxUrlLength)
            throw AiProblem.Invalid("Ai.ProviderUrl", "Adres geçerli bir http ya da https adresi olmalı.");
        Name = name;
        BaseUrl = url;
        Hosting = ProviderRules.HostingFor(Kind, url);
        UpdatedAt = now;
    }

    private void RequireKeyForCloud()
    {
        if (Hosting == ProviderHosting.Cloud && IsActive && !HasApiKey)
            throw AiProblem.Invalid("Ai.ProviderKey", "Bulut sağlayıcısı için API anahtarı gerekir.");
    }
}
