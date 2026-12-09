using System.Text.Json;
using Ai.Domain;

namespace Ai.Application;

// ----- Internal API (other services) -----

/// <param name="Variables">Values for the prompt's {variables}.</param>
/// <param name="Route">Local, Api or Auto for this request; null uses the use's default.</param>
/// <param name="ModelId">A single model of the use's list, when the person picked one.</param>
/// <param name="DataClass">What the request carries; null means D0.</param>
/// <param name="Subject">A pseudonymous id of the person the data is about; never a name.</param>
public sealed record CompleteRequest(Dictionary<string, string>? Variables, RouteMode? Route, Guid? ModelId, DataClass? DataClass,
    Guid? InstitutionId, string? Subject, IReadOnlyList<string>? Images);

/// <param name="Json">The parsed answer when the use asks for JSON; otherwise null.</param>
public sealed record CompleteResponse(string Text, JsonElement? Json, string Provider, string Model, ProviderHosting Hosting, int PromptVersion,
    int InputTokens, int OutputTokens, decimal Cost, int DurationMs, int Attempt, string? TraceId);

public sealed record DeclareContractRequest(IReadOnlyList<string>? RequiredPaths);

public interface IAiCompletions
{
    Task<CompleteResponse> CompleteAsync(string callerService, string useKey, CompleteRequest request, string? traceId, CancellationToken cancellationToken,
        CompletionOptions? call = null);
}

// ----- Management API (the panel) -----

public sealed record ProviderResponse(Guid Id, string Name, ProviderKind Kind, ProviderHosting Hosting, string BaseUrl, bool HasApiKey, bool IsActive, DateTimeOffset UpdatedAt);

/// <param name="ApiKey">Empty on update keeps the stored key.</param>
public sealed record ProviderRequest(string Name, ProviderKind Kind, string BaseUrl, string? ApiKey, bool RemoveApiKey = false, bool IsActive = true);

public sealed record ModelResponse(Guid Id, Guid ProviderId, string ProviderName, ProviderHosting Hosting, string Name, string ModelId, JsonSupport Json,
    bool CanDisableThinking, bool PromptCache, bool Vision, decimal InputPricePerMillion, decimal OutputPricePerMillion, decimal CachedInputPricePerMillion,
    IReadOnlyList<DataClass> AllowedDataClasses, int MaxOutputTokens, bool IsActive);

public sealed record ModelRequest(Guid ProviderId, string Name, string ModelId, JsonSupport Json, bool CanDisableThinking, bool PromptCache, bool Vision,
    decimal InputPricePerMillion, decimal OutputPricePerMillion, decimal CachedInputPricePerMillion, IReadOnlyList<DataClass>? AllowedDataClasses,
    int MaxOutputTokens = 4000, bool IsActive = true);

public sealed record PromptResponse(Guid Id, int Version, PromptStatus Status, string SystemText, string UserTemplate, IReadOnlyList<string> Variables,
    string? Note, DateTimeOffset CreatedAt, DateTimeOffset? PublishedAt, IReadOnlyList<PromptVariant>? Variants = null);

/// <param name="Variants">Left out (null), the draft's variants stay as they are; an empty list removes them.</param>
public sealed record PromptRequest(string? SystemText, string UserTemplate, string? Note, IReadOnlyList<PromptVariant>? Variants = null);

/// <summary>A model of a use, by name: what an editor needs to write a variant without seeing providers or keys.</summary>
public sealed record UseModel(Guid Id, string Name, ProviderHosting Hosting);

public sealed record UseResponse(Guid Id, string Key, string Name, string OwnerService, DataClass DataClass, RouteMode DefaultRoute, IReadOnlyList<Guid> Models,
    int MaxOutputTokens, double Temperature, bool ThinkingOff, bool JsonOutput, IReadOnlyList<string> RequiredPaths, IReadOnlyList<string> OwnerPaths,
    bool IsActive, int? PublishedPromptVersion, decimal? MonthlyApiBudget = null, bool PromptLocked = false);

public sealed record CreateUseRequest(string Key, string Name, string OwnerService, DataClass DataClass);

public sealed record ConfigureUseRequest(string Name, RouteMode DefaultRoute, IReadOnlyList<Guid>? Models, int MaxOutputTokens, double Temperature, bool ThinkingOff,
    bool JsonOutput, IReadOnlyList<string>? RequiredPaths, bool IsActive = true, decimal? MonthlyApiBudget = null, bool PromptLocked = false);

