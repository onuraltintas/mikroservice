namespace Learning.Domain;

/// <summary>
/// ADR-005 A4 / ADR-004: the student's consent to the study helper (the text's version and when). No conversation starts
/// without it; withdrawing it closes the helper. Only the consent is kept here, never the conversation.
/// </summary>
public sealed class TutorConsent
{
    private TutorConsent() { }

    public Guid StudentId { get; private set; }
    public string Version { get; private set; } = string.Empty;
    public DateTime AcceptedAt { get; private set; }

    public static TutorConsent Accept(Guid studentId, string version, DateTime now) => new() { StudentId = studentId, Version = version, AcceptedAt = now };
}

/// <summary>
/// Which student and topic an ai-service conversation belongs to, so only its own student writes in it. The words are kept
/// (and erased) by ai-service; this row holds none of them.
/// </summary>
public sealed class TutorConversation
{
    private TutorConversation() { }

    public Guid Id { get; private set; }
    public Guid StudentId { get; private set; }
    public Guid TopicId { get; private set; }
    public DateTime StartedAt { get; private set; }

    public static TutorConversation Start(Guid id, Guid studentId, Guid topicId, DateTime now) =>
        new() { Id = id, StudentId = studentId, TopicId = topicId, StartedAt = now };
}
