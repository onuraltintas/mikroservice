using Content.Domain.Bodies;
using EduPlatform.Shared.Kernel.Exceptions;

namespace Content.Domain;

/// <summary>Revised Bloom taxonomy, the cognitive level a question asks for.</summary>
public enum BloomLevel
{
    Remember,
    Understand,
    Apply,
    Analyze,
    Evaluate,
    Create
}

/// <summary>What the question is for (plan, "Tag ve Facet": soru amacı).</summary>
public enum QuestionPurpose
{
    /// <summary>Hazır bulunuşluk: what the student already knows before a unit.</summary>
    Readiness,
    /// <summary>Konu anlatımında örnek / alıştırma.</summary>
    Practice,
    /// <summary>İzleme: checks learning during the unit.</summary>
    Monitoring,
    /// <summary>Değerlendirme: unit test, exam.</summary>
    Assessment,
    /// <summary>Deneme sınavı.</summary>
    MockExam,
    /// <summary>Çıkmış soru: a question from a past central exam (source exam and year required).</summary>
    PastExam
}

public enum OutcomeRole
{
    Primary,
    Secondary
}

/// <param name="NodeId">The curriculum-service id of the outcome or sub-outcome. Its code and text live there only.</param>
public sealed record OutcomeLink(Guid NodeId, OutcomeRole Role);