/// <param name="Spent">Cloud spending since <paramref name="MonthStart"/>, in Turkish lira.</param>
/// <param name="LocalInFlight">Calls our own server is answering right now.</param>
public sealed record SettingsResponse(decimal MonthlyApiBudget, int LocalQueueLimit, int JobConcurrency, DateTimeOffset MonthStart, decimal Spent, int LocalInFlight);

public sealed record SettingsRequest(decimal MonthlyApiBudget, int LocalQueueLimit, int JobConcurrency);

public sealed record PromptExport(int Version, PromptStatus Status, string SystemText, string UserTemplate, string? Note);

/// <summary>ADR-005 decision 8: a use with every prompt version, as JSON to keep or to carry to another environment.</summary>
public sealed record UseExport(string Format, string Key, string Name, string OwnerService, DataClass DataClass, RouteMode DefaultRoute, int MaxOutputTokens,
    double Temperature, bool ThinkingOff, bool JsonOutput, IReadOnlyList<string> RequiredPaths, IReadOnlyList<PromptExport> Prompts)
{
    public const string CurrentFormat = "eduplatform.ai.use/1";
}

public sealed record ProviderTestResponse(bool Ok, string? Text, int? DurationMs, string? Error);

public sealed record UsageRow(string UseKey, string CallerService, string Provider, string Model, ProviderHosting? Hosting, int Calls, int Failed,
    long InputTokens, long OutputTokens, decimal Cost);

public sealed record UsageSummary(DateTimeOffset From, DateTimeOffset To, int Calls, int Failed, int Refused, long InputTokens, long OutputTokens, decimal Cost,
    decimal ApiCost, IReadOnlyList<UsageRow> Rows);

public interface IAiManagement
{
    Task<IReadOnlyList<ProviderResponse>> ListProvidersAsync(CancellationToken cancellationToken);
    Task<ProviderResponse> CreateProviderAsync(ProviderRequest request, CancellationToken cancellationToken);
    Task<ProviderResponse> UpdateProviderAsync(Guid id, ProviderRequest request, CancellationToken cancellationToken);
    Task<ProviderTestResponse> TestModelAsync(Guid modelId, CancellationToken cancellationToken);

    Task<IReadOnlyList<ModelResponse>> ListModelsAsync(CancellationToken cancellationToken);
    Task<ModelResponse> CreateModelAsync(ModelRequest request, CancellationToken cancellationToken);
    Task<ModelResponse> UpdateModelAsync(Guid id, ModelRequest request, CancellationToken cancellationToken);

    Task<IReadOnlyList<UseResponse>> ListUsesAsync(CancellationToken cancellationToken);
    Task<UseResponse> CreateUseAsync(CreateUseRequest request, CancellationToken cancellationToken);
    Task<UseResponse> ConfigureUseAsync(Guid id, ConfigureUseRequest request, CancellationToken cancellationToken);
    Task<UseResponse> DeclareContractAsync(string callerService, string useKey, IReadOnlyList<string> requiredPaths, CancellationToken cancellationToken);

    Task<IReadOnlyList<PromptResponse>> ListPromptsAsync(Guid useId, CancellationToken cancellationToken);
    Task<PromptResponse> SaveDraftAsync(Guid useId, PromptRequest request, Guid? author, CancellationToken cancellationToken);
    Task<PromptResponse> PublishAsync(Guid useId, int version, Guid? by, CancellationToken cancellationToken);

    Task<UsageSummary> UsageAsync(DateTimeOffset from, DateTimeOffset to, CancellationToken cancellationToken);

    Task<IReadOnlyList<UseModel>> UseModelsAsync(Guid useId, CancellationToken cancellationToken);

    Task<SettingsResponse> SettingsAsync(CancellationToken cancellationToken);
    Task<SettingsResponse> UpdateSettingsAsync(SettingsRequest request, Guid? by, CancellationToken cancellationToken);

    Task<UseExport> ExportAsync(Guid useId, CancellationToken cancellationToken);
    /// <summary>Creates the use when its key is new; otherwise adds the file's published prompt as the next draft. Nothing live changes.</summary>
    Task<UseResponse> ImportAsync(UseExport file, Guid? by, CancellationToken cancellationToken);
}
