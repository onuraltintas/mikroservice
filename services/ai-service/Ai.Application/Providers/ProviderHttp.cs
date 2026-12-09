using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Ai.Application.Providers;

/// <summary>What the adapters share: sending JSON, and turning transport and HTTP failures into one exception with a stable code.</summary>
internal static class ProviderHttp
{
    public static async Task<JsonObject> PostAsync(HttpClient http, string url, JsonObject body, Action<HttpRequestHeaders> headers, CancellationToken cancellationToken)
    {
        using var message = new HttpRequestMessage(HttpMethod.Post, url)
        {
            Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json")
        };
        headers(message.Headers);
        HttpResponseMessage response;
        try
        {
            response = await http.SendAsync(message, cancellationToken);
        }
        catch (HttpRequestException exception)
        {
            throw new ChatModelException("Ai.ProviderUnreachable", "Sağlayıcıya ulaşılamadı.", inner: exception);
        }
        catch (TaskCanceledException exception) when (!cancellationToken.IsCancellationRequested)
        {
            throw new ChatModelException("Ai.ProviderTimeout", "Sağlayıcı zamanında yanıt vermedi.", inner: exception);
        }

        using (response)
        {
            var text = await response.Content.ReadAsStringAsync(cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                throw Failure((int)response.StatusCode, text);
            }
            try
            {
                return JsonNode.Parse(text) as JsonObject ?? throw new JsonException("not an object");
            }
            catch (JsonException exception)
            {
                throw new ChatModelException("Ai.ProviderUnreadable", "Sağlayıcının yanıtı beklenen biçimde değil.", inner: exception);
            }
        }
    }

    /// <summary>
    /// Sends the request and reads the answer as server-sent events: <paramref name="onEvent"/> gets each event's name
    /// (null when the provider names none) and its JSON data. "[DONE]" and lines that are not JSON are skipped.
    /// </summary>
    public static async Task StreamAsync(HttpClient http, string url, JsonObject body, Action<HttpRequestHeaders> headers, Func<string?, JsonObject, ValueTask> onEvent,
        CancellationToken cancellationToken)
    {
        using var message = new HttpRequestMessage(HttpMethod.Post, url)
        {
            Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json")
        };
        headers(message.Headers);
        message.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("text/event-stream"));
        HttpResponseMessage response;
        try
        {
            response = await http.SendAsync(message, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        }
        catch (HttpRequestException exception)
        {
            throw new ChatModelException("Ai.ProviderUnreachable", "Sağlayıcıya ulaşılamadı.", inner: exception);
        }
        catch (TaskCanceledException exception) when (!cancellationToken.IsCancellationRequested)
        {
            throw new ChatModelException("Ai.ProviderTimeout", "Sağlayıcı zamanında yanıt vermedi.", inner: exception);
        }

        using (response)
        {
            if (!response.IsSuccessStatusCode) throw Failure((int)response.StatusCode, await response.Content.ReadAsStringAsync(cancellationToken));
            try
            {
                await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
                using var reader = new StreamReader(stream, Encoding.UTF8);
                string? name = null;
                while (await reader.ReadLineAsync(cancellationToken) is { } line)
                {
                    if (line.Length == 0) { name = null; continue; }
                    if (line.StartsWith("event:", StringComparison.Ordinal)) { name = line[6..].Trim(); continue; }
                    if (!line.StartsWith("data:", StringComparison.Ordinal)) continue;
                    var data = line[5..].Trim();
                    if (data.Length == 0 || data == "[DONE]") continue;
                    JsonObject? json;
                    try { json = JsonNode.Parse(data) as JsonObject; }
                    catch (JsonException) { continue; }
                    if (json is not null) await onEvent(name, json);
                }
            }
            catch (Exception exception) when (exception is HttpRequestException or IOException)
            {
                throw new ChatModelException("Ai.ProviderUnreachable", "Sağlayıcıyla bağlantı yanıt bitmeden koptu.", inner: exception);
            }
        }
    }

    private static ChatModelException Failure(int status, string text)
    {
        var (code, reason) = status switch
        {
            401 or 403 => ("Ai.ProviderAuth", "API anahtarı geçersiz ya da yetkisiz."),
            404 => ("Ai.ProviderNotFound", "Adres ya da model bulunamadı."),
            429 => ("Ai.ProviderRateLimited", "Sağlayıcı istek sınırına ulaşıldığını bildirdi."),
            _ => ("Ai.ProviderError", "Sağlayıcı hata döndürdü.")
        };
        // The body may echo the prompt; keep only a short start for the log.
        return new ChatModelException(code, $"{reason} (HTTP {status}) {Clip(text, 300)}".Trim(), status);
    }

    public static int Int(JsonNode? node)
    {
        if (node is not JsonValue value) return 0;
        if (value.TryGetValue<int>(out var number)) return number;
        return value.TryGetValue<long>(out var big) ? (int)Math.Min(int.MaxValue, big) : 0;
    }

    public static string? Str(JsonNode? node) => node is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;

    private static string Clip(string text, int length) => text.Length <= length ? text : text[..length] + "…";
}
