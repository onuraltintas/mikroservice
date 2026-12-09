namespace Ai.Domain;

/// <summary>
/// A refusal or failure the caller can act on: a stable code, a Turkish message for the panel and the HTTP status
/// (ADR-005: data class mismatch 403, budget 429, model error 502, no usable model 503, bad input 400).
/// </summary>
public sealed class AiProblem(string code, string message, int status = 400) : Exception(message)
{
    public string Code { get; } = code;
    public int Status { get; } = status;

    public static AiProblem Invalid(string code, string message) => new(code, message, 400);
    public static AiProblem NotFound(string code, string message) => new(code, message, 404);
    public static AiProblem Forbidden(string code, string message) => new(code, message, 403);
    public static AiProblem Conflict(string code, string message) => new(code, message, 409);
}
