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

public enum AiJobPriority
{
    /// <summary>A person is waiting: ahead of every batch job.</summary>
    Live,
    /// <summary>Bulk work: runs while our own server is not busy with live requests.</summary>
    Batch
}

public enum AiJobStatus
{
    Queued,
    Running,
    Completed,
    Failed,
    Cancelled
}

/// <param name="Result">Set when <see cref="Status"/> is Completed.</param>
/// <param name="ErrorCode">ai-service's stable code when the job failed or was cancelled.</param>
public sealed record AiJob(Guid Id, string UseKey, AiJobPriority Priority, AiJobStatus Status, string? CorrelationId, DateTimeOffset CreatedAt,
    DateTimeOffset? StartedAt, DateTimeOffset? FinishedAt, AiResponse? Result, string? ErrorCode, string? ErrorMessage)
{
    public bool IsFinished => Status is AiJobStatus.Completed or AiJobStatus.Failed or AiJobStatus.Cancelled;
}

/// <param name="Seconds">Null when this use has not run yet.</param>
/// <param name="Cost">Turkish lira; 0 on our own server.</param>
public sealed record AiEstimate(int QueueAhead, int? Seconds, decimal? Cost, string? Model, string? Hosting, int BasedOnCalls);

/// <param name="Correct">The producer's key; ai-service never shows it to the solving model.</param>
public sealed record AiBlindQuestion(string Id, string Stem, IReadOnlyList<string>? Choices, string Correct);

public sealed record AiBlindAnswer(string Id, string? Answer, bool Matches, string? Reason);

/// <param name="Mismatches">Ids of the questions the second model answered differently: a person should look at these.</param>
public sealed record AiBlindSolveResult(IReadOnlyList<AiBlindAnswer> Answers, IReadOnlyList<string> Mismatches, string Provider, string Model, string Hosting);

public sealed record AiSource(string Id, string Text);

public sealed record AiClaim(string Text, bool Supported, string? SourceId);

/// <param name="Unsupported">Sentences of the answer that no source backs.</param>
public sealed record AiGroundingResult(IReadOnlyList<AiClaim> Claims, IReadOnlyList<string> Unsupported, string Provider, string Model, string Hosting);

/// <param name="TopicId">The curriculum node of the document, to narrow a search.</param>
public sealed record AiIndexDocument(string Version, string? TopicId, string? Name, string Text);

public sealed record AiIndexedDocument(string DocumentId, string Version, int Chunks);

public sealed record AiSearchHit(double Score, double? Similarity, string DocumentId, string Version, int Order, string? TopicId, string? DocumentName, string HeadingPath,
    string Text, string Kind, int? PageFrom, int? PageTo);

/// <param name="Speaker">"A" or "B": two Turkish voices.</param>
public sealed record AiSpeechSegment(string? Speaker, string Text);

/// <param name="Source">"model" when the local model answered; "rules" when only the word rules ran.</param>
public sealed record AiModerationResult(bool Flagged, IReadOnlyList<string> Categories, string Source);

/// <summary>
/// ADR-005 A3: abilities that run beside the models on our own server. Each is refused with Ai.CapabilityOff (503)
/// where its worker is not configured, and Ai.WorkerUnreachable when the GPU server is away.
/// </summary>
public interface IAiTools
{
    /// <summary>Normalised Turkish embeddings, one vector per text (for example to find near-duplicate questions).</summary>
    Task<IReadOnlyList<float[]>> EmbedAsync(IReadOnlyList<string> texts, CancellationToken cancellationToken);
    Task<IReadOnlyList<AiSearchHit>> SearchAsync(string query, int take, IReadOnlyList<string>? topicIds, IReadOnlyList<string>? documentIds, CancellationToken cancellationToken);
    /// <summary>Puts one published document into the search index, replacing its earlier version.</summary>
    Task<AiIndexedDocument> IndexDocumentAsync(string documentId, AiIndexDocument document, CancellationToken cancellationToken);
    /// <summary>What the index holds: compare with your own published documents and send what differs.</summary>
    Task<IReadOnlyList<AiIndexedDocument>> IndexedDocumentsAsync(CancellationToken cancellationToken);
    Task RemoveDocumentAsync(string documentId, CancellationToken cancellationToken);
    /// <summary>PDF or Office file to Markdown; the answer carries markdown, images and quality warnings.</summary>
    Task<JsonElement> ConvertDocumentAsync(Stream file, string fileName, string? contentType, CancellationToken cancellationToken);
    /// <summary>An MP3 of the segments.</summary>
    Task<byte[]> SpeakAsync(IReadOnlyList<AiSpeechSegment> segments, CancellationToken cancellationToken);
    /// <summary>Checks a student's text on our own server only. Not to be called before ADR-005 A4 (legal package).</summary>
    Task<AiModerationResult> ModerateAsync(string text, CancellationToken cancellationToken);
}

