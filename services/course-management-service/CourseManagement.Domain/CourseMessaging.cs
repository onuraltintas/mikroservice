namespace CourseManagement.Domain;

/// <summary>Who writes with the guardian: one teacher of the student, or the institution itself (veli planı Aşama 5).</summary>
public enum CourseConversationKind
{
    TeacherGuardian = 1,
    InstitutionGuardian = 2
}

/// <summary>The side a message was written from.</summary>
public enum CourseMessageSide
{
    Staff = 1,
    Guardian = 2
}

/// <summary>
/// A conversation between the institution's side and a guardian about one student (veli planı Aşama 5, 18.12.2026), adapted
/// from maxkoç's CoachingConversation. The guardian side is the institution's guardian record, not an account: whoever is
/// linked to that record now reads it, and removing the link ends the access at once. One conversation per kind, student,
/// guardian record and teacher. In an institution conversation every owner of the workspace shares the inbox.
/// </summary>
public sealed class CourseConversation
{
    private CourseConversation() { }

    public Guid Id { get; private set; }
    public Guid WorkspaceId { get; private set; }
    public CourseConversationKind Kind { get; private set; }
    public Guid StudentId { get; private set; }
    public Guid GuardianContactId { get; private set; }
    /// <summary>The teacher of a teacher conversation; null in an institution conversation.</summary>
    public Guid? TeacherUserId { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset LastMessageAt { get; private set; }
    public DateTimeOffset? StaffReadAt { get; private set; }
    public DateTimeOffset? GuardianReadAt { get; private set; }
    public int MessageCount { get; private set; }

    public static CourseConversation Create(Guid id, Guid workspaceId, CourseConversationKind kind, Guid studentId, Guid guardianContactId,
        Guid? teacherUserId, DateTimeOffset now)
    {
        if (id == Guid.Empty || workspaceId == Guid.Empty || studentId == Guid.Empty || guardianContactId == Guid.Empty || !Enum.IsDefined(kind)
            || kind == CourseConversationKind.TeacherGuardian && (teacherUserId is null || teacherUserId == Guid.Empty)
            || kind == CourseConversationKind.InstitutionGuardian && teacherUserId is not null)
            throw new ArgumentException("Geçersiz yazışma tarafları.");
        return new CourseConversation
        {
            Id = id, WorkspaceId = workspaceId, Kind = kind, StudentId = studentId, GuardianContactId = guardianContactId,
            TeacherUserId = teacherUserId, CreatedAt = now, LastMessageAt = now
        };
    }

    public DateTimeOffset? ReadAtOf(CourseMessageSide side) => side == CourseMessageSide.Staff ? StaffReadAt : GuardianReadAt;

    /// <summary>True when the side has seen every message (or there is none yet).</summary>
    public bool IsReadBy(CourseMessageSide side) => MessageCount == 0 || ReadAtOf(side) >= LastMessageAt;

    public void MarkRead(CourseMessageSide side, DateTimeOffset now)
    {
        if (side == CourseMessageSide.Staff) StaffReadAt = now;
        else GuardianReadAt = now;
    }

    public void Record(CourseMessage message)
    {
        if (message.ConversationId != Id) throw new InvalidOperationException("Message does not belong here.");
        LastMessageAt = message.SentAt;
        MessageCount++;
        MarkRead(message.Side, message.SentAt);
    }
}

public sealed class CourseMessage
{
    public const int MaxBodyLength = 4000;

    private CourseMessage() { }

    public Guid Id { get; private set; }
    public Guid WorkspaceId { get; private set; }
    public Guid ConversationId { get; private set; }
    public CourseMessageSide Side { get; private set; }
    public Guid SenderUserId { get; private set; }
    public string Body { get; private set; } = string.Empty;
    public DateTimeOffset SentAt { get; private set; }

    /// <summary>The trimmed text, or null when it is empty, too long or carries control characters other than line breaks.</summary>
    public static string? CleanBody(string? body)
    {
        var text = (body ?? string.Empty).Replace("\r\n", "\n").Trim();
        if (text.Length is 0 or > MaxBodyLength) return null;
        return text.Any(character => char.IsControl(character) && character is not '\n' and not '\t') ? null : text;
    }

