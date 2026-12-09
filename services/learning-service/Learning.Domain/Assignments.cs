using System.Security.Cryptography;
using EduPlatform.Shared.Kernel.Exceptions;

namespace Learning.Domain;

/// <summary>
/// ADR-004 L2.1: a teacher's class in maxöğren. Students join with its code; the teacher sees only who joined. Works the same
/// for an independent teacher, a kurs (maxkampüs) and a kurum (maxkoç, Hızlı Okuma).
/// </summary>
public sealed class LearningClass
{
    public const int MaxMembers = 500;
    private const string CodeAlphabet = "ABCDEFGHJKLMNPRSTUVYZ23456789";

    private LearningClass() { }

    public Guid Id { get; private set; } = Guid.NewGuid();
    public Guid OwnerId { get; private set; }
    /// <summary>The product the teacher works in (coaching, speed-reading, course-management, learning).</summary>
    public string OwnerProduct { get; private set; } = string.Empty;
    public string Name { get; private set; } = string.Empty;
    public string Code { get; private set; } = string.Empty;
    public DateTime CreatedAt { get; private set; }
    public DateTime? ArchivedAt { get; private set; }

    public static LearningClass Create(Guid ownerId, string ownerProduct, string name, DateTime now)
    {
        var item = new LearningClass { OwnerId = ownerId, OwnerProduct = ownerProduct, CreatedAt = now, Code = NewCode() };
        item.Rename(name);
        return item;
    }

    public void Rename(string name)
    {
        var value = (name ?? string.Empty).Trim();
        if (value.Length is 0 or > 80) throw new BusinessRuleException("Learning.ClassName", "Sınıf adı 1 ile 80 karakter arasında olmalıdır.");
        Name = value;
    }

    public void NewJoinCode() => Code = NewCode();

    public void Archive(DateTime now) => ArchivedAt ??= now;

    public static string NewCode() => new(Enumerable.Range(0, 8).Select(_ => CodeAlphabet[RandomNumberGenerator.GetInt32(CodeAlphabet.Length)]).ToArray());

    public static string NormalizeCode(string? code) => new((code ?? string.Empty).ToUpperInvariant().Where(char.IsLetterOrDigit).ToArray());
}

public sealed class ClassMember
{
    private ClassMember() { }

    public Guid Id { get; private set; } = Guid.NewGuid();
    public Guid ClassId { get; private set; }
    public Guid StudentId { get; private set; }
    /// <summary>The name the student signed in with, so the teacher can tell who joined; erased with the account.</summary>
    public string DisplayName { get; private set; } = string.Empty;
    public DateTime JoinedAt { get; private set; }

    public static ClassMember Join(Guid classId, Guid studentId, string displayName, DateTime now) => new()
    {
        ClassId = classId, StudentId = studentId, JoinedAt = now,
        DisplayName = string.IsNullOrWhiteSpace(displayName) ? "Öğrenci" : displayName.Trim()[..Math.Min(displayName.Trim().Length, 120)]
    };
}

public enum AssignmentStatus
{
    Draft,
    Published,
    Closed
}

/// <summary>
/// ADR-004 7: an assignment of topic-package items (content to study, tests to solve). Once published its items do not change;
/// the key of a test shows after the student submits.
/// </summary>
public sealed class Assignment
{
    public const int MaxItems = 30;
    private readonly List<AssignmentItem> _items = [];

    private Assignment() { }

    public Guid Id { get; private set; } = Guid.NewGuid();
    public Guid ClassId { get; private set; }
    public Guid OwnerId { get; private set; }
    public string Title { get; private set; } = string.Empty;
    public string? Instructions { get; private set; }
    public DateTime? AvailableFrom { get; private set; }
    public DateTime DueAt { get; private set; }
    /// <summary>Late work is accepted and marked late.</summary>
    public bool AllowLate { get; private set; }
    /// <summary>Every member of the class, also those who join later; otherwise only the students picked.</summary>
    public bool AllMembers { get; private set; }
    public AssignmentStatus Status { get; private set; }
    public DateTime CreatedAt { get; private set; }
    public DateTime? PublishedAt { get; private set; }
    public IReadOnlyList<AssignmentItem> Items => _items;

    public static Assignment Create(Guid classId, Guid ownerId, DateTime now) =>
        new() { ClassId = classId, OwnerId = ownerId, CreatedAt = now, Status = AssignmentStatus.Draft };

    public void Edit(string title, string? instructions, DateTime? availableFrom, DateTime dueAt, bool allowLate, bool allMembers,
        IReadOnlyList<AssignmentItem> items, DateTime now)
    {
        if (Status != AssignmentStatus.Draft) throw new BusinessRuleException("Learning.AssignmentPublished", "Yayımlanmış ödev değiştirilemez.");
        var value = (title ?? string.Empty).Trim();
        if (value.Length is 0 or > 150) throw new BusinessRuleException("Learning.AssignmentTitle", "Ödev başlığı 1 ile 150 karakter arasında olmalıdır.");
        if (instructions is { Length: > 4_000 }) throw new BusinessRuleException("Learning.AssignmentInstructions", "Açıklama en çok 4000 karakter olabilir.");
        if (availableFrom is { } from && from >= dueAt) throw new BusinessRuleException("Learning.AssignmentDates", "Teslim tarihi başlangıçtan sonra olmalıdır.");
        if (dueAt <= now) throw new BusinessRuleException("Learning.AssignmentDue", "Teslim tarihi ileride olmalıdır.");
        if (items.Count is 0 or > MaxItems) throw new BusinessRuleException("Learning.AssignmentItems", $"Ödevde 1 ile {MaxItems} arasında içerik olmalıdır.");
        if (items.Select(item => item.PackageItemId).Distinct().Count() != items.Count)
            throw new BusinessRuleException("Learning.AssignmentDuplicate", "Bir içerik ödeve bir kez eklenebilir.");
        Title = value;
        Instructions = string.IsNullOrWhiteSpace(instructions) ? null : instructions.Trim();
        AvailableFrom = availableFrom;
        DueAt = dueAt;
        AllowLate = allowLate;
        AllMembers = allMembers;
        _items.Clear();
        for (var i = 0; i < items.Count; i++) _items.Add(items[i].Placed(Id, i + 1));
    }

