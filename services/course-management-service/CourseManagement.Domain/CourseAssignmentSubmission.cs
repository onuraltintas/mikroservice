namespace CourseManagement.Domain;

public sealed class CourseAssignmentSubmission
{
    private CourseAssignmentSubmission() { }

    public Guid Id { get; private set; }
    public Guid WorkspaceId { get; private set; }
    public Guid AssignmentId { get; private set; }
    public Guid StudentId { get; private set; }
    public string? Text { get; private set; }
    public DateTimeOffset SubmittedAt { get; private set; }

    public static CourseAssignmentSubmission Create(Guid id, Guid workspaceId, Guid assignmentId, Guid studentId,
        string? text, DateTimeOffset submittedAt)
    {
        if (id == Guid.Empty || workspaceId == Guid.Empty || assignmentId == Guid.Empty || studentId == Guid.Empty)
            throw new ArgumentException("Assignment submission identifiers are required.");
        return new CourseAssignmentSubmission
        {
            Id = id,
            WorkspaceId = workspaceId,
            AssignmentId = assignmentId,
            StudentId = studentId,
            Text = Normalize(text),
            SubmittedAt = submittedAt.ToUniversalTime()
        };
    }

    /// <summary>Replaces the answer. The caller drops the recipient's review (<see cref="CourseAssignmentRecipient.ClearReview"/>).</summary>
    public void UpdateSubmission(string? text, DateTimeOffset submittedAt)
    {
        Text = Normalize(text);
        SubmittedAt = submittedAt.ToUniversalTime();
    }

    private static string? Normalize(string? value, int maximum = 8000)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var normalized = value.Trim();
        if (normalized.Length > maximum) throw new ArgumentException($"Text cannot exceed {maximum} characters.", nameof(value));
        return normalized;
    }
}
