namespace CourseManagement.Domain;

public sealed class StudentRecord
{
    private StudentRecord() { }

    public Guid Id { get; private set; }
    public Guid WorkspaceId { get; private set; }
    public Guid? UserId { get; private set; }
    public string DisplayName { get; private set; } = string.Empty;
    public string? Email { get; private set; }
    public string? PhoneNumber { get; private set; }
    public bool IsActive { get; private set; } = true;
    public DateTimeOffset CreatedAt { get; private set; }
    /// <summary>The user who created this student record (15.12.2026); governs non-owner contact visibility and edits.</summary>
    public Guid? CreatedByUserId { get; private set; }
    /// <summary>The institution stopped e-mails about this student (to the student and the guardians).</summary>
    public bool EmailsMuted { get; private set; }

    /// <summary>Date of birth (15.12.2026): art, music and sports groups are formed by age. Optional.</summary>
    public DateOnly? BirthDate { get; private set; }
    /// <summary>A trial student (15.12.2026): attends one or two lessons before enrolling, so no fee agreement is expected.</summary>
    public bool IsTrial { get; private set; }

    public static StudentRecord Create(Guid id, Guid workspaceId, string displayName, string? email, string? phoneNumber, DateTimeOffset now,
        Guid? createdByUserId = null, DateOnly? birthDate = null, bool isTrial = false)
    {
        if (id == Guid.Empty || workspaceId == Guid.Empty) throw new ArgumentException("Student and workspace identifiers are required.");
        return new StudentRecord
        {
            Id = id,
            WorkspaceId = workspaceId,
            DisplayName = Required(displayName, 200, nameof(displayName)),
            Email = Optional(email, 320, nameof(email))?.ToLowerInvariant(),
            PhoneNumber = Optional(phoneNumber, 40, nameof(phoneNumber)),
            CreatedAt = now,
            CreatedByUserId = createdByUserId == Guid.Empty ? null : createdByUserId,
            BirthDate = ValidBirthDate(birthDate, now),
            IsTrial = isTrial
        };
    }

    /// <summary>A birth date between 1900 and today, or none.</summary>
    public static bool IsValidBirthDate(DateOnly? birthDate, DateTimeOffset now) =>
        birthDate is null || birthDate.Value >= new DateOnly(1900, 1, 1) && birthDate.Value <= DateOnly.FromDateTime(now.UtcDateTime.AddDays(1));

    public void SetBirthDate(DateOnly? birthDate, DateTimeOffset now) => BirthDate = ValidBirthDate(birthDate, now);

    /// <summary>Marks the student as on trial, or enrolls him ("kayda çevir").</summary>
    public void SetTrial(bool isTrial) => IsTrial = isTrial;

    private static DateOnly? ValidBirthDate(DateOnly? birthDate, DateTimeOffset now) => IsValidBirthDate(birthDate, now)
        ? birthDate
        : throw new ArgumentOutOfRangeException(nameof(birthDate), "Birth date must be between 1900 and today.");

    public void LinkAccount(Guid userId)
    {
        if (userId == Guid.Empty || UserId is not null) throw new InvalidOperationException("Student account cannot be linked.");
        UserId = userId;
    }

    public void Update(string displayName, string? email, string? phoneNumber)
    {
        DisplayName = Required(displayName, 200, nameof(displayName));
        Email = Optional(email, 320, nameof(email))?.ToLowerInvariant();
        PhoneNumber = Optional(phoneNumber, 40, nameof(phoneNumber));
    }

    public void SetActive(bool isActive) => IsActive = isActive;

    public void SetEmailsMuted(bool muted) => EmailsMuted = muted;

    /// <summary>The teacher of the student's one-to-one lessons (20.11.2026): sees the student like a group's teacher does.
    /// May be a pending e-mail invitation's id until the teacher accepts.</summary>
    public Guid? OneToOneTeacherUserId { get; private set; }

    public void SetOneToOneTeacher(Guid? teacherUserId) => OneToOneTeacherUserId = teacherUserId == Guid.Empty ? null : teacherUserId;

    /// <summary>The invited teacher accepted: the placeholder (the invitation id) becomes the teacher's account.</summary>
    public void ReplaceOneToOneTeacher(Guid from, Guid to) { if (OneToOneTeacherUserId == from) OneToOneTeacherUserId = to; }

    public void AnonymizeIdentity()
    {
        UserId = null;
        DisplayName = "Silinmiş öğrenci";
        Email = null;
        PhoneNumber = null;
        BirthDate = null;
    }

    private static string Required(string value, int maxLength, string parameter)
    {
        ArgumentNullException.ThrowIfNull(value);
        var normalized = value.Trim();
        if (normalized.Length is < 1 || normalized.Length > maxLength)
            throw new ArgumentException($"Value must contain between 1 and {maxLength} characters.", parameter);
        return normalized;
    }

    private static string? Optional(string? value, int maxLength, string parameter)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        return Required(value, maxLength, parameter);
    }
}
