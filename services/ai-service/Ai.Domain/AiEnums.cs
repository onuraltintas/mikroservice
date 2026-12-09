namespace Ai.Domain;

/// <summary>ADR-005 decision 5: what personal data a request carries, and so where it may go.</summary>
public enum DataClass
{
    /// <summary>No personal data (curriculum, questions, reading texts).</summary>
    D0 = 0,
    /// <summary>Pseudonymous learning data.</summary>
    D1 = 1,
    /// <summary>The student's own free text or image.</summary>
    D2 = 2,
    /// <summary>Special category data: never sent to any model.</summary>
    D3 = 3
}

/// <summary>Which adapter talks to the provider.</summary>
public enum ProviderKind
{
    /// <summary>Any server with the OpenAI chat completions API: vLLM and Ollama on our GPU server.</summary>
    OpenAiCompatible,
    OpenAi,
    /// <summary>Google Gemini through its OpenAI compatible endpoint.</summary>
    Gemini,
    /// <summary>Claude through the Anthropic Messages API (its OpenAI layer is for tests and has no prompt cache).</summary>
    Anthropic
}

/// <summary>Our own server (data stays with us) or a cloud provider abroad.</summary>
public enum ProviderHosting
{
    SelfHosted,
    Cloud
}

/// <summary>ADR-005 decision 6: where a use goes by default; a single request may override it.</summary>
public enum RouteMode
{
    Local,
    Api,
    Auto
}

/// <summary>How well a model keeps to a JSON schema.</summary>
public enum JsonSupport
{
    None,
    Limited,
    Full
}
