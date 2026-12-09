using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace EduPlatform.Shared.Ai;

/// <summary>Where a request may go for this one call; left out, the use's own setting decides (ADR-005 decision 6).</summary>
public enum AiRoute
{
    Local,
    Api,
    Auto
}

/// <summary>What the request carries (ADR-005 decision 5). D3, special category data, is never sent.</summary>
public enum AiDataClass
{
    D0,
    D1,
    D2
}

/// <param name="Variables">Values for the prompt's {variables}; the prompt itself lives in ai-service and is managed in the panel.</param>
/// <param name="ModelId">A single model of the use's list, when the person picked one.</param>
/// <param name="Subject">A pseudonymous id of the person the data is about; never a name.</param>
public sealed record AiRequest(IReadOnlyDictionary<string, string> Variables, AiRoute? Route = null, Guid? ModelId = null,
    AiDataClass DataClass = AiDataClass.D0, Guid? InstitutionId = null, string? Subject = null, IReadOnlyList<string>? Images = null);

/// <param name="Json">The checked JSON answer when the use asks for JSON.</param>
public sealed record AiResponse(string Text, JsonElement? Json, string Provider, string Model, string Hosting, int PromptVersion,
    int InputTokens, int OutputTokens, decimal Cost, int DurationMs, int Attempt, string? TraceId);

/// <summary>ai-service refused the request or no model could answer; <see cref="Code"/> is ai-service's stable code.</summary>
public sealed class AiClientException(string code, string message, int status) : Exception(message)
{
    public string Code { get; } = code;
    public int Status { get; } = status;
}

/// <summary>
/// ADR-005 decision 1: the only way a service reaches a model. It names a registered use and sends the variables;
/// ai-service picks the model, applies the data rules and records the cost.
/// </summary>
public interface IAiClient
{
    /// <summary>False when <c>Services:AiService</c> is not set: the feature that needs AI stays off.</summary>
    bool Enabled { get; }
    Task<AiResponse> CompleteAsync(string useKey, AiRequest request, CancellationToken cancellationToken);
    /// <summary>The owning service declares the JSON paths it relies on; the panel can then never remove them.</summary>
    Task DeclareContractAsync(string useKey, IReadOnlyList<string> requiredPaths, CancellationToken cancellationToken);
}

public sealed class AiClientOptions
{
    public const string Section = "Ai:Client";
    /// <summary>ai-service base address; <c>Services:AiService</c> when not set here.</summary>
    public string? BaseAddress { get; set; }
    /// <summary>The name ai-service knows this service by; it must own the uses it calls.</summary>
    public string CallerService { get; set; } = "";
    public TimeSpan Timeout { get; set; } = TimeSpan.FromMinutes(5);
}

public sealed class AiClient(HttpClient http, IConfiguration configuration, AiClientOptions options) : IAiClient
{
    public const string ServiceKeyHeader = "X-Internal-Service-Key";
    public const string CallerHeader = "X-Caller-Service";

    internal static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter() } };

    private string? BaseAddress => options.BaseAddress ?? configuration["Services:AiService"];

    public bool Enabled => !string.IsNullOrWhiteSpace(BaseAddress);

    public async Task<AiResponse> CompleteAsync(string useKey, AiRequest request, CancellationToken cancellationToken)
    {
        using var response = await SendAsync(HttpMethod.Post, $"uses/{Uri.EscapeDataString(useKey)}/complete", request, cancellationToken);
        return await response.Content.ReadFromJsonAsync<AiResponse>(Json, cancellationToken)
            ?? throw new AiClientException("Ai.Unreadable", "Yapay zekâ servisinin yanıtı okunamadı.", 502);
    }

    public async Task DeclareContractAsync(string useKey, IReadOnlyList<string> requiredPaths, CancellationToken cancellationToken)
    {
        using var response = await SendAsync(HttpMethod.Put, $"uses/{Uri.EscapeDataString(useKey)}/contract", new { requiredPaths }, cancellationToken);
    }

    private async Task<HttpResponseMessage> SendAsync(HttpMethod method, string path, object body, CancellationToken cancellationToken)
    {
        if (!Enabled) throw new AiClientException("Ai.NotConfigured", "Yapay zekâ servisi bu ortamda açık değil.", 503);
        var baseAddress = BaseAddress!;
        var uri = new Uri(new Uri(baseAddress.EndsWith('/') ? baseAddress : baseAddress + "/"), "internal/ai/v1/" + path);
        using var message = new HttpRequestMessage(method, uri) { Content = JsonContent.Create(body, body.GetType(), options: Json) };
        message.Headers.Add(ServiceKeyHeader, Environment.GetEnvironmentVariable("INTERNAL_SERVICE_API_KEY") ?? configuration["INTERNAL_SERVICE_API_KEY"]);
        message.Headers.Add(CallerHeader, options.CallerService);
        // An idempotency key lets ai-service recognise a retried write (ADR-005); a model call is not replayed.
        message.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString("N"));
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(options.Timeout);
        HttpResponseMessage response;
        try
        {
            response = await http.SendAsync(message, timeout.Token);
        }
        catch (HttpRequestException)
        {
            throw new AiClientException("Ai.Unreachable", "Yapay zekâ servisine ulaşılamadı.", 503);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new AiClientException("Ai.Timeout", "Yapay zekâ servisi zamanında yanıt vermedi.", 504);
        }
        if (response.IsSuccessStatusCode) return response;
        using (response)
        {
            var (code, detail) = await ReadProblemAsync(response, cancellationToken);
            throw new AiClientException(code ?? (response.StatusCode == HttpStatusCode.Unauthorized ? "Ai.Unauthorized" : "Ai.Failed"),
                detail ?? "Yapay zekâ servisi isteği yerine getiremedi.", (int)response.StatusCode);
        }
    }

    private static async Task<(string? Code, string? Detail)> ReadProblemAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        try
        {
            using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken));
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return (null, null);
            return (root.TryGetProperty("code", out var code) && code.ValueKind == JsonValueKind.String ? code.GetString() : null,
                root.TryGetProperty("detail", out var detail) && detail.ValueKind == JsonValueKind.String ? detail.GetString() : null);
        }
        catch (JsonException)
        {
            return (null, null);
        }
    }
}

public static class AiClientRegistration
{
    /// <summary>
    /// Registers <see cref="IAiClient"/>. Needs <c>Services:AiService</c> (or <c>Ai:Client:BaseAddress</c>) and
    /// <c>INTERNAL_SERVICE_API_KEY</c>; without the address the client reports itself as not enabled.
    /// </summary>
    public static IServiceCollection AddAiClient(this IServiceCollection services, IConfiguration configuration, string callerService)
    {
        var options = configuration.GetSection(AiClientOptions.Section).Get<AiClientOptions>() ?? new AiClientOptions();
        options.CallerService = callerService;
        services.TryAddSingleton(options);
        services.AddHttpClient<IAiClient, AiClient>(client => client.Timeout = Timeout.InfiniteTimeSpan);
        return services;
    }
}
