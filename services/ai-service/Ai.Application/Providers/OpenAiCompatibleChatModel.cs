using System.Net.Http.Headers;
using System.Text.Json.Nodes;
using Ai.Domain;

namespace Ai.Application.Providers;

/// <summary>
/// The OpenAI chat completions wire format: our GPU server (vLLM, Ollama), OpenAI itself and Gemini's OpenAI compatible
/// endpoint (ported from ai_teach `OpenAiUyumluIstemci`; this one reads the token counts). The address is the API root,
/// e.g. http://10.8.0.2:8000/v1, https://api.openai.com/v1, https://generativelanguage.googleapis.com/v1beta/openai.
/// </summary>
public sealed class OpenAiCompatibleChatModel(HttpClient http) : IStreamingChatModel
{
    public bool Handles(ProviderKind kind) => kind is ProviderKind.OpenAiCompatible or ProviderKind.OpenAi or ProviderKind.Gemini;

    public async Task<ChatResult> CompleteAsync(ProviderConnection connection, ChatRequest request, CancellationToken cancellationToken)
    {
        var body = BuildBody(connection.Kind, request);
        var json = await ProviderHttp.PostAsync(http, $"{connection.BaseUrl.TrimEnd('/')}/chat/completions", body, headers =>
        {
            if (!string.IsNullOrWhiteSpace(connection.ApiKey)) headers.Authorization = new AuthenticationHeaderValue("Bearer", connection.ApiKey);
        }, cancellationToken);

        var message = (json["choices"] as JsonArray)?.FirstOrDefault()?["message"];
        var text = message?["content"] switch
        {
            JsonValue value when value.TryGetValue<string>(out var content) => content,
            // Some servers answer with content parts.
            JsonArray parts => string.Concat(parts.Select(part => ProviderHttp.Str(part?["text"]) ?? "")),
            _ => null
        };
        if (string.IsNullOrWhiteSpace(text))
            throw new ChatModelException("Ai.ProviderEmpty", "Sağlayıcı boş yanıt döndürdü.");
        var usage = json["usage"];
        return new ChatResult(text, ProviderHttp.Int(usage?["prompt_tokens"]), ProviderHttp.Int(usage?["completion_tokens"]),
            ProviderHttp.Int(usage?["prompt_tokens_details"]?["cached_tokens"]), ProviderHttp.Str(json["model"]));
    }

    public async Task<ChatResult> StreamAsync(ProviderConnection connection, ChatRequest request, Func<string, ValueTask> onText, CancellationToken cancellationToken)
    {
        var body = BuildBody(connection.Kind, request);
        body["stream"] = true;
        // Without this the token counts are not sent at all when streaming.
        body["stream_options"] = new JsonObject { ["include_usage"] = true };
        var text = new System.Text.StringBuilder();
        int input = 0, output = 0, cached = 0;
        string? model = null;
        await ProviderHttp.StreamAsync(http, $"{connection.BaseUrl.TrimEnd('/')}/chat/completions", body, headers =>
        {
            if (!string.IsNullOrWhiteSpace(connection.ApiKey)) headers.Authorization = new AuthenticationHeaderValue("Bearer", connection.ApiKey);
        }, async (_, json) =>
        {
            model ??= ProviderHttp.Str(json["model"]);
            if (json["usage"] is JsonObject usage)
                (input, output, cached) = (ProviderHttp.Int(usage["prompt_tokens"]), ProviderHttp.Int(usage["completion_tokens"]), ProviderHttp.Int(usage["prompt_tokens_details"]?["cached_tokens"]));
            if (ProviderHttp.Str((json["choices"] as JsonArray)?.FirstOrDefault()?["delta"]?["content"]) is { Length: > 0 } piece)
            {
                text.Append(piece);
                await onText(piece);
            }
        }, cancellationToken);
        if (text.Length == 0 || string.IsNullOrWhiteSpace(text.ToString())) throw new ChatModelException("Ai.ProviderEmpty", "Sağlayıcı boş yanıt döndürdü.");
        return new ChatResult(text.ToString(), input, output, cached, model);
    }

    public static JsonObject BuildBody(ProviderKind kind, ChatRequest request)
    {
        var messages = new JsonArray();
        if (!string.IsNullOrWhiteSpace(request.SystemText))
            messages.Add(new JsonObject { ["role"] = "system", ["content"] = request.SystemText });
        if (request.Images is { Count: > 0 } images)
        {
            var parts = new JsonArray { new JsonObject { ["type"] = "text", ["text"] = request.UserText } };
            foreach (var image in images)
                parts.Add(new JsonObject { ["type"] = "image_url", ["image_url"] = new JsonObject { ["url"] = image } });
            messages.Add(new JsonObject { ["role"] = "user", ["content"] = parts });
        }
        else
        {
            messages.Add(new JsonObject { ["role"] = "user", ["content"] = request.UserText });
        }

        var body = new JsonObject { ["model"] = request.ModelId, ["messages"] = messages, ["temperature"] = request.Temperature };
        // OpenAI's own API names the limit differently from the servers that copy it.
        body[kind == ProviderKind.OpenAi ? "max_completion_tokens" : "max_tokens"] = request.MaxOutputTokens;
        if (request.ThinkingOff && request.Capabilities.CanDisableThinking) body["reasoning_effort"] = "none";
        if (request.JsonOutput && request.Capabilities.Json != JsonSupport.None)
            body["response_format"] = new JsonObject { ["type"] = "json_object" };
        return body;
    }
}