/// <param name="Blocked">Moderation stopped the message: <paramref name="Reply"/> is a safe text for the student, no model was asked.</param>
/// <param name="Categories">kendine-zarar, siddet, istismar, kufur, kisisel-bilgi.</param>
public sealed record AiChatReply(Guid ConversationId, Guid MessageId, string Reply, bool Blocked, IReadOnlyList<string> Categories, string? Model, string? Hosting, bool SentMasked);

/// <summary>
/// ADR-005 A4: a student's conversation with a model. ai-service keeps the words (90 days, a year when flagged), masks
/// them for editors and cloud models, moderates each message and erases everything with the account. The caller shows
/// the reply; when <see cref="AiChatReply.Blocked"/> is true it shows the safe text as it is.
/// </summary>
public interface IAiChat
{
    /// <param name="subjectUserId">The student's account id: what the erasure chain deletes by.</param>
    Task<Guid> StartAsync(string useKey, Guid subjectUserId, Guid? institutionId, CancellationToken cancellationToken);
    /// <param name="variables">The job's own variables (topic, level…); history and message are filled by ai-service.</param>
    /// <param name="maskTerms">What only you know to be personal: the student's name and surname, school, city.</param>
    Task<AiChatReply> SayAsync(Guid conversationId, string text, IReadOnlyDictionary<string, string>? variables, IReadOnlyList<string>? maskTerms, CancellationToken cancellationToken,
        AiRoute? route = null);
    /// <summary>
    /// The same as <see cref="SayAsync"/>, but <paramref name="onText"/> gets the reply piece by piece as the model writes
    /// it. A stopped message has no pieces: show <see cref="AiChatReply.Reply"/> of the result. A reply that breaks off
    /// half way throws <see cref="AiClientException"/> (Ai.StreamBroken): drop what was shown and offer "try again".
    /// </summary>
    Task<AiChatReply> SayStreamingAsync(Guid conversationId, string text, IReadOnlyDictionary<string, string>? variables, IReadOnlyList<string>? maskTerms,
        Func<string, ValueTask> onText, CancellationToken cancellationToken, AiRoute? route = null);
    /// <summary>A use's answer piece by piece (not for JSON uses: their answer comes whole at the end).</summary>
    Task<AiResponse> StreamAsync(string useKey, AiRequest request, Func<string, ValueTask> onText, CancellationToken cancellationToken);
}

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

    /// <summary>
    /// Hands the work over and returns at once (A2). <paramref name="idempotencyKey"/> names this piece of work: sending
    /// it again returns the same job. The end is announced as AiJobCompletedV1 / AiJobFailedV1; read the answer with
    /// <see cref="GetJobAsync"/>.
    /// </summary>
    Task<AiJob> SubmitJobAsync(string useKey, AiRequest request, string idempotencyKey, CancellationToken cancellationToken,
        AiJobPriority priority = AiJobPriority.Batch, string? correlationId = null);
    Task<AiJob> GetJobAsync(Guid id, CancellationToken cancellationToken);
    /// <summary>This service's finished jobs after a moment, oldest first: for services that poll instead of listening.</summary>
    Task<IReadOnlyList<AiJob>> FinishedJobsAsync(DateTimeOffset? after, CancellationToken cancellationToken);
    /// <summary>How long and how much the request would take if it ran now; refused like the request itself would be.</summary>
    Task<AiEstimate> EstimateAsync(string useKey, AiRequest? request, CancellationToken cancellationToken);
    /// <summary>A second model solves the questions without the key (decision 9). <paramref name="producedOn"/> is AiResponse.Hosting of the writer.</summary>
    Task<AiBlindSolveResult> BlindSolveAsync(IReadOnlyList<AiBlindQuestion> questions, string? producedOn, CancellationToken cancellationToken);
    /// <summary>Checks each sentence of an answer against the sources it should rest on.</summary>
    Task<AiGroundingResult> CheckGroundingAsync(string answer, IReadOnlyList<AiSource> sources, string? producedOn, CancellationToken cancellationToken);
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

