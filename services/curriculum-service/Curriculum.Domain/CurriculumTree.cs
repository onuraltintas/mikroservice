using EduPlatform.Shared.Kernel.Exceptions;

namespace Curriculum.Domain;

/// <summary>
/// The outcome tree moved out of Koçluk (ADR-003). Every record keeps the id it had in Koçluk, so the read copies in
/// Koçluk and the content service point at the same rows. Published nodes are never deleted, only deactivated.
/// </summary>
public sealed class CurriculumExam
{
    public const int MaxCodeLength = 10;
    private CurriculumExam() { }
    public Guid Id { get; private set; }
    public string Code { get; private set; } = string.Empty;
    public string Name { get; private set; } = string.Empty;
    public int DisplayOrder { get; private set; }
    public bool IsActive { get; private set; } = true;

    public static CurriculumExam Create(Guid id, string code, string name, int displayOrder)
    {
        if (displayOrder < 0) throw Rule.Invalid("Curriculum.ExamInvalid", "Sınav sırası 0 ya da daha büyük olmalıdır.");
        return new CurriculumExam { Id = Rule.Id(id), Code = NormalizeCode(code), Name = Rule.Text(name, 300, "Curriculum.ExamInvalid"), DisplayOrder = displayOrder };
    }

    public void SetActive(bool active) => IsActive = active;

    /// <summary>The code never changes: lessons and editions point at it.</summary>
    public void Edit(string name, int displayOrder)
    {
        var valid = Create(Id, Code, name, displayOrder);
        Name = valid.Name; DisplayOrder = valid.DisplayOrder;
    }

    /// <summary>Same rule as Koçluk: 1–10 characters, A–Z, 0–9 and underscore.</summary>
    public static string NormalizeCode(string? code)
    {
        var value = (code ?? string.Empty).Trim().ToUpperInvariant();
        return value.Length is > 0 and <= MaxCodeLength && value.All(c => c is >= 'A' and <= 'Z' or >= '0' and <= '9' or '_')
            ? value
            : throw Rule.Invalid("Curriculum.ExamCodeInvalid", "Sınav kodu 1–10 karakter; A–Z, 0–9 ve alt çizgi içermelidir.");
    }
}

public sealed class CurriculumVersion
{
    private CurriculumVersion() { }
    public Guid Id { get; private set; }
    public string Code { get; private set; } = string.Empty;
    public string Name { get; private set; } = string.Empty;
    public string VersionLabel { get; private set; } = string.Empty;
    public int ValidFromYear { get; private set; }
    public int ValidToYear { get; private set; }
    public string Source { get; private set; } = string.Empty;
    public string? SourceUrl { get; private set; }
    public bool IsPublished { get; private set; }

    public static CurriculumVersion Create(Guid id, string code, string name, string versionLabel, int validFrom, int validTo,
        string source, string? sourceUrl, bool isPublished)
    {
        if (validFrom is < 2000 or > 2200 || validTo < validFrom || validTo > 2200)
            throw Rule.Invalid("Curriculum.VersionInvalid", "Müfredat sürümünün geçerlilik yıllarını kontrol edin.");
        return new CurriculumVersion
        {
            Id = Rule.Id(id), Code = Rule.Text(code, 100, "Curriculum.VersionInvalid"), Name = Rule.Text(name, 300, "Curriculum.VersionInvalid"),
            VersionLabel = Rule.Text(versionLabel, 100, "Curriculum.VersionInvalid"), ValidFromYear = validFrom, ValidToYear = validTo,
            Source = Rule.Text(source, 300, "Curriculum.VersionInvalid"), SourceUrl = Rule.OptionalHttps(sourceUrl, "Curriculum.VersionInvalid"),
            IsPublished = isPublished
        };
    }

    public void SetPublished(bool published) => IsPublished = published;
}

public sealed class CurriculumLesson
{
    private CurriculumLesson() { }
    public Guid Id { get; private set; }
    public string Source { get; private set; } = string.Empty;
    public string SourceId { get; private set; } = string.Empty;
    public string Name { get; private set; } = string.Empty;
    public int? GradeNumber { get; private set; }
    public string? ExamCode { get; private set; }
    public Guid? CurriculumVersionId { get; private set; }
    public bool IsActive { get; private set; }