    public void Publish(DateTime now)
    {
        if (Status != AssignmentStatus.Draft) throw new BusinessRuleException("Learning.AssignmentPublished", "Ödev zaten yayımlandı.");
        if (_items.Count == 0) throw new BusinessRuleException("Learning.AssignmentItems", "Boş ödev yayımlanamaz.");
        if (DueAt <= now) throw new BusinessRuleException("Learning.AssignmentDue", "Teslim tarihi geçmiş ödev yayımlanamaz.");
        Status = AssignmentStatus.Published;
        PublishedAt = now;
    }

    public void Close() => Status = AssignmentStatus.Closed;

    public bool IsOpenFor(DateTime now) => Status == AssignmentStatus.Published && (AvailableFrom is null || AvailableFrom <= now)
        && (now <= DueAt || AllowLate);
}

public sealed class AssignmentItem
{
    private AssignmentItem() { }

    public Guid Id { get; private set; } = Guid.NewGuid();
    public Guid AssignmentId { get; private set; }
    public int Order { get; private set; }
    public Guid PackageItemId { get; private set; }
    public Guid TopicId { get; private set; }
    public Guid ContentId { get; private set; }
    public int VersionNo { get; private set; }
    public string ContentType { get; private set; } = string.Empty;
    public string Title { get; private set; } = string.Empty;
    public PackageItemRole Role { get; private set; }

    public bool IsTest => Role is PackageItemRole.TopicTest or PackageItemRole.Practice or PackageItemRole.PastQuestions;

    public static AssignmentItem From(TopicPackageItem item, Guid topicId) => new()
    {
        PackageItemId = item.Id, TopicId = topicId, ContentId = item.ContentId, VersionNo = item.VersionNo, ContentType = item.ContentType,
        Title = item.Title, Role = item.Role
    };

    internal AssignmentItem Placed(Guid assignmentId, int order) => new()
    {
        AssignmentId = assignmentId, Order = order, PackageItemId = PackageItemId, TopicId = TopicId, ContentId = ContentId,
        VersionNo = VersionNo, ContentType = ContentType, Title = Title, Role = Role
    };
}

public enum RecipientStatus
{
    Assigned,
    Submitted,
    Graded
}

/// <summary>A student's copy of an assignment: when it was handed in, late or not, and the score.</summary>
public sealed class AssignmentRecipient
{
    private AssignmentRecipient() { }

    public Guid Id { get; private set; } = Guid.NewGuid();
    public Guid AssignmentId { get; private set; }
    public Guid StudentId { get; private set; }
    public RecipientStatus Status { get; private set; }
    public DateTime AssignedAt { get; private set; }
    public DateTime? SubmittedAt { get; private set; }
    public bool Late { get; private set; }
    public double? Score { get; private set; }
    public double? Max { get; private set; }
    public bool NeedsGrading { get; private set; }
    public string? TeacherNote { get; private set; }
    public DateTime? GradedAt { get; private set; }
    /// <summary>ADR-004 L2.4: when the "son gün yaklaşıyor" notice went out (once).</summary>
    public DateTime? ReminderSentAt { get; private set; }

    public void Reminded(DateTime now) => ReminderSentAt ??= now;

    public double? Percent => Max is > 0 ? Math.Round(100 * (Score ?? 0) / Max.Value, 1) : null;

    public static AssignmentRecipient Assign(Guid assignmentId, Guid studentId, DateTime now) =>
        new() { AssignmentId = assignmentId, StudentId = studentId, AssignedAt = now, Status = RecipientStatus.Assigned };

    public void Submit(double score, double max, bool needsGrading, DateTime dueAt, DateTime now)
    {
        if (Status != RecipientStatus.Assigned) throw new BusinessRuleException("Learning.AssignmentSubmitted", "Ödev zaten teslim edildi.");
        Status = needsGrading ? RecipientStatus.Submitted : RecipientStatus.Graded;
        SubmittedAt = now;
        Late = now > dueAt;
        Score = score;
        Max = max;
        NeedsGrading = needsGrading;
        if (!needsGrading) GradedAt = now;
    }

    public void Grade(double score, double max, string? note, DateTime now)
    {
        if (Status == RecipientStatus.Assigned) throw new BusinessRuleException("Learning.AssignmentNotSubmitted", "Öğrenci ödevi henüz teslim etmedi.");
        if (note is { Length: > 2_000 }) throw new BusinessRuleException("Learning.AssignmentNote", "Not en çok 2000 karakter olabilir.");
        Score = score;
        Max = max;
        TeacherNote = string.IsNullOrWhiteSpace(note) ? TeacherNote : note.Trim();
        NeedsGrading = false;
        Status = RecipientStatus.Graded;
        GradedAt = now;
    }
}
