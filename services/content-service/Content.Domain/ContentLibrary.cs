using EduPlatform.Shared.Kernel.Exceptions;

namespace Content.Domain;

public enum LibraryOwnerType
{
    /// <summary>eduivme's own content (the only kind open in the first release, decision 07.12.2026).</summary>
    Platform,
    /// <summary>An institution's own content; the model is ready, the screens open later.</summary>
    Institution,
    /// <summary>ADR-004 L4.1: a teacher's own library; published without review, seen only by the teacher's students.</summary>
    Teacher
}

/// <summary>
/// The ownership and permission scope of content (ADR-002, decision 8). Every content item lives in exactly one library.
/// </summary>
public sealed class ContentLibrary
{
    public const int MaxNameLength = 200;
    public const int MinCodeLength = 2;
    public const int MaxCodeLength = 60;

    private ContentLibrary() { }

    public Guid Id { get; private set; } = Guid.NewGuid();
    /// <summary>A stable, URL-safe key: lowercase a–z, 0–9 and inner hyphens.</summary>
    public string Code { get; private set; } = string.Empty;
    public string Name { get; private set; } = string.Empty;
    public LibraryOwnerType OwnerType { get; private set; }
    public Guid? InstitutionId { get; private set; }
    /// <summary>ADR-004 L4.1: the teacher who owns a teacher library.</summary>
    public Guid? OwnerUserId { get; private set; }
    /// <summary>ADR-004 decision 8: when the owner's maxöğren package ended; the content is kept 90 days after it.</summary>
    public DateTime? ClosedAt { get; private set; }

    /// <summary>Teacher and institution libraries publish without the editors' review (ADR-004 decision 8).</summary>
    public bool PublishesWithoutReview => OwnerType != LibraryOwnerType.Platform;

    public const int RetentionDays = 90;
    public bool IsActive { get; private set; } = true;
    public DateTime CreatedAt { get; private set; }
    public DateTime? UpdatedAt { get; private set; }

    public static ContentLibrary CreatePlatform(string code, string name, DateTime now) =>
        new() { Code = NormalizeCode(code), Name = NormalizeName(name), OwnerType = LibraryOwnerType.Platform, CreatedAt = now };

    public static ContentLibrary CreateForInstitution(string code, string name, Guid institutionId, DateTime now)
    {
        if (institutionId == Guid.Empty)
            throw new BusinessRuleException("Content.LibraryInstitutionRequired", "Kurum kütüphanesi bir kuruma bağlı olmalıdır.");
        return new ContentLibrary
        {
            Code = NormalizeCode(code), Name = NormalizeName(name), OwnerType = LibraryOwnerType.Institution,
            InstitutionId = institutionId, CreatedAt = now
        };
    }

    /// <summary>ADR-004 L4.1: the one library of a teacher, made the first time they write.</summary>
    public static ContentLibrary CreateForTeacher(Guid teacherId, DateTime now)
    {
        if (teacherId == Guid.Empty)
            throw new BusinessRuleException("Content.LibraryOwnerRequired", "Öğretmen kütüphanesi bir öğretmene bağlı olmalıdır.");
        return new ContentLibrary
        {
            Code = "ogretmen-" + teacherId.ToString("N")[..20], Name = "Öğretmen kütüphanesi", OwnerType = LibraryOwnerType.Teacher,
            OwnerUserId = teacherId, CreatedAt = now
        };
    }

    /// <summary>The owner's package ended: the content stays hidden from students and is erased 90 days later.</summary>
    public void Close(DateTime now)
    {
        ClosedAt ??= now;
        UpdatedAt = now;
    }

    /// <summary>A package bought again within the 90 days brings everything back.</summary>
    public void Reopen(DateTime now)
    {
        ClosedAt = null;
        UpdatedAt = now;
    }

    public bool ErasableAt(DateTime now) => ClosedAt is { } closed && closed.AddDays(RetentionDays) <= now;

    public void Rename(string name, DateTime now)
    {
        Name = NormalizeName(name);
        UpdatedAt = now;
    }

    public void Deactivate(DateTime now)
    {
        IsActive = false;
        UpdatedAt = now;
    }

    public void Activate(DateTime now)
    {
        IsActive = true;
        UpdatedAt = now;
    }

    public static string NormalizeCode(string? code)
    {
        var value = (code ?? string.Empty).Trim().ToLowerInvariant();
        var valid = value.Length is >= MinCodeLength and <= MaxCodeLength
            && value[0] != '-' && value[^1] != '-'
            && value.All(c => c is >= 'a' and <= 'z' or >= '0' and <= '9' or '-');
        return valid
            ? value
            : throw new BusinessRuleException("Content.LibraryCodeInvalid",
                $"Kütüphane kodu {MinCodeLength}–{MaxCodeLength} karakter olmalı; küçük harf (a–z), rakam ve arada tire içerebilir.");
    }

    private static string NormalizeName(string? name)
    {
        var value = (name ?? string.Empty).Trim();
        return value.Length is > 0 and <= MaxNameLength
            ? value
            : throw new BusinessRuleException("Content.LibraryNameInvalid", $"Kütüphane adı 1–{MaxNameLength} karakter olmalıdır.");
    }
}