    public static CurriculumLesson Create(Guid id, string source, string sourceId, string name, int? gradeNumber, string? examCode,
        Guid? curriculumVersionId, bool isActive)
    {
        if (gradeNumber is < 1 or > 12) throw Rule.Invalid("Curriculum.LessonInvalid", "Sınıf 1–12 arasında olmalıdır.");
        return new CurriculumLesson
        {
            Id = Rule.Id(id), Source = Rule.Text(source, 100, "Curriculum.LessonInvalid"), SourceId = Rule.Text(sourceId, 100, "Curriculum.LessonInvalid"),
            Name = Rule.Text(name, 300, "Curriculum.LessonInvalid"), GradeNumber = gradeNumber,
            ExamCode = string.IsNullOrWhiteSpace(examCode) ? null : CurriculumExam.NormalizeCode(examCode),
            CurriculumVersionId = curriculumVersionId == Guid.Empty ? null : curriculumVersionId, IsActive = isActive
        };
    }

    public void SetActive(bool active) => IsActive = active;

    public void Edit(string name, int? gradeNumber, string? examCode)
    {
        var valid = Create(Id, Source, SourceId, name, gradeNumber, examCode, CurriculumVersionId, IsActive);
        Name = valid.Name; GradeNumber = valid.GradeNumber; ExamCode = valid.ExamCode;
    }

    /// <summary>Same rule as Koçluk: a lesson's curriculum version is set once; a new version is a new lesson.</summary>
    public void AssignVersion(Guid versionId)
    {
        if (versionId == Guid.Empty || CurriculumVersionId.HasValue && CurriculumVersionId != versionId)
            throw Rule.Invalid("Curriculum.LessonVersionFixed", "Dersin program sürümü değiştirilemez; yeni ders kaydı oluşturun.");
        CurriculumVersionId = versionId;
    }
}

public sealed class CurriculumUnit
{
    private CurriculumUnit() { }
    public Guid Id { get; private set; }
    public string Source { get; private set; } = string.Empty;
    public string SourceId { get; private set; } = string.Empty;
    public Guid LessonId { get; private set; }
    public string Name { get; private set; } = string.Empty;
    public int? DisplayOrder { get; private set; }
    public bool IsActive { get; private set; }

    public static CurriculumUnit Create(Guid id, string source, string sourceId, Guid lessonId, string name, int? displayOrder, bool isActive)
    {
        if (lessonId == Guid.Empty || displayOrder < 0) throw Rule.Invalid("Curriculum.UnitInvalid", "Ünitenin dersini ve sırasını kontrol edin.");
        return new CurriculumUnit
        {
            Id = Rule.Id(id), Source = Rule.Text(source, 100, "Curriculum.UnitInvalid"), SourceId = Rule.Text(sourceId, 100, "Curriculum.UnitInvalid"),
            LessonId = lessonId, Name = Rule.Text(name, 300, "Curriculum.UnitInvalid"), DisplayOrder = displayOrder, IsActive = isActive
        };
    }

    public void SetActive(bool active) => IsActive = active;

    public void Edit(string name, int? displayOrder)
    {
        var valid = Create(Id, Source, SourceId, LessonId, name, displayOrder, IsActive);
        Name = valid.Name; DisplayOrder = valid.DisplayOrder;
    }

    /// <summary>Moves the unit to another lesson; its topics move with it (<see cref="CurriculumTopic.MoveTo"/>).</summary>
    public void MoveTo(Guid lessonId) =>
        LessonId = lessonId != Guid.Empty ? lessonId : throw Rule.Invalid("Curriculum.UnitInvalid", "Hedef dersi seçin.");
}

