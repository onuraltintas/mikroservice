using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Ai.Domain;

namespace Ai.Application;

// ----- Helper workers (ADR-005, A3): search, document conversion and speech run beside the models on our own server -----

/// <summary>Addresses of the workers on the GPU server (over the WireGuard tunnel). An empty address switches that ability off.</summary>
public sealed class AiWorkerOptions
{
    public const string Section = "Ai:Workers";
    /// <summary>Turkish embeddings + BM25 + Qdrant (services/ai-service/workers/arama).</summary>
    public string? Search { get; set; }
    /// <summary>PDF and Office to Markdown with Docling (services/ai-service/workers/donusum).</summary>
    public string? Convert { get; set; }
    /// <summary>Turkish speech with Piper (services/ai-service/workers/ses).</summary>
    public string? Speech { get; set; }
    public int TimeoutSeconds { get; set; } = 120;
    /// <summary>Converting a long scanned book takes long.</summary>
    public int ConvertTimeoutSeconds { get; set; } = 1800;
}

public sealed record EmbeddingsRequest(IReadOnlyList<string>? Texts);

/// <param name="Vectors">Normalised dense vectors, one per text, in order.</param>
public sealed record EmbeddingsResponse(IReadOnlyList<float[]> Vectors);

/// <param name="TopicIds">Search only documents of these curriculum nodes.</param>
public sealed record SearchRequest(string? Query, int? Take, IReadOnlyList<string>? TopicIds, IReadOnlyList<string>? DocumentIds);

public sealed record SearchHit(double Score, double? Similarity, string DocumentId, string Version, int Order, string? TopicId, string? DocumentName, string HeadingPath,
    string Text, string Kind, int? PageFrom, int? PageTo);

/// <param name="Version">The owner's version of the document (for example contentId@version); the index keeps one version per document.</param>
public sealed record IndexDocumentRequest(string? Version, string? TopicId, string? Name, string? Text);

public sealed record IndexedDocument(string DocumentId, string Version, int Chunks);

public sealed record SpeechSegment(string? Speaker, string Text);

public sealed record SpeechRequest(IReadOnlyList<SpeechSegment>? Segments);

public sealed record WorkerStatus(string Name, bool Configured, bool Ready, string? Detail);

public interface IAiWorkers
{
    Task<EmbeddingsResponse> EmbedAsync(EmbeddingsRequest request, CancellationToken cancellationToken);
    Task<IReadOnlyList<SearchHit>> SearchAsync(SearchRequest request, CancellationToken cancellationToken);
    Task<IndexedDocument> IndexAsync(string documentId, IndexDocumentRequest request, CancellationToken cancellationToken);
    /// <summary>What the index holds; the owner compares it with its own published documents and sends what differs.</summary>
    Task<IReadOnlyList<IndexedDocument>> IndexedAsync(CancellationToken cancellationToken);
    Task RemoveAsync(string documentId, CancellationToken cancellationToken);
    /// <summary>The worker's own answer: Markdown, images and quality warnings.</summary>
    Task<JsonElement> ConvertAsync(Stream file, string fileName, string? contentType, CancellationToken cancellationToken);
    /// <summary>An MP3 of the segments, read by two Turkish voices ("A" and "B").</summary>
    Task<byte[]> SpeakAsync(SpeechRequest request, CancellationToken cancellationToken);
    Task<IReadOnlyList<WorkerStatus>> StatusAsync(CancellationToken cancellationToken);
}

