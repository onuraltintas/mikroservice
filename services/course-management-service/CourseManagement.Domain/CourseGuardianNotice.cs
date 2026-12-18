namespace CourseManagement.Domain;

public enum CourseGuardianNoticeKind { LessonChanged = 1, AssignmentNew = 2, AssignmentReviewed = 3, Absence = 4, Announcement = 5 }

public enum CourseGuardianNoticeStatus { Pending = 1, Sent = 2, Skipped = 3 }

/// <summary>
/// An in-app notice to a student's guardians who have accounts (veli planı Aşama 6, 18.12.2026). Found after the same
/// correction window as the institution e-mails and checked again when sent: a corrected mark tells no one.
/// One row per occasion and student; the guardians are looked up when it is sent.
/// </summary>
public sealed class CourseGuardianNotice
{
    public const int MaxDedupKeyLength = 200;

    private CourseGuardianNotice() { }

    public Guid Id { get; private set; }
    public Guid WorkspaceId { get; private set; }
    public CourseGuardianNoticeKind Kind { get; private set; }
    public Guid StudentId { get; private set; }
    /// <summary>The lesson, series, assignment or announcement it is about.</summary>
    public Guid ReferenceId { get; private set; }
    public string DedupKey { get; private set; } = string.Empty;
    public CourseGuardianNoticeStatus Status { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset? HandledAt { get; private set; }

    public static CourseGuardianNotice Create(Guid workspaceId, CourseGuardianNoticeKind kind, Guid studentId, Guid referenceId,
        string dedupKey, DateTimeOffset now)
    {
        if (workspaceId == Guid.Empty || studentId == Guid.Empty || referenceId == Guid.Empty || !Enum.IsDefined(kind)
            || string.IsNullOrWhiteSpace(dedupKey) || dedupKey.Length > MaxDedupKeyLength)
            throw new ArgumentException("Guardian notice details are invalid.");
        return new CourseGuardianNotice
        {
            Id = Guid.NewGuid(), WorkspaceId = workspaceId, Kind = kind, StudentId = studentId, ReferenceId = referenceId,
            DedupKey = dedupKey, Status = CourseGuardianNoticeStatus.Pending, CreatedAt = now
        };
    }

    public void MarkSent(DateTimeOffset now) => Handle(CourseGuardianNoticeStatus.Sent, now);

    public void Skip(DateTimeOffset now) => Handle(CourseGuardianNoticeStatus.Skipped, now);

    private void Handle(CourseGuardianNoticeStatus status, DateTimeOffset now)
    {
        if (Status != CourseGuardianNoticeStatus.Pending) return;
        Status = status;
        HandledAt = now;
    }
}