/// <summary>A parentless topic is an upper topic; its children are the individual study topics.</summary>
public sealed class CurriculumTopic
{
    private CurriculumTopic() { }
    public Guid Id { get; private set; }
    public string Source { get; private set; } = string.Empty;
    public string SourceId { get; private set; } = string.Empty;
    public Guid LessonId { get; private set; }
    public Guid UnitId { get; private set; }
    public Guid? ParentId { get; private set; }
    public string Name { get; private set; } = string.Empty;
    public int? DisplayOrder { get; private set; }
    public bool IsActive { get; private set; }
    /// <summary>The average minutes to learn the topic (decision 07.12.2026: study data that describes the curriculum lives here).</summary>
    public int? EstimatedMinutes { get; private set; }
    /// <summary>How much the topic pays off in its exam, 1 (little) to 5 (much); 3 when nobody said.</summary>
    public int YieldWeight { get; private set; } = DefaultYieldWeight;

    public const int DefaultYieldWeight = 3;
    public const int MaxTopicMinutes = 4320;

    public static CurriculumTopic Create(Guid id, string source, string sourceId, Guid lessonId, Guid unitId, Guid? parentId,
        string name, int? displayOrder, bool isActive)
    {
        var topicId = Rule.Id(id);
        if (lessonId == Guid.Empty || unitId == Guid.Empty || parentId == Guid.Empty || parentId == topicId || displayOrder < 0)
            throw Rule.Invalid("Curriculum.TopicInvalid", "Konunun dersini, ünitesini, üst konusunu ve sırasını kontrol edin.");
        return new CurriculumTopic
        {
            Id = topicId, Source = Rule.Text(source, 100, "Curriculum.TopicInvalid"), SourceId = Rule.Text(sourceId, 100, "Curriculum.TopicInvalid"),
            LessonId = lessonId, UnitId = unitId, ParentId = parentId, Name = Rule.Text(name, 300, "Curriculum.TopicInvalid"),
            DisplayOrder = displayOrder, IsActive = isActive
        };
    }

    public void SetActive(bool active) => IsActive = active;

    public void Edit(string name, int? displayOrder)
    {
        var valid = Create(Id, Source, SourceId, LessonId, UnitId, ParentId, name, displayOrder, IsActive);
        Name = valid.Name; DisplayOrder = valid.DisplayOrder;
    }

    public void SetStudy(int? estimatedMinutes, int yieldWeight)
    {
        if (estimatedMinutes is not null and not (>= 1 and <= MaxTopicMinutes))
            throw Rule.Invalid("Curriculum.TopicMinutesInvalid", $"Konu süresi 1–{MaxTopicMinutes} dakika olmalıdır.");
        if (yieldWeight is < 1 or > 5)
            throw Rule.Invalid("Curriculum.TopicYieldInvalid", "Verim ağırlığı 1–5 arasında olmalıdır.");
        EstimatedMinutes = estimatedMinutes;
        YieldWeight = yieldWeight;
    }

    public void MoveTo(Guid lessonId, Guid unitId, Guid? parentId)
    {
        var valid = Create(Id, Source, SourceId, lessonId, unitId, parentId, Name, DisplayOrder, IsActive);
        LessonId = valid.LessonId; UnitId = valid.UnitId; ParentId = valid.ParentId;
    }
}

internal static class Rule
{
    internal static BusinessRuleException Invalid(string code, string message) => new(code, message);

    internal static Guid Id(Guid id) => id != Guid.Empty ? id : throw Invalid("Curriculum.IdRequired", "Kayıt kimliği gereklidir.");

    internal static string Text(string? value, int maxLength, string code)
    {
        var text = (value ?? string.Empty).Trim();
        return text.Length is > 0 && text.Length <= maxLength ? text : throw Invalid(code, $"Metin 1–{maxLength} karakter olmalıdır.");
    }

    internal static string? OptionalHttps(string? url, string code) =>
        string.IsNullOrWhiteSpace(url) ? null : Https(url, code);

    internal static string Https(string? url, string code)
    {
        var value = (url ?? string.Empty).Trim();
        return value.Length <= 1000 && Uri.TryCreate(value, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps
            ? value
            : throw Invalid(code, "Kaynak adresi HTTPS olmalıdır.");
    }
}
