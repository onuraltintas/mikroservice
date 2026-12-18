namespace CourseManagement.Domain;

/// <summary>Who an announcement is about: the whole institution, a course, a group or one student.</summary>
public enum CourseAnnouncementTarget
{
    Workspace = 1,
    Course = 2,
    Group = 3,
    Student = 4
}

/// <summary>
/// An institution's written announcement (MaxKampüs veli planı, Aşama 1, 18.12.2026). It goes out by e-mail as one
/// <see cref="CourseEmail"/> per student of the target, so consent, muting, unsubscribe and delivery work as for every
/// other institution e-mail. The students are fixed when it is sent; a student who joins later does not receive it.
/// </summary>
public sealed class CourseAnnouncement
{
    public const int MaxTitleLength = 120;
    public const int MaxBodyLength = 4000;

    private CourseAnnouncement() { }

    public Guid Id { get; private set; }
    public Guid WorkspaceId { get; private set; }
    /// <summary>The owner or teacher who sent it.</summary>
    public Guid SentByUserId { get; private set; }
    public string Title { get; private set; } = string.Empty;
    public string Body { get; private set; } = string.Empty;
    public CourseAnnouncementTarget Target { get; private set; }
    /// <summary>The course, group or student; null for the whole institution.</summary>
    public Guid? TargetId { get; private set; }
    public CourseEmailAudience Audience { get; private set; }
    public int StudentCount { get; private set; }
    public DateTimeOffset SentAt { get; private set; }

    /// <param name="id">Chosen by the sender's screen, so a repeated request cannot send it twice.</param>
    public static CourseAnnouncement Create(Guid id, Guid workspaceId, Guid sentByUserId, string? title, string? body,
        CourseAnnouncementTarget target, Guid? targetId, CourseEmailAudience audience, int studentCount, DateTimeOffset now)
    {
        if (id == Guid.Empty || workspaceId == Guid.Empty || sentByUserId == Guid.Empty)
            throw new ArgumentException("Announcement, workspace and sender are required.");
        if (!Enum.IsDefined(target) || !Enum.IsDefined(audience)) throw new ArgumentException("Unknown target or audience.");
        if ((target == CourseAnnouncementTarget.Workspace) != (targetId is null) || targetId == Guid.Empty)
            throw new ArgumentException("Only a course, group or student target names its record.", nameof(targetId));
        if (studentCount < 1) throw new ArgumentOutOfRangeException(nameof(studentCount));
        return new CourseAnnouncement
        {
            Id = id, WorkspaceId = workspaceId, SentByUserId = sentByUserId, Title = NormalizeTitle(title), Body = NormalizeBody(body),
            Target = target, TargetId = targetId, Audience = audience, StudentCount = studentCount, SentAt = now.ToUniversalTime()
        };
    }

    public static string NormalizeTitle(string? title)
    {
        var value = (title ?? string.Empty).Trim();
        if (value.Length == 0 || value.Length > MaxTitleLength || value.Any(char.IsControl))
            throw new ArgumentException($"A title of 1–{MaxTitleLength} characters on one line is required.", nameof(title));
        return value;
    }

    public static string NormalizeBody(string? body)
    {
        var value = (body ?? string.Empty).Replace("\r\n", "\n").Trim();
        if (value.Length == 0 || value.Length > MaxBodyLength
            || value.Any(character => char.IsControl(character) && character is not ('\n' or '\t')))
            throw new ArgumentException($"A text of 1–{MaxBodyLength} characters is required.", nameof(body));
        return value;
    }

    /// <summary>The text as e-mail paragraphs: a blank line starts a new one, single line breaks stay inside.</summary>
    public IReadOnlyList<string> Paragraphs => Body.Split("\n\n", StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
        .Where(paragraph => paragraph.Length > 0).ToArray();

    /// <summary>The key of each student's e-mail: one e-mail per announcement and student.</summary>
    public static string EmailKey(Guid announcementId, Guid studentId) => $"{KeyPrefix(announcementId)}{studentId:N}";

    public static string KeyPrefix(Guid announcementId) => $"announcement:{announcementId:N}:";
}
