using Ai.Domain;

namespace Ai.Application;

/// <summary>What an adapter needs to reach a provider; the key is already decrypted.</summary>
public sealed record ProviderConnection(ProviderKind Kind, string BaseUrl, string? ApiKey);

/// <param name="Images">Data URLs ("data:image/png;base64,…"); only for models that read images.</param>
public sealed record ChatRequest(string ModelId, string SystemText, string UserText, int MaxOutputTokens, double Temperature,
    bool ThinkingOff, bool JsonOutput, ModelCapabilities Capabilities, IReadOnlyList<string>? Images = null);

public sealed record ChatResult(string Text, int InputTokens, int OutputTokens, int CachedInputTokens, string? ModelReported);

/// <summary>The provider could not be reached or answered with an error.</summary>
public sealed class ChatModelException(string code, string message, int? status = null, Exception? inner = null) : Exception(message, inner)
{
    public string Code { get; } = code;
    public int? Status { get; } = status;
}

/// <summary>
/// One interface for every provider (ADR-005 decision 3); the same meaning as Microsoft.Extensions.AI's chat client.
/// An adapter turns a request into the provider's wire format and reads the text and the token counts back.
/// </summary>
public interface IChatModel
{
    bool Handles(ProviderKind kind);
    Task<ChatResult> CompleteAsync(ProviderConnection connection, ChatRequest request, CancellationToken cancellationToken);
}

/// <summary>
/// An adapter that can hand the answer over piece by piece (A4: a student should not wait for the whole reply).
/// The result is the same as <see cref="IChatModel.CompleteAsync"/>: the whole text and the token counts.
/// </summary>
public interface IStreamingChatModel : IChatModel
{
    Task<ChatResult> StreamAsync(ProviderConnection connection, ChatRequest request, Func<string, ValueTask> onText, CancellationToken cancellationToken);
}

/// <summary>Encrypts provider keys before they are stored and decrypts them for a call.</summary>
public interface IApiKeyProtector
{
    string Protect(string apiKey);
    string? Unprotect(string? cipher);
}
