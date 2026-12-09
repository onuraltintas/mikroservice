using EduPlatform.Shared.Kernel.Exceptions;

namespace Content.Domain;

/// <summary>One section of a template: a lesson and how many of its questions the section takes.</summary>
public sealed record TemplateSection(string Title, Guid LessonId, int QuestionCount, int? TimeLimitMinutes = null);

/// <summary>
/// ADR-002 F2 (09.12.2026): a test or mock-exam template ("deneme şablonu"), e.g. LGS: Türkçe 20, Matematik 20 … with the
/// time and the wrong-answer penalty of that exam. A form is built from a template, by hand or from the published pool.
/// Templates are kept by the content admin; they are settings, not versioned content.
/// </summary>
public sealed class AssessmentTemplate
{
    public const int MaxCodeLength = 40;
    public const int MaxNameLength = 120;
    public const int MaxSections = 20;
    public const int MaxQuestions = 300;

    private AssessmentTemplate() { }

    public Guid Id { get; private set; } = Guid.NewGuid();
    public string Code { get; private set; } = string.Empty;
    public string Name { get; private set; } = string.Empty;
    public string? ExamCode { get; private set; }
    public int? TimeLimitMinutes { get; private set; }
    /// <summary>How much of a right answer one wrong answer takes away: 0.25 (four wrong, one right), 1/3 (LGS), 0 (none).</summary>
    public double WrongPenalty { get; private set; }
    public IReadOnlyList<TemplateSection> Sections { get; private set; } = [];
    public bool IsActive { get; private set; } = true;
    public DateTime CreatedAt { get; private set; }
    public DateTime? UpdatedAt { get; private set; }

    public static AssessmentTemplate Create(string code, string name, string? examCode, int? timeLimitMinutes, double wrongPenalty,
        IReadOnlyList<TemplateSection> sections, DateTime now)
    {
        var template = new AssessmentTemplate { Code = Code_(code), CreatedAt = now };
        template.Set(name, examCode, timeLimitMinutes, wrongPenalty, sections);
        return template;
    }

    public void Update(string name, string? examCode, int? timeLimitMinutes, double wrongPenalty, IReadOnlyList<TemplateSection> sections,
        bool isActive, DateTime now)
    {
        Set(name, examCode, timeLimitMinutes, wrongPenalty, sections);
        IsActive = isActive;
        UpdatedAt = now;
    }

    public int QuestionCount => Sections.Sum(section => section.QuestionCount);

    private void Set(string name, string? examCode, int? timeLimitMinutes, double wrongPenalty, IReadOnlyList<TemplateSection> sections)
    {
        name = (name ?? "").Trim();
        if (name.Length is < 1 or > MaxNameLength) throw Invalid("Name", $"Şablon adı 1–{MaxNameLength} karakter olmalıdır.");
        examCode = string.IsNullOrWhiteSpace(examCode) ? null : examCode.Trim().ToUpperInvariant();
        if (examCode is { Length: > 20 }) throw Invalid("ExamCode", "Sınav kodu en çok 20 karakter olabilir.");
        if (timeLimitMinutes is < 1 or > 600) throw Invalid("Time", "Süre 1–600 dakika olmalıdır.");
        if (double.IsNaN(wrongPenalty) || wrongPenalty is < 0 or > 1) throw Invalid("Penalty", "Yanlış cezası 0 ile 1 arasında olmalıdır.");
        if (sections is null || sections.Count is < 1 or > MaxSections) throw Invalid("Sections", $"Şablonda 1–{MaxSections} bölüm olmalıdır.");
        var clean = new List<TemplateSection>();
        foreach (var section in sections)
        {
            var title = (section.Title ?? "").Trim();
            if (title.Length is < 1 or > 80) throw Invalid("SectionTitle", "Bölüm adı 1–80 karakter olmalıdır.");
            if (section.LessonId == Guid.Empty) throw Invalid("SectionLesson", $"\"{title}\" bölümünün dersi seçilmemiş.");
            if (section.QuestionCount is < 1 or > MaxQuestions) throw Invalid("SectionCount", $"\"{title}\" bölümünde 1–{MaxQuestions} soru olmalıdır.");
            if (section.TimeLimitMinutes is < 1 or > 600) throw Invalid("SectionTime", $"\"{title}\" bölümünün süresi 1–600 dakika olmalıdır.");
            clean.Add(section with { Title = title });
        }
        if (clean.Sum(section => section.QuestionCount) > MaxQuestions) throw Invalid("Total", $"Şablonda en çok {MaxQuestions} soru olabilir.");
        (Name, ExamCode, TimeLimitMinutes, WrongPenalty, Sections) = (name, examCode, timeLimitMinutes, Math.Round(wrongPenalty, 4), clean);
    }

    private static string Code_(string code)
    {
        code = (code ?? "").Trim().ToLowerInvariant();
        if (code.Length is < 2 or > MaxCodeLength || !code.All(c => c is >= 'a' and <= 'z' or >= '0' and <= '9' or '-'))
            throw Invalid("Code", $"Şablon kodu 2–{MaxCodeLength} karakter olmalı; küçük harf, rakam ve tire içerebilir.");
        return code;
    }

    private static BusinessRuleException Invalid(string what, string message) => new("Content.Template" + what + "Invalid", message);
}
