namespace EduPlatform.Shared.Contracts.Events;

/// <summary>
/// ADR-005 (A2) "ai.job.completed.v1": a job a service handed to ai-service finished. The answer is not in the event;
/// the caller reads it with <c>GET /internal/ai/v1/jobs/{JobId}</c> (shared <c>IAiClient.GetJobAsync</c>).
/// </summary>
/// <param name="CorrelationId">The caller's own reference, as it was sent with the job.</param>
public sealed record AiJobCompletedV1(Guid JobId, string CallerService, string UseKey, string? CorrelationId, DateTimeOffset FinishedAt);

/// <summary>ADR-005 (A2) "ai.job.failed.v1": the job ended without an answer (refused, every model failed, or cancelled).</summary>
/// <param name="ErrorCode">ai-service's stable code, for example Ai.BudgetSpent or Ai.AllModelsFailed.</param>
public sealed record AiJobFailedV1(Guid JobId, string CallerService, string UseKey, string? CorrelationId, string ErrorCode, DateTimeOffset FinishedAt);
