namespace Ai.Domain;

public enum MessageRole
{
    User,
    Assistant
}

/// <summary>
/// ADR-005 A4: a student's conversation with a model. It belongs to a person (so it can be erased with the account) and
/// is kept only as long as decision 6 says: 90 days after its last message, one year when moderation flagged it.
/// </summary>
public sealed class AiConversation
{
    public const int RawDays = 90;
    public const int FlaggedDays = 365;
    public const int PostponeDays = 7;

    private AiConversation() { }

    public Guid Id { get; private set; }
    public string CallerService { get; private set; } = "";
    public string UseKey { get; private set; } = "";
    /// <summary>The account the words belong to. Editors never see it; they see <see cref="Pseudonym"/>.</summary>
    public Guid SubjectUserId { get; private set; }
    public Guid? InstitutionId { get; private set; }
    public DateTimeOffset StartedAt { get; private set; }
    public DateTimeOffset LastMessageAt { get; private set; }
    public int MessageCount { get; private set; }
    public bool Flagged { get; private set; }
    /// <summary>The day the conversation is deleted, postponements included.</summary>
    public DateTimeOffset DeleteAfter { get; private set; }
    public int PostponeCount { get; private set; }

    /// <summary>The same person is the same name across conversations, without being the account id.</summary>
    public string Pseudonym => "Öğrenci-" + Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(SubjectUserId.ToByteArray()))[..8];

    public static AiConversation Start(string callerService, string useKey, Guid subjectUserId, Guid? institutionId, DateTimeOffset now)
    {
        if (subjectUserId == Guid.Empty) throw AiProblem.Invalid("Ai.ConversationSubject", "Konuşmanın sahibi (kullanıcı) gerekli.");
        return new AiConversation
        {
            Id = Guid.NewGuid(), CallerService = callerService, UseKey = (useKey ?? "").Trim().ToLowerInvariant(), SubjectUserId = subjectUserId,
            InstitutionId = institutionId == Guid.Empty ? null : institutionId, StartedAt = now, LastMessageAt = now, DeleteAfter = now.AddDays(RawDays)
        };
    }

    public AiConversationMessage Add(MessageRole role, string text, string maskedText, DateTimeOffset now, string? model = null, ProviderHosting? hosting = null,
        bool sentMasked = false, string? categories = null)
    {
        MessageCount++;
        LastMessageAt = now;
        // A new message restarts the clock; a postponement already given is kept when it is later.
        var due = now.AddDays(Flagged ? FlaggedDays : RawDays);
        if (due > DeleteAfter) DeleteAfter = due;
        return AiConversationMessage.Create(Id, MessageCount, role, text, maskedText, now, model, hosting, sentMasked, categories);
    }

    public void Flag(DateTimeOffset now)
    {
        Flagged = true;
        var due = LastMessageAt.AddDays(FlaggedDays);
        if (due > DeleteAfter) DeleteAfter = due;
    }

    /// <summary>Decision 6: one more week, as often as needed; who and why is written to the access log by the caller.</summary>
    public void Postpone(DateTimeOffset now)
    {
        DeleteAfter = (DeleteAfter > now ? DeleteAfter : now).AddDays(PostponeDays);
        PostponeCount++;
    }
}

public sealed class AiConversationMessage
{
    public const int MaxLength = 8000;

    private AiConversationMessage() { }

    public Guid Id { get; private set; }
    public Guid ConversationId { get; private set; }
    public int Order { get; private set; }
    public MessageRole Role { get; private set; }
    public string Text { get; private set; } = "";
    /// <summary>The same text with personal details replaced: what an editor sees, and what a cloud model was sent.</summary>
    public string MaskedText { get; private set; } = "";
    public DateTimeOffset At { get; private set; }
    public string? ModelName { get; private set; }
    public ProviderHosting? Hosting { get; private set; }
    /// <summary>True when the model received the masked text (a cloud model); false when it ran on our own server.</summary>
    public bool SentMasked { get; private set; }
    /// <summary>Moderation categories of a student's message, comma separated; null when clean.</summary>
    public string? Categories { get; private set; }

    internal static AiConversationMessage Create(Guid conversationId, int order, MessageRole role, string text, string maskedText, DateTimeOffset now, string? model,
        ProviderHosting? hosting, bool sentMasked, string? categories) => new()
    {
        Id = Guid.NewGuid(), ConversationId = conversationId, Order = order, Role = role, Text = text, MaskedText = maskedText, At = now,
        ModelName = model is { Length: > 80 } ? model[..80] : model, Hosting = hosting, SentMasked = sentMasked, Categories = string.IsNullOrEmpty(categories) ? null : categories
    };
}

public enum AlertKind
{
    /// <summary>Moderation flagged a student's message.</summary>
    Moderation,
    /// <summary>The weekly summary of conversations that will be deleted in the coming week.</summary>
    RetentionDigest
}

