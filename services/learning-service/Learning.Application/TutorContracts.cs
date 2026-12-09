namespace Learning.Application;

/// <summary>
/// ADR-005 A4 / ADR-004: the study helper. <paramref name="Enabled"/> is false where ai-service is not configured: the app then
/// shows no menu item. <paramref name="ConsentVersion"/> is the text the student must accept before the first conversation.
/// </summary>
public sealed record TutorStatus(bool Enabled, bool Consented, string ConsentVersion);

public sealed record TutorStartRequest(Guid TopicId);
public sealed record TutorStarted(Guid ConversationId, Guid TopicId, string TopicName);
public sealed record TutorMessageRequest(string? Text);

/// <summary>What the student sees at the end: the reply, and whether moderation stopped the message (then the text is shown as it is).</summary>
public sealed record TutorReply(string Reply, bool Blocked);

/// <summary>
/// The helper could not answer. <paramref name="Code"/>: Learning.TutorUnavailable (ai-service off or no model on our server),
/// Learning.TutorBroken (the reply broke off: drop what was shown, offer "try again"), Learning.TutorFailed, Learning.TutorConsent.
/// </summary>
public sealed class TutorException(string code, string message, int status) : Exception(message)
{
    public string Code { get; } = code;
    public int Status { get; } = status;
}

public interface ITutor
{
    Task<TutorStatus> StatusAsync(Guid studentId, CancellationToken cancellationToken);
    Task<TutorStatus> ConsentAsync(Guid studentId, string version, CancellationToken cancellationToken);
    Task<TutorStatus> WithdrawAsync(Guid studentId, CancellationToken cancellationToken);
    /// <summary>Null when the student may not study the topic (as a lesson or item they may not open).</summary>
    Task<TutorStarted?> StartAsync(Guid studentId, TutorStartRequest request, CancellationToken cancellationToken);
    /// <summary>Null when the conversation is not the student's. <paramref name="names"/>: the student's own name and surname, masked.</summary>
    Task<TutorReply?> SayAsync(Guid studentId, Guid conversationId, string? text, IReadOnlyList<string> names, Func<string, ValueTask> onText,
        CancellationToken cancellationToken);
}