/// <summary>
/// Where a content item sits in the curriculum and what kind of item it is: chosen before the question is written,
/// saved with it, used by the list's filters, the test builder's pool rules and the student's study plan
/// (07.12.2026: "soru yazılmadan önce sınıf, ders, konu, kazanım seçilir"). Only curriculum-service ids are kept:
/// names, codes and paths are asked from curriculum-service when shown, and whether the place fits the tree is checked
/// there (ADR-003 amendment, 07.12.2026: the curriculum lives in one place).
/// </summary>
public sealed record ContentClassification(
    IReadOnlyList<string> ExamCodes,
    int? Grade,
    Guid? LessonId,
    Guid? UnitId,
    Guid? TopicId,
    IReadOnlyList<OutcomeLink> Outcomes,
    int? Difficulty,
    BloomLevel? Bloom,
    QuestionPurpose? Purpose,
    string? SourceExam,
    int? SourceYear,
    int? EstimatedSeconds,
    IReadOnlyList<string> Keywords)
{
    public const int MaxOutcomes = 10;
    public const int MaxKeywords = 15;
    public const int MaxKeywordLength = 40;

    public static ContentClassification Empty { get; } = new([], null, null, null, null, [], null, null, null, null, null, null, []);

    public Guid? PrimaryOutcomeId => Outcomes.FirstOrDefault(outcome => outcome.Role == OutcomeRole.Primary)?.NodeId;

    /// <summary>Every curriculum id this classification points at, to resolve or check in one call.</summary>
    public IEnumerable<Guid> NodeIds => new[] { LessonId, UnitId, TopicId }.OfType<Guid>().Concat(Outcomes.Select(outcome => outcome.NodeId));

    /// <summary>Checks the shape; throws for values that can never be right.</summary>
    public ContentClassification Normalize()
    {
        // A JSON request may leave the lists out.
        if (ExamCodes is null || Outcomes is null || Keywords is null)
            return (this with { ExamCodes = ExamCodes ?? [], Outcomes = Outcomes ?? [], Keywords = Keywords ?? [] }).Normalize();
        if (Grade is not null and not (>= 1 and <= 12))
            throw new BusinessRuleException("Content.GradeInvalid", "Sınıf 1–12 arasında olmalıdır.");
        if (Difficulty is not null and not (>= 1 and <= 5))
            throw new BusinessRuleException("Content.DifficultyInvalid", "Zorluk 1–5 arasında olmalıdır.");
        if (EstimatedSeconds is not null and not (>= 5 and <= 3600))
            throw new BusinessRuleException("Content.EstimatedTimeInvalid", "Tahmini çözüm süresi 5 saniye ile 1 saat arasında olmalıdır.");
        if (SourceYear is not null and not (>= 1950 and <= 2100))
            throw new BusinessRuleException("Content.SourceYearInvalid", "Sınav yılı geçerli değil.");
        if (Outcomes.Count > MaxOutcomes)
            throw new BusinessRuleException("Content.TooManyOutcomes", $"Bir içerik en çok {MaxOutcomes} kazanıma bağlanabilir.");
        if (Outcomes.Count(outcome => outcome.Role == OutcomeRole.Primary) > 1)
            throw new BusinessRuleException("Content.OnePrimaryOutcome", "Yalnız bir kazanım birincil olabilir.");
        if (Outcomes.Select(outcome => outcome.NodeId).Distinct().Count() != Outcomes.Count)
            throw new BusinessRuleException("Content.OutcomeRepeated", "Aynı kazanım iki kez seçilmiş.");
        if (Outcomes.Any(outcome => outcome.NodeId == Guid.Empty) || new[] { LessonId, UnitId, TopicId }.Any(id => id == Guid.Empty))
            throw new BusinessRuleException("Content.CurriculumNodeInvalid", "Müfredat seçimi geçerli değil.");
        if ((UnitId is not null || TopicId is not null || Outcomes.Count > 0) && LessonId is null)
            throw new BusinessRuleException("Content.LessonRequired", "Ünite, konu ya da kazanım seçmeden önce ders seçilmelidir.");
        var exams = ExamCodes.Select(code => (code ?? string.Empty).Trim().ToUpperInvariant()).Where(code => code.Length > 0).Distinct().ToArray();
        if (exams.Any(code => code.Length > 20 || !code.All(c => char.IsAsciiLetterOrDigit(c) || c == '_')))
            throw new BusinessRuleException("Content.ExamCodeInvalid", "Sınav kodu geçerli değil.");
        var keywords = Keywords.Select(word => (word ?? string.Empty).Trim()).Where(word => word.Length > 0)
            .Distinct(StringComparer.CurrentCultureIgnoreCase).ToArray();
        if (keywords.Length > MaxKeywords || keywords.Any(word => word.Length > MaxKeywordLength))
            throw new BusinessRuleException("Content.KeywordsInvalid", $"En çok {MaxKeywords} anahtar sözcük, her biri en çok {MaxKeywordLength} karakter.");
        var source = string.IsNullOrWhiteSpace(SourceExam) ? null : SourceExam.Trim();
        if (source is { Length: > 100 }) throw new BusinessRuleException("Content.SourceExamInvalid", "Sınav adı en çok 100 karakter olabilir.");
        return this with { ExamCodes = exams, Keywords = keywords, SourceExam = source };
    }

    /// <summary>
    /// What a question still needs before it can go to review: a lesson, one primary outcome, a difficulty, and for
    /// a past exam question its exam and year.
    /// </summary>
    public void CheckReadyForReview(ContentType type, BodyIssueList issues)
    {
        if (type is not (ContentType.Question or ContentType.Stimulus)) return;
        if (LessonId is null) issues.Incomplete("classification.lesson", "Classification.LessonMissing", "Ders seçilmemiş.");
        if (type != ContentType.Question) return;
        if (TopicId is null) issues.Incomplete("classification.topic", "Classification.TopicMissing", "Konu seçilmemiş.");
        if (!Outcomes.Any(outcome => outcome.Role == OutcomeRole.Primary))
            issues.Incomplete("classification.outcomes", "Classification.PrimaryOutcomeMissing", "Birincil kazanım seçilmemiş.");
        if (Difficulty is null) issues.Incomplete("classification.difficulty", "Classification.DifficultyMissing", "Zorluk seçilmemiş.");
        if (Purpose == QuestionPurpose.PastExam && (SourceExam is null || SourceYear is null))
            issues.Incomplete("classification.source", "Classification.PastExamSource", "Çıkmış soruda sınav adı ve yılı yazılmalı.");
    }
}
