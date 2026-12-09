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

/// <summary>
/// ADR-005 A4: an e-mail to someone who works on the platform (an admin or an editor), not to a customer. The sender
/// decides whether, to whom and what; notification-service lays it out and sends it. <paramref name="EmailId"/> is the
/// same for a redelivered event, so the person gets one e-mail. Never put a student's words or name in it.
/// </summary>
/// <param name="Section">The part of the admin panel the e-mail is about (for example "Yapay Zekâ"); shown above the title.</param>
public sealed record PlatformStaffEmailRequestedV1(Guid EmailId, string RecipientEmail, string Subject, string Title, IReadOnlyList<string> Paragraphs, string Section);
