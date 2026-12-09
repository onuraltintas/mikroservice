using System.Text.Json.Nodes;
using Ai.Domain;

namespace Ai.Application.Providers;

/// <summary>
/// Claude through the Anthropic Messages API (ADR-005 decision 3). The address is the API root, e.g.
/// https://api.anthropic.com/v1. A long system text is marked for the prompt cache when the model has one, so
/// repeated calls with the same source pay the cached price (ai_teach `IstemDuzeni`: the shared part goes first).
/// </summary>
public sealed class AnthropicChatModel(HttpClient http) : IChatModel
{
    public const string ApiVersion = "2023-06-01";
    /// <summary>Shorter system texts are not worth a cache entry.</summary>
    public const int CacheFromCharacters = 4000;

    public bool Handles(ProviderKind kind) => kind == ProviderKind.Anthropic;

    public async Task<ChatResult> CompleteAsync(ProviderConnection connection, ChatRequest request, CancellationToken cancellationToken)
    {
        var json = await ProviderHttp.PostAsync(http, $"{connection.BaseUrl.TrimEnd('/')}/messages", BuildBody(request), headers =>
        {
            headers.Add("x-api-key", connection.ApiKey ?? "");
            headers.Add("anthropic-version", ApiVersion);
        }, cancellationToken);

        var text = string.Concat((json["content"] as JsonArray ?? [])
            .Where(part => ProviderHttp.Str(part?["type"]) == "text")
            .Select(part => ProviderHttp.Str(part?["text"]) ?? ""));
        if (string.IsNullOrWhiteSpace(text))
            throw new ChatModelException("Ai.ProviderEmpty", "Sağlayıcı boş yanıt döndürdü.");
        var usage = json["usage"];
        var cached = ProviderHttp.Int(usage?["cache_read_input_tokens"]);
        // Anthropic counts fresh, cache-written and cache-read input separately; the ledger keeps the total and the cached part.
        var input = ProviderHttp.Int(usage?["input_tokens"]) + ProviderHttp.Int(usage?["cache_creation_input_tokens"]) + cached;
        return new ChatResult(text, input, ProviderHttp.Int(usage?["output_tokens"]), cached, ProviderHttp.Str(json["model"]));
    }

    public static JsonObject BuildBody(ChatRequest request)
    {
        var content = new JsonArray();
        foreach (var image in request.Images ?? [])
        {
            if (TryReadDataUrl(image, out var mediaType, out var data))
                content.Add(new JsonObject { ["type"] = "image", ["source"] = new JsonObject { ["type"] = "base64", ["media_type"] = mediaType, ["data"] = data } });
        }
        content.Add(new JsonObject { ["type"] = "text", ["text"] = request.UserText });

        var body = new JsonObject
        {
            ["model"] = request.ModelId,
            ["max_tokens"] = request.MaxOutputTokens,
            ["messages"] = new JsonArray { new JsonObject { ["role"] = "user", ["content"] = content } }
        };
        if (!string.IsNullOrWhiteSpace(request.SystemText))
        {
            var system = new JsonObject { ["type"] = "text", ["text"] = request.SystemText };
            if (request.Capabilities.PromptCache && request.SystemText.Length >= CacheFromCharacters)
                system["cache_control"] = new JsonObject { ["type"] = "ephemeral" };
            body["system"] = new JsonArray { system };
        }
        return body;
    }

    private static bool TryReadDataUrl(string url, out string mediaType, out string data)
    {
        mediaType = data = "";
        const string marker = ";base64,";
        if (!url.StartsWith("data:", StringComparison.Ordinal)) return false;
        var at = url.IndexOf(marker, StringComparison.Ordinal);
        if (at < 6) return false;
        mediaType = url[5..at];
        data = url[(at + marker.Length)..];
        return data.Length > 0;
    }
}