/// <summary>
/// Talks to the three workers. They keep the Turkish wire names they had in ai_teach; this class is the only place that
/// knows them. D0 only: curriculum and content text, never a student's words.
/// </summary>
public sealed class HttpAiWorkers(HttpClient http, AiWorkerOptions options) : IAiWorkers
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull };
    public const int MaxTexts = 500;
    public const int MaxSpeechCharacters = 20_000;

    public async Task<EmbeddingsResponse> EmbedAsync(EmbeddingsRequest request, CancellationToken cancellationToken)
    {
        var texts = request.Texts ?? [];
        if (texts.Count is 0 or > MaxTexts || texts.Any(string.IsNullOrWhiteSpace)) throw AiProblem.Invalid("Ai.EmbeddingTexts", $"1 ile {MaxTexts} arasında, boş olmayan metin gönderin.");
        var answer = await SendAsync(options.Search, "Arama", HttpMethod.Post, "gom", JsonContent.Create(new { metinler = texts }, options: Json), options.TimeoutSeconds, cancellationToken);
        return new EmbeddingsResponse(answer.GetProperty("vektorler").Deserialize<List<float[]>>(Json) ?? []);
    }

    public async Task<IReadOnlyList<SearchHit>> SearchAsync(SearchRequest request, CancellationToken cancellationToken)
    {
        var query = (request.Query ?? "").Trim();
        if (query.Length is 0 or > 2000) throw AiProblem.Invalid("Ai.SearchQuery", "Arama metni 1–2000 karakter olmalı.");
        var body = new { sorgu = query, adet = Math.Clamp(request.Take ?? 6, 1, 30), konuIdleri = Some(request.TopicIds), belgeIdleri = Some(request.DocumentIds) };
        var answer = await SendAsync(options.Search, "Arama", HttpMethod.Post, "ara", JsonContent.Create(body, options: Json), options.TimeoutSeconds, cancellationToken);
        return [.. answer.EnumerateArray().Select(hit => new SearchHit(hit.GetProperty("puan").GetDouble(), Number(hit, "benzerlik"), Text(hit, "belgeId")!, Text(hit, "surum") ?? "",
            hit.GetProperty("sira").GetInt32(), Text(hit, "konuId"), Text(hit, "belgeAdi"), Text(hit, "baslikYolu") ?? "", Text(hit, "metin") ?? "", Text(hit, "tur") ?? "",
            (int?)Number(hit, "sayfaBas"), (int?)Number(hit, "sayfaSon")))];
    }

    public async Task<IndexedDocument> IndexAsync(string documentId, IndexDocumentRequest request, CancellationToken cancellationToken)
    {
        var version = (request.Version ?? "").Trim();
        if (version.Length is 0 or > 200) throw AiProblem.Invalid("Ai.IndexVersion", "Belgenin sürümü gerekli (en çok 200 karakter).");
        if (string.IsNullOrWhiteSpace(request.Text) || request.Text.Length > 5_000_000) throw AiProblem.Invalid("Ai.IndexText", "Belge metni gerekli (en çok 5 milyon karakter).");
        var body = new { surum = version, konuId = request.TopicId, belgeAdi = request.Name ?? "", metin = request.Text };
        var answer = await SendAsync(options.Search, "Arama", HttpMethod.Put, $"belgeler/{Uri.EscapeDataString(Id(documentId))}", JsonContent.Create(body, options: Json),
            options.ConvertTimeoutSeconds, cancellationToken);
        return new IndexedDocument(documentId, version, answer.GetProperty("parcaSayisi").GetInt32());
    }

    public async Task<IReadOnlyList<IndexedDocument>> IndexedAsync(CancellationToken cancellationToken)
    {
        var answer = await SendAsync(options.Search, "Arama", HttpMethod.Get, "belgeler", null, options.TimeoutSeconds, cancellationToken);
        return [.. answer.EnumerateArray().Select(item => new IndexedDocument(Text(item, "belgeId")!, Text(item, "surum") ?? "", item.GetProperty("parcaSayisi").GetInt32()))];
    }

    public async Task RemoveAsync(string documentId, CancellationToken cancellationToken) =>
        await SendAsync(options.Search, "Arama", HttpMethod.Delete, $"belgeler/{Uri.EscapeDataString(Id(documentId))}", null, options.TimeoutSeconds, cancellationToken);

    public async Task<JsonElement> ConvertAsync(Stream file, string fileName, string? contentType, CancellationToken cancellationToken)
    {
        var part = new StreamContent(file);
        part.Headers.ContentType = new MediaTypeHeaderValue(string.IsNullOrWhiteSpace(contentType) ? "application/octet-stream" : contentType);
        // Fast mode only: the worker's own model-assisted modes need a model address, which only this service may hold.
        using var form = new MultipartFormDataContent { { part, "dosya", Path.GetFileName(fileName) }, { new StringContent("hizli"), "kip" } };
        return await SendAsync(options.Convert, "Belge dönüştürme", HttpMethod.Post, "donustur", form, options.ConvertTimeoutSeconds, cancellationToken);
    }

    public async Task<byte[]> SpeakAsync(SpeechRequest request, CancellationToken cancellationToken)
    {
        var segments = (request.Segments ?? []).Where(segment => !string.IsNullOrWhiteSpace(segment.Text)).ToList();
        if (segments.Count is 0 or > 400 || segments.Sum(segment => segment.Text.Length) > MaxSpeechCharacters)
            throw AiProblem.Invalid("Ai.SpeechText", $"Seslendirilecek metin gerekli (toplam en çok {MaxSpeechCharacters} karakter).");
        var body = new { bolumler = segments.Select(segment => new { konusmaci = segment.Speaker == "B" ? "B" : "A", metin = segment.Text.Trim() }) };
        using var response = await RawAsync(options.Speech, "Seslendirme", HttpMethod.Post, "seslendir", JsonContent.Create(body, options: Json), options.ConvertTimeoutSeconds, cancellationToken);
        return await response.Content.ReadAsByteArrayAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<WorkerStatus>> StatusAsync(CancellationToken cancellationToken)
    {
        async Task<WorkerStatus> One(string name, string? address)
        {
            if (string.IsNullOrWhiteSpace(address)) return new WorkerStatus(name, false, false, "Adres tanımlı değil.");
            try
            {
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                timeout.CancelAfter(TimeSpan.FromSeconds(5));
                using var response = await http.GetAsync(new Uri(new Uri(address.TrimEnd('/') + "/"), "saglik"), timeout.Token);
                return new WorkerStatus(name, true, response.IsSuccessStatusCode, response.IsSuccessStatusCode ? null : $"HTTP {(int)response.StatusCode}");
            }
            catch (Exception exception) when (exception is HttpRequestException or OperationCanceledException && !cancellationToken.IsCancellationRequested)
            {
                return new WorkerStatus(name, true, false, "Ulaşılamadı.");
            }
        }
        return [await One("Arama ve gömme", options.Search), await One("Belge dönüştürme", options.Convert), await One("Seslendirme", options.Speech)];
    }

    private async Task<JsonElement> SendAsync(string? address, string name, HttpMethod method, string path, HttpContent? content, int timeoutSeconds, CancellationToken cancellationToken)
    {
        using var response = await RawAsync(address, name, method, path, content, timeoutSeconds, cancellationToken);
        if (response.Content.Headers.ContentLength == 0 || response.StatusCode == System.Net.HttpStatusCode.NoContent) return default;
        return await response.Content.ReadFromJsonAsync<JsonElement>(Json, cancellationToken);
    }

    private async Task<HttpResponseMessage> RawAsync(string? address, string name, HttpMethod method, string path, HttpContent? content, int timeoutSeconds, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(address)) throw new AiProblem("Ai.CapabilityOff", $"{name} bu ortamda açık değil (işçinin adresi tanımlı değil).", 503);
        using var message = new HttpRequestMessage(method, new Uri(new Uri(address.TrimEnd('/') + "/"), path)) { Content = content };
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(Math.Clamp(timeoutSeconds, 5, 7200)));
        HttpResponseMessage response;
        try
        {
            response = await http.SendAsync(message, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
        }
        catch (Exception exception) when (exception is HttpRequestException or OperationCanceledException && !cancellationToken.IsCancellationRequested)
        {
            throw new AiProblem("Ai.WorkerUnreachable", $"{name} işçisine ulaşılamadı (GPU sunucusu ya da tünel kapalı olabilir).", 503);
        }
        if (response.IsSuccessStatusCode) return response;
        var status = (int)response.StatusCode;
        var detail = await DetailAsync(response, cancellationToken);
        response.Dispose();
        // 422: the worker refused the input (an unsupported file, an empty document); everything else is the worker's trouble.
        throw status == 422 || status == 400 || status == 415
            ? AiProblem.Invalid("Ai.WorkerRefused", detail ?? $"{name} işçisi isteği kabul etmedi.")
            : new AiProblem("Ai.WorkerFailed", $"{name} işçisi hata verdi (HTTP {status}).", 502);
    }

    private static async Task<string?> DetailAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        try
        {
            var body = await response.Content.ReadFromJsonAsync<JsonElement>(Json, cancellationToken);
            return body.ValueKind == JsonValueKind.Object && body.TryGetProperty("detail", out var detail) && detail.ValueKind == JsonValueKind.String ? detail.GetString() : null;
        }
        catch (Exception exception) when (exception is JsonException or NotSupportedException)
        {
            return null;
        }
    }

    private static string Id(string documentId) =>
        string.IsNullOrWhiteSpace(documentId) || documentId.Length > 100 ? throw AiProblem.Invalid("Ai.IndexDocument", "Belge kimliği gerekli (en çok 100 karakter).") : documentId.Trim();

    private static IReadOnlyList<string>? Some(IReadOnlyList<string>? list) => list is { Count: > 0 } ? list : null;

    private static string? Text(JsonElement item, string name) => item.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static double? Number(JsonElement item, string name) => item.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number ? value.GetDouble() : null;
}