/// <summary>Decision 5: what the admin and the editors are told. Shown in the panel; also e-mailed to the addresses in the settings.</summary>
public sealed class AiAlert
{
    private AiAlert() { }

    public Guid Id { get; private set; }
    public AlertKind Kind { get; private set; }
    public Guid? ConversationId { get; private set; }
    public Guid? MessageId { get; private set; }
    public string Summary { get; private set; } = "";
    public DateTimeOffset At { get; private set; }
    public DateTimeOffset? ReviewedAt { get; private set; }
    public Guid? ReviewedBy { get; private set; }
    public string? ReviewNote { get; private set; }
    public DateTimeOffset? EmailedAt { get; private set; }

    public bool Open => ReviewedAt is null;

    public static AiAlert Moderation(Guid conversationId, Guid messageId, IReadOnlyList<string> categories, DateTimeOffset now) => new()
    {
        Id = Guid.NewGuid(), Kind = AlertKind.Moderation, ConversationId = conversationId, MessageId = messageId, Summary = string.Join(", ", categories), At = now
    };

    public static AiAlert Digest(int dueCount, DateTimeOffset from, DateTimeOffset to, DateTimeOffset now) => new()
    {
        Id = Guid.NewGuid(), Kind = AlertKind.RetentionDigest, At = now,
        Summary = $"{from:dd.MM.yyyy} – {to:dd.MM.yyyy} arasında {dueCount} konuşma silinecek."
    };

    public void Review(Guid? by, string? note, DateTimeOffset now)
    {
        if (!Open) throw AiProblem.Conflict("Ai.AlertReviewed", "Bu uyarı zaten incelendi.");
        (ReviewedAt, ReviewedBy, ReviewNote) = (now, by, string.IsNullOrWhiteSpace(note) ? null : note.Trim()[..Math.Min(note.Trim().Length, 500)]);
    }

    public void Emailed(DateTimeOffset now) => EmailedAt = now;
}

/// <summary>Decision 5 and 6: every look at a conversation and every change to deletion is written down, with who and why.</summary>
public sealed class AiAccessLogEntry
{
    private AiAccessLogEntry() { }

    public Guid Id { get; private set; }
    public DateTimeOffset At { get; private set; }
    public Guid? UserId { get; private set; }
    /// <summary>"admin" or "editor".</summary>
    public string Role { get; private set; } = "";
    /// <summary>conversation.view, retention.postpone, retention.switch, institution.setting, sample.keep.</summary>
    public string Action { get; private set; } = "";
    public string? Target { get; private set; }
    public string? Reason { get; private set; }

    public static AiAccessLogEntry Of(Guid? userId, bool admin, string action, string? target, string? reason, DateTimeOffset now) => new()
    {
        Id = Guid.NewGuid(), At = now, UserId = userId, Role = admin ? "admin" : "editor", Action = action, Target = target is { Length: > 200 } ? target[..200] : target,
        Reason = string.IsNullOrWhiteSpace(reason) ? null : reason.Trim()[..Math.Min(reason.Trim().Length, 500)]
    };

    /// <summary>Changes to deletion need a written reason (decision 6).</summary>
    public static string RequireReason(string? reason) =>
        string.IsNullOrWhiteSpace(reason) || reason.Trim().Length < 10 ? throw AiProblem.Invalid("Ai.ReasonRequired", "Gerekçe yazın (en az 10 karakter).") : reason.Trim();
}

/// <summary>Decision 7: whether an institution's students' own words may go to a cloud model. Only the platform admin changes it.</summary>
public sealed class AiInstitutionSetting
{
    private AiInstitutionSetting() { }

    public Guid InstitutionId { get; private set; }
    public string Name { get; private set; } = "";
    public bool StudentTextToCloud { get; private set; }
    public DateTimeOffset UpdatedAt { get; private set; }
    public Guid? UpdatedBy { get; private set; }

    public static AiInstitutionSetting Create(Guid institutionId, string? name, bool allow, Guid? by, DateTimeOffset now)
    {
        if (institutionId == Guid.Empty) throw AiProblem.Invalid("Ai.Institution", "Kurum kimliği gerekli.");
        var setting = new AiInstitutionSetting { InstitutionId = institutionId };
        setting.Change(name, allow, by, now);
        return setting;
    }

    public void Change(string? name, bool allow, Guid? by, DateTimeOffset now)
    {
        name = (name ?? "").Trim();
        if (name.Length > 200) throw AiProblem.Invalid("Ai.Institution", "Kurum adı en çok 200 karakter olabilir.");
        (Name, StudentTextToCloud, UpdatedBy, UpdatedAt) = (name.Length > 0 ? name : Name, allow, by, now);
    }
}
