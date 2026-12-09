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
                var status = (int)response.StatusCode;
                var (code, reason) = status switch
                {
                    401 or 403 => ("Ai.ProviderAuth", "API anahtarı geçersiz ya da yetkisiz."),
                    404 => ("Ai.ProviderNotFound", "Adres ya da model bulunamadı."),
                    429 => ("Ai.ProviderRateLimited", "Sağlayıcı istek sınırına ulaşıldığını bildirdi."),
                    _ => ("Ai.ProviderError", "Sağlayıcı hata döndürdü.")
                };
                // The body may echo the prompt; keep only a short start for the log.
                throw new ChatModelException(code, $"{reason} (HTTP {status}) {Clip(text, 300)}".Trim(), status);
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

    public static int Int(JsonNode? node)
    {
        if (node is not JsonValue value) return 0;
        if (value.TryGetValue<int>(out var number)) return number;
        return value.TryGetValue<long>(out var big) ? (int)Math.Min(int.MaxValue, big) : 0;
    }

    public static string? Str(JsonNode? node) => node is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;

    private static string Clip(string text, int length) => text.Length <= length ? text : text[..length] + "…";
}
