namespace CourseManagement.Domain;

/// <summary>How the teacher found a student's homework in class (no student submission needed).</summary>
public enum CourseAssignmentCompletion
{
    NotMarked = 0,
    Done = 1,
    Partial = 2,
    NotDone = 3
}

public sealed class CourseAssignmentRecipient
{
    public const int MaxCompletionNoteLength = 500;
    public const int MaxFeedbackLength = 3000;

    private CourseAssignmentRecipient() { }

    public Guid Id { get; private set; }
    public Guid WorkspaceId { get; private set; }
    public Guid AssignmentId { get; private set; }
    public Guid StudentId { get; private set; }
    public CourseAssignmentCompletion Completion { get; private set; }
    public string? CompletionNote { get; private set; }
    public Guid? CompletionMarkedByUserId { get; private set; }
    public DateTimeOffset? CompletionMarkedAt { get; private set; }
    // The teacher's score and feedback live here, not on the submission: a teacher grades without a student portal (18.12.2026).
    public decimal? Score { get; private set; }
    public string? Feedback { get; private set; }
    public Guid? ReviewedByUserId { get; private set; }
    public DateTimeOffset? ReviewedAt { get; private set; }

    public static CourseAssignmentRecipient Create(Guid id, Guid workspaceId, Guid assignmentId, Guid studentId)
    {
        if (id == Guid.Empty || workspaceId == Guid.Empty || assignmentId == Guid.Empty || studentId == Guid.Empty)
            throw new ArgumentException("Assignment recipient identifiers are required.");
        return new CourseAssignmentRecipient { Id = id, WorkspaceId = workspaceId, AssignmentId = assignmentId, StudentId = studentId };
    }

    /// <summary>Records the teacher's mark. Returns false when nothing changed (same mark and note).</summary>
    public bool MarkCompletion(CourseAssignmentCompletion completion, string? note, Guid markedByUserId, DateTimeOffset markedAt)
    {
        if (!Enum.IsDefined(completion)) throw new ArgumentOutOfRangeException(nameof(completion));
        if (markedByUserId == Guid.Empty || markedAt == default)
            throw new ArgumentException("The marking teacher and time are required.");
        var normalized = string.IsNullOrWhiteSpace(note) ? null : note.Trim();
        if (normalized?.Length > MaxCompletionNoteLength)
            throw new ArgumentException($"A note cannot exceed {MaxCompletionNoteLength} characters.", nameof(note));
        if (completion == CourseAssignmentCompletion.NotMarked) normalized = null;
        if (Completion == completion && CompletionNote == normalized) return false;

        Completion = completion;
        CompletionNote = normalized;
        if (completion == CourseAssignmentCompletion.NotMarked)
        {
            CompletionMarkedByUserId = null;
            CompletionMarkedAt = null;
        }
        else
        {
            CompletionMarkedByUserId = markedByUserId;
            CompletionMarkedAt = markedAt.ToUniversalTime();
        }
        return true;
    }

    /// <summary>Whether a score (0–100, up to two decimals) and feedback can be saved: at least one of them is required.</summary>
    public static bool IsValidReview(decimal? score, string? feedback)
    {
        if (score is { } value && (value < 0 || value > 100 || decimal.Round(value, 2) != value)) return false;
        if (feedback?.Trim().Length > MaxFeedbackLength) return false;
        return score is not null || !string.IsNullOrWhiteSpace(feedback);
    }

    /// <summary>Records the teacher's score and feedback. Returns false when nothing changed.</summary>
    public bool Review(decimal? score, string? feedback, Guid reviewerUserId, DateTimeOffset reviewedAt)
    {
        if (!IsValidReview(score, feedback))
            throw new ArgumentException("A score between 0 and 100 (two decimals) or feedback is required.", nameof(score));
        if (reviewerUserId == Guid.Empty || reviewedAt == default)
            throw new ArgumentException("Review identifiers and time are required.");
        var normalized = string.IsNullOrWhiteSpace(feedback) ? null : feedback.Trim();
        if (ReviewedAt is not null && Score == score && Feedback == normalized) return false;
        Score = score;
        Feedback = normalized;
        ReviewedByUserId = reviewerUserId;
        ReviewedAt = reviewedAt.ToUniversalTime();
        return true;
    }

    /// <summary>A revised submission needs a new look, so the previous review is dropped.</summary>
    public void ClearReview()
    {
        Score = null;
        Feedback = null;
        ReviewedByUserId = null;
        ReviewedAt = null;
    }
}