    /// <param name="withAttachment">A message that carries a file may have no text (veli planı Aşama 6).</param>
    public static CourseMessage Create(Guid id, CourseConversation conversation, CourseMessageSide side, Guid senderUserId, string? body,
        DateTimeOffset now, bool withAttachment = false)
    {
        var text = withAttachment && string.IsNullOrWhiteSpace(body) ? string.Empty : CleanBody(body);
        if (id == Guid.Empty || senderUserId == Guid.Empty || text is null || !Enum.IsDefined(side))
            throw new ArgumentException("Mesaj boş olamaz ve en fazla 4000 karakter olabilir.");
        return new CourseMessage
        {
            Id = id, WorkspaceId = conversation.WorkspaceId, ConversationId = conversation.Id, Side = side, SenderUserId = senderUserId,
            Body = text, SentAt = now
        };
    }
}

/// <summary>
/// A file sent with a message (veli planı Aşama 6, 18.12.2026). Stored and virus-scanned like homework files; removed with
/// its conversation.
/// </summary>
public sealed class CourseMessageAttachment
{
    public const int MaxFileNameLength = 200;

    private CourseMessageAttachment() { }

    public Guid Id { get; private set; }
    public Guid WorkspaceId { get; private set; }
    public Guid ConversationId { get; private set; }
    public Guid MessageId { get; private set; }
    public string FileName { get; private set; } = string.Empty;
    public string ContentType { get; private set; } = string.Empty;
    public long SizeBytes { get; private set; }
    public string Sha256 { get; private set; } = string.Empty;
    public string StorageKey { get; private set; } = string.Empty;
    public DateTimeOffset CreatedAt { get; private set; }

    public static string KeyFor(Guid workspaceId, Guid conversationId, Guid attachmentId) =>
        $"messages/{workspaceId:N}/{conversationId:N}/{attachmentId:N}";

    public static CourseMessageAttachment Create(Guid id, CourseMessage message, string fileName, string contentType, long sizeBytes,
        string sha256, string storageKey, DateTimeOffset now)
    {
        // Browsers on Windows may send a full path; the server runs on Linux, where Path.GetFileName keeps backslashes.
        var name = Path.GetFileName((fileName ?? string.Empty).Trim().Replace('\\', '/'));
        if (id == Guid.Empty || name.Length is 0 or > MaxFileNameLength || string.IsNullOrWhiteSpace(contentType) || sizeBytes <= 0
            || string.IsNullOrWhiteSpace(sha256) || string.IsNullOrWhiteSpace(storageKey))
            throw new ArgumentException("Dosya bilgileri geçersiz.");
        return new CourseMessageAttachment
        {
            Id = id, WorkspaceId = message.WorkspaceId, ConversationId = message.ConversationId, MessageId = message.Id, FileName = name,
            ContentType = contentType, SizeBytes = sizeBytes, Sha256 = sha256, StorageKey = storageKey, CreatedAt = now
        };
    }
}

/// <summary>
/// The owner read a teacher's conversation with a guardian, with a written reason (as in maxkoç). Both sides see that and when.
/// </summary>
public sealed class CourseConversationAccess
{
    private CourseConversationAccess() { }

    public Guid Id { get; private set; }
    public Guid WorkspaceId { get; private set; }
    public Guid ConversationId { get; private set; }
    public Guid ViewerUserId { get; private set; }
    public string Reason { get; private set; } = string.Empty;
    public DateTimeOffset AccessedAt { get; private set; }

    public static string? CleanReason(string? reason)
    {
        var text = (reason ?? string.Empty).Trim();
        return text.Length is < 10 or > 500 || text.Any(char.IsControl) ? null : text;
    }

    public static CourseConversationAccess Create(Guid id, CourseConversation conversation, Guid viewerUserId, string? reason, DateTimeOffset now)
    {
        var text = CleanReason(reason) ?? throw new ArgumentException("İnceleme gerekçesi 10–500 karakter olmalıdır.");
        if (id == Guid.Empty || viewerUserId == Guid.Empty) throw new ArgumentException("Inspector is required.");
        return new CourseConversationAccess
        {
            Id = id, WorkspaceId = conversation.WorkspaceId, ConversationId = conversation.Id, ViewerUserId = viewerUserId, Reason = text,
            AccessedAt = now
        };
    }
}