public sealed class AiClient(HttpClient http, IConfiguration configuration, AiClientOptions options) : IAiClient, IAiTools, IAiChat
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

    public Task<AiJob> SubmitJobAsync(string useKey, AiRequest request, string idempotencyKey, CancellationToken cancellationToken,
        AiJobPriority priority = AiJobPriority.Batch, string? correlationId = null) =>
        ReadAsync<AiJob>(HttpMethod.Post, "jobs", new { useKey, request, priority, correlationId }, cancellationToken, idempotencyKey);

    public Task<AiJob> GetJobAsync(Guid id, CancellationToken cancellationToken) => ReadAsync<AiJob>(HttpMethod.Get, $"jobs/{id}", null, cancellationToken);

    public async Task<IReadOnlyList<AiJob>> FinishedJobsAsync(DateTimeOffset? after, CancellationToken cancellationToken) =>
        await ReadAsync<List<AiJob>>(HttpMethod.Get, after is { } moment ? $"jobs?after={Uri.EscapeDataString(moment.ToUniversalTime().ToString("O"))}" : "jobs", null, cancellationToken);

    public Task<AiEstimate> EstimateAsync(string useKey, AiRequest? request, CancellationToken cancellationToken) =>
        ReadAsync<AiEstimate>(HttpMethod.Post, $"uses/{Uri.EscapeDataString(useKey)}/estimate", (object?)request ?? new { }, cancellationToken);

    public Task<AiBlindSolveResult> BlindSolveAsync(IReadOnlyList<AiBlindQuestion> questions, string? producedOn, CancellationToken cancellationToken) =>
        ReadAsync<AiBlindSolveResult>(HttpMethod.Post, "verify/blind-solve", new { questions, producedOn }, cancellationToken);

    public Task<AiGroundingResult> CheckGroundingAsync(string answer, IReadOnlyList<AiSource> sources, string? producedOn, CancellationToken cancellationToken) =>
        ReadAsync<AiGroundingResult>(HttpMethod.Post, "verify/grounding", new { answer, sources, producedOn }, cancellationToken);

    public async Task<IReadOnlyList<float[]>> EmbedAsync(IReadOnlyList<string> texts, CancellationToken cancellationToken) =>
        (await ReadAsync<Embeddings>(HttpMethod.Post, "embeddings", new { texts }, cancellationToken)).Vectors;

    public async Task<IReadOnlyList<AiSearchHit>> SearchAsync(string query, int take, IReadOnlyList<string>? topicIds, IReadOnlyList<string>? documentIds, CancellationToken cancellationToken) =>
        await ReadAsync<List<AiSearchHit>>(HttpMethod.Post, "search", new { query, take, topicIds, documentIds }, cancellationToken);

    public Task<AiIndexedDocument> IndexDocumentAsync(string documentId, AiIndexDocument document, CancellationToken cancellationToken) =>
        ReadAsync<AiIndexedDocument>(HttpMethod.Put, $"index/documents/{Uri.EscapeDataString(documentId)}", document, cancellationToken);

    public async Task<IReadOnlyList<AiIndexedDocument>> IndexedDocumentsAsync(CancellationToken cancellationToken) =>
        await ReadAsync<List<AiIndexedDocument>>(HttpMethod.Get, "index/documents", null, cancellationToken);

    public async Task RemoveDocumentAsync(string documentId, CancellationToken cancellationToken)
    {
        using var response = await SendAsync(HttpMethod.Delete, $"index/documents/{Uri.EscapeDataString(documentId)}", null, cancellationToken);
    }

    public async Task<JsonElement> ConvertDocumentAsync(Stream file, string fileName, string? contentType, CancellationToken cancellationToken)
    {
        var part = new StreamContent(file);
        part.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue(string.IsNullOrWhiteSpace(contentType) ? "application/octet-stream" : contentType);
        using var form = new MultipartFormDataContent { { part, "file", Path.GetFileName(fileName) } };
        return await ReadAsync<JsonElement>(HttpMethod.Post, "convert", form, cancellationToken);
    }

    public async Task<byte[]> SpeakAsync(IReadOnlyList<AiSpeechSegment> segments, CancellationToken cancellationToken)
    {
        using var response = await SendAsync(HttpMethod.Post, "speech", new { segments }, cancellationToken);
        return await response.Content.ReadAsByteArrayAsync(cancellationToken);
    }

    public Task<AiModerationResult> ModerateAsync(string text, CancellationToken cancellationToken) =>
        ReadAsync<AiModerationResult>(HttpMethod.Post, "moderate", new { text }, cancellationToken);

    public async Task<Guid> StartAsync(string useKey, Guid subjectUserId, Guid? institutionId, CancellationToken cancellationToken) =>
        (await ReadAsync<Started>(HttpMethod.Post, "conversations", new { useKey, subjectUserId, institutionId }, cancellationToken)).Id;

    public Task<AiChatReply> SayAsync(Guid conversationId, string text, IReadOnlyDictionary<string, string>? variables, IReadOnlyList<string>? maskTerms,
        CancellationToken cancellationToken, AiRoute? route = null) =>
        ReadAsync<AiChatReply>(HttpMethod.Post, $"conversations/{conversationId}/messages", new { text, variables, maskTerms, route }, cancellationToken);

    public Task<AiChatReply> SayStreamingAsync(Guid conversationId, string text, IReadOnlyDictionary<string, string>? variables, IReadOnlyList<string>? maskTerms,
        Func<string, ValueTask> onText, CancellationToken cancellationToken, AiRoute? route = null) =>
        ReadStreamAsync<AiChatReply>($"conversations/{conversationId}/messages/stream", new { text, variables, maskTerms, route }, onText, cancellationToken);

    public Task<AiResponse> StreamAsync(string useKey, AiRequest request, Func<string, ValueTask> onText, CancellationToken cancellationToken) =>
        ReadStreamAsync<AiResponse>($"uses/{Uri.EscapeDataString(useKey)}/stream", request, onText, cancellationToken);

    /// <summary>Reads ai-service's server-sent events: "delta" {text}, then "done" with the result, or "error" {code, detail}.</summary>
    private async Task<T> ReadStreamAsync<T>(string path, object body, Func<string, ValueTask> onText, CancellationToken cancellationToken)
    {
        using var response = await SendAsync(HttpMethod.Post, path, body, cancellationToken, streaming: true);
        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        using var reader = new StreamReader(stream);
        string? name = null;
        try
        {
            while (await reader.ReadLineAsync(cancellationToken) is { } line)
            {
                if (line.StartsWith("event:", StringComparison.Ordinal)) { name = line[6..].Trim(); continue; }
                if (!line.StartsWith("data:", StringComparison.Ordinal)) continue;
                var data = line[5..].Trim();
                switch (name)
                {
                    case "delta":
                        using (var piece = JsonDocument.Parse(data))
                            if (piece.RootElement.TryGetProperty("text", out var text) && text.GetString() is { Length: > 0 } value) await onText(value);
                        break;
                    case "done":
                        return JsonSerializer.Deserialize<T>(data, Json) ?? throw new AiClientException("Ai.Unreadable", "Yapay zekâ servisinin yanıtı okunamadı.", 502);
                    case "error":
                        using (var problem = JsonDocument.Parse(data))
                            throw new AiClientException(problem.RootElement.TryGetProperty("code", out var code) ? code.GetString() ?? "Ai.Failed" : "Ai.Failed",
                                problem.RootElement.TryGetProperty("detail", out var detail) ? detail.GetString() ?? "" : "", 502);
                }
            }
        }
        catch (Exception exception) when (exception is IOException or HttpRequestException or JsonException)
        {
            throw new AiClientException("Ai.StreamBroken", "Yanıt yarıda kesildi; yeniden deneyin.", 502);
        }
        throw new AiClientException("Ai.StreamBroken", "Yanıt yarıda kesildi; yeniden deneyin.", 502);
    }

    private sealed record Started(Guid Id);

    private sealed record Embeddings(IReadOnlyList<float[]> Vectors);

    private async Task<T> ReadAsync<T>(HttpMethod method, string path, object? body, CancellationToken cancellationToken, string? idempotencyKey = null)
    {
        using var response = await SendAsync(method, path, body, cancellationToken, idempotencyKey);
        return await response.Content.ReadFromJsonAsync<T>(Json, cancellationToken)
            ?? throw new AiClientException("Ai.Unreadable", "Yapay zekâ servisinin yanıtı okunamadı.", 502);
    }

    private async Task<HttpResponseMessage> SendAsync(HttpMethod method, string path, object? body, CancellationToken cancellationToken, string? idempotencyKey = null,
        bool streaming = false)
    {
        if (!Enabled) throw new AiClientException("Ai.NotConfigured", "Yapay zekâ servisi bu ortamda açık değil.", 503);
        var baseAddress = BaseAddress!;
        var uri = new Uri(new Uri(baseAddress.EndsWith('/') ? baseAddress : baseAddress + "/"), "internal/ai/v1/" + path);
        using var message = new HttpRequestMessage(method, uri);
        if (body is not null) message.Content = body as HttpContent ?? JsonContent.Create(body, body.GetType(), options: Json);
        message.Headers.Add(ServiceKeyHeader, Environment.GetEnvironmentVariable("INTERNAL_SERVICE_API_KEY") ?? configuration["INTERNAL_SERVICE_API_KEY"]);
        message.Headers.Add(CallerHeader, options.CallerService);
        // An idempotency key lets ai-service recognise a retried write (ADR-005); a model call is not replayed.
        message.Headers.Add("Idempotency-Key", string.IsNullOrWhiteSpace(idempotencyKey) ? Guid.NewGuid().ToString("N") : idempotencyKey.Trim());
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(options.Timeout);
        HttpResponseMessage response;
        try
        {
            // The timeout covers the wait for the first byte; a streamed answer is then read under the caller's own token.
            response = await http.SendAsync(message, streaming ? HttpCompletionOption.ResponseHeadersRead : HttpCompletionOption.ResponseContentRead, timeout.Token);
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
        services.AddHttpClient<IAiTools, AiClient>(client => client.Timeout = Timeout.InfiniteTimeSpan);
        services.AddHttpClient<IAiChat, AiClient>(client => client.Timeout = Timeout.InfiniteTimeSpan);
        return services;
    }
}
