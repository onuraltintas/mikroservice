namespace Curriculum.Domain;

/// <summary>An official MEB or ÖSYM programme edition the outcomes are taken from.</summary>
public sealed class OfficialEdition
{
    private OfficialEdition() { }
    public Guid Id { get; private set; }
    public string Code { get; private set; } = string.Empty;
    public string ExamCode { get; private set; } = string.Empty;
    public int? GradeNumber { get; private set; }
    public string SubjectName { get; private set; } = string.Empty;
    public int AcademicYearStart { get; private set; }
    public int AcademicYearEnd { get; private set; }
    public string SourceUrl { get; private set; } = string.Empty;
    public string DocumentSha256 { get; private set; } = string.Empty;
    public string ScopeEvidenceUrl { get; private set; } = string.Empty;
    public string PackageSha256 { get; private set; } = string.Empty;

    public static OfficialEdition Create(Guid id, string code, string examCode, int? gradeNumber, string subjectName, int yearStart, int yearEnd,
        string sourceUrl, string documentSha256, string scopeEvidenceUrl, string? packageSha256)
    {
        const string error = "Curriculum.EditionInvalid";
        if (gradeNumber is < 1 or > 12 || yearStart is < 2000 or > 2200 || yearEnd < yearStart || yearEnd > 2200)
            throw Rule.Invalid(error, "Programın sınıfını ve geçerlilik yıllarını kontrol edin.");
        var document = Sha256(documentSha256, error);
        return new OfficialEdition
        {
            Id = Rule.Id(id), Code = Rule.Text(code, 100, error), ExamCode = CurriculumExam.NormalizeCode(examCode), GradeNumber = gradeNumber,
            SubjectName = Rule.Text(subjectName, 300, error), AcademicYearStart = yearStart, AcademicYearEnd = yearEnd,
            SourceUrl = Rule.Https(sourceUrl, error), DocumentSha256 = document, ScopeEvidenceUrl = Rule.Https(scopeEvidenceUrl, error),
            PackageSha256 = packageSha256 is null ? document : Sha256(packageSha256, error)
        };
    }

    public void Edit(string code, string examCode, int? gradeNumber, string subjectName, int yearStart, int yearEnd,
        string sourceUrl, string documentSha256, string scopeEvidenceUrl)
    {
        var valid = Create(Id, code, examCode, gradeNumber, subjectName, yearStart, yearEnd, sourceUrl, documentSha256, scopeEvidenceUrl, PackageSha256);
        Code = valid.Code; ExamCode = valid.ExamCode; GradeNumber = valid.GradeNumber; SubjectName = valid.SubjectName;
        AcademicYearStart = valid.AcademicYearStart; AcademicYearEnd = valid.AcademicYearEnd; SourceUrl = valid.SourceUrl;
        DocumentSha256 = valid.DocumentSha256; ScopeEvidenceUrl = valid.ScopeEvidenceUrl;
    }

    private static string Sha256(string? value, string error) =>
        value is { Length: 64 } && value.All(Uri.IsHexDigit) ? value.ToLowerInvariant() : throw Rule.Invalid(error, "Belge SHA-256 özeti gereklidir.");
}

/// <summary>A topic heading of an official edition, with the outcome count and lesson periods it is given.</summary>
public sealed class OfficialTopic
{
    private OfficialTopic() { }
    public Guid Id { get; private set; }
    public Guid EditionId { get; private set; }
    public string Code { get; private set; } = string.Empty;
    public string Name { get; private set; } = string.Empty;
    public int OutcomeCount { get; private set; }
    public int? LessonPeriods { get; private set; }

    public static OfficialTopic Create(Guid id, Guid editionId, string code, string name, int outcomeCount, int? lessonPeriods)
    {
        if (editionId == Guid.Empty || outcomeCount is < 1 or > 500 || lessonPeriods is < 1 or > 500)
            throw Rule.Invalid("Curriculum.OfficialTopicInvalid", "Resmî konu bütçesi geçersiz.");
        return new OfficialTopic
        {
            Id = Rule.Id(id), EditionId = editionId, Code = Rule.Text(code, 100, "Curriculum.OfficialTopicInvalid"),
            Name = Rule.Text(name, 300, "Curriculum.OfficialTopicInvalid"), OutcomeCount = outcomeCount, LessonPeriods = lessonPeriods
        };
    }

    public void Edit(string code, string name, int outcomeCount, int? lessonPeriods)
    {
        var valid = Create(Id, EditionId, code, name, outcomeCount, lessonPeriods);
        Code = valid.Code; Name = valid.Name; OutcomeCount = valid.OutcomeCount; LessonPeriods = valid.LessonPeriods;
    }
}

public static class OutcomeSourceKinds
{
    /// <summary>An outcome of an official programme; its page in the document is required.</summary>
    public const string Official = "Official";
    /// <summary>An exam skill outcome written by the team; its evidence link is required.</summary>
    public const string ExamSkill = "ExamSkill";
}

/// <summary>
/// A learning outcome (kazanım). <see cref="ParentOutcomeId"/> is new here: a micro outcome (alt kazanım) under an
/// outcome (decision 07.12.2026: in the model from the first day, filled over time).
/// </summary>
public sealed class CurriculumOutcome
{
    private CurriculumOutcome() { }
    public Guid Id { get; private set; }
    public Guid EditionId { get; private set; }
    public Guid OfficialTopicId { get; private set; }
    public Guid? ParentOutcomeId { get; private set; }
    public string Code { get; private set; } = string.Empty;
    public string Name { get; private set; } = string.Empty;
    public string Notes { get; private set; } = string.Empty;
    public int? SourcePage { get; private set; }
    public string SourceKind { get; private set; } = OutcomeSourceKinds.Official;
    public string? SourceUrl { get; private set; }
    public int DisplayOrder { get; private set; }
    public bool IsArchived { get; private set; }

    public static CurriculumOutcome Create(Guid id, Guid editionId, Guid officialTopicId, Guid? parentOutcomeId, string code, string name,
        string? notes, int? sourcePage, string sourceKind, string? sourceUrl, int displayOrder, bool isArchived)
    {
        const string error = "Curriculum.OutcomeInvalid";
        var outcomeId = Rule.Id(id);
        if (editionId == Guid.Empty || officialTopicId == Guid.Empty || parentOutcomeId == Guid.Empty || parentOutcomeId == outcomeId
            || displayOrder <= 0 || sourcePage <= 0)
            throw Rule.Invalid(error, "Kazanımın programını, konusunu, üst kazanımını ve sırasını kontrol edin.");
        var url = Rule.OptionalHttps(sourceUrl, error);
        var valid = sourceKind switch
        {
            OutcomeSourceKinds.Official => sourcePage.HasValue,
            OutcomeSourceKinds.ExamSkill => url is not null,
            _ => false
        };
        if (!valid) throw Rule.Invalid(error, "Resmî kazanımda sayfa, sınav becerisi kazanımında kaynak bağlantısı gereklidir.");
        var text = (notes ?? string.Empty).Trim();
        if (text.Length > 8000) throw Rule.Invalid(error, "Kazanım notu en çok 8000 karakter olabilir.");
        return new CurriculumOutcome
        {
            Id = outcomeId, EditionId = editionId, OfficialTopicId = officialTopicId, ParentOutcomeId = parentOutcomeId,
            Code = Rule.Text(code, 100, error), Name = Rule.Text(name, 2000, error), Notes = text, SourcePage = sourcePage,
            SourceKind = sourceKind, SourceUrl = url, DisplayOrder = displayOrder, IsArchived = isArchived
        };
    }

    public void Archive() => IsArchived = true;

    public void SetArchived(bool archived) => IsArchived = archived;

    /// <summary>Sets or clears the source link; an exam-skill outcome always keeps one (Koçluk's rule).</summary>
    public void SetSourceUrl(string? url)
    {
        var value = Rule.OptionalHttps(url, "Curriculum.OutcomeInvalid");
        if (value is null && SourceKind == OutcomeSourceKinds.ExamSkill)
            throw Rule.Invalid("Curriculum.OutcomeInvalid", "Sınav becerisi kazanımlarının kaynak adresi boş bırakılamaz.");
        SourceUrl = value;
    }

    /// <summary>The programme and kind stay; a new programme link is a new outcome (same rule as Koçluk).</summary>
    public void Edit(string code, string name, string? notes, int? sourcePage, int displayOrder)
    {
        var valid = Create(Id, EditionId, OfficialTopicId, ParentOutcomeId, code, name, notes, sourcePage, SourceKind, SourceUrl, displayOrder, IsArchived);
        Code = valid.Code; Name = valid.Name; Notes = valid.Notes; SourcePage = valid.SourcePage; DisplayOrder = valid.DisplayOrder;
    }
}

/// <summary>An outside identifier of an outcome (for example the old catalog's key).</summary>
public sealed class OutcomeSource
{
    private OutcomeSource() { }
    public Guid Id { get; private set; }
    public Guid OutcomeId { get; private set; }
    public string Source { get; private set; } = string.Empty;
    public string SourceId { get; private set; } = string.Empty;

    public static OutcomeSource Create(Guid id, Guid outcomeId, string source, string sourceId)
    {
        if (outcomeId == Guid.Empty) throw Rule.Invalid("Curriculum.OutcomeSourceInvalid", "Kazanım gereklidir.");
        return new OutcomeSource
        {
            Id = Rule.Id(id), OutcomeId = outcomeId, Source = Rule.Text(source, 100, "Curriculum.OutcomeSourceInvalid"),
            SourceId = Rule.Text(sourceId, 100, "Curriculum.OutcomeSourceInvalid")
        };
    }
}

/// <summary>A reviewed link between a study topic and an outcome; only approved links are used.</summary>
public sealed class TopicOutcome
{
    private TopicOutcome() { }
    public Guid TopicId { get; private set; }
    public Guid OutcomeId { get; private set; }
    public bool IsApproved { get; private set; }
    public bool IsRejected { get; private set; }
    public string Evidence { get; private set; } = string.Empty;
    public Guid? ReviewedBy { get; private set; }
    public DateTime? ReviewedAt { get; private set; }

    public static TopicOutcome Create(Guid topicId, Guid outcomeId, string evidence) =>
        topicId == Guid.Empty || outcomeId == Guid.Empty
            ? throw Rule.Invalid("Curriculum.TopicOutcomeInvalid", "Konu ve kazanım gereklidir.")
            : new TopicOutcome { TopicId = topicId, OutcomeId = outcomeId, Evidence = Rule.Text(evidence, 2000, "Curriculum.TopicOutcomeInvalid") };

    public void Approve(Guid reviewer, DateTime now) => Review(true, false, reviewer, now);

    /// <summary>
    /// The link no longer counts; the record and its evidence stay. A link is never deleted (decision 07.12.2026): Koçluk's
    /// duration shares point at it, and its read copy could not delete it.
    /// </summary>
    public void Reject(Guid reviewer, DateTime now) => Review(false, true, reviewer, now);

    /// <summary>Back to the review queue (Koçluk's "onayı kaldır").</summary>
    public void Unapprove(Guid reviewer, DateTime now) => Review(false, false, reviewer, now);

    /// <summary>A rejected link made again (an outcome moved back): pending, with the new evidence.</summary>
    public void Reopen(string evidence)
    {
        Evidence = Rule.Text(evidence, 2000, "Curriculum.TopicOutcomeInvalid");
        IsApproved = false;
        IsRejected = false;
        ReviewedBy = null;
        ReviewedAt = null;
    }

    public string Status => IsRejected ? "rejected" : IsApproved ? "approved" : "pending";

    private void Review(bool approved, bool rejected, Guid reviewer, DateTime now)
    {
        if (reviewer == Guid.Empty) throw Rule.Invalid("Curriculum.ReviewerRequired", "İnceleyen kişi gereklidir.");
        IsApproved = approved;
        IsRejected = rejected;
        ReviewedBy = reviewer;
        ReviewedAt = now;
    }
}

/// <summary>Which YKS test a study topic is asked in, per score type (Koçluk's YKS scope).</summary>
public sealed class YksScope
{
    private YksScope() { }
    public Guid TopicId { get; private set; }
    public string ExamCode { get; private set; } = string.Empty;
    public string ScoreType { get; private set; } = string.Empty;
    public string TestCode { get; private set; } = string.Empty;
    public string? ForeignLanguage { get; private set; }
    public string Evidence { get; private set; } = string.Empty;
    public Guid[] ExcludedOutcomeIds { get; private set; } = [];

    public static YksScope Create(Guid topicId, string exam, string scoreType, string testCode, string? foreignLanguage, string evidence,
        IEnumerable<Guid>? excludedOutcomeIds = null)
    {
        var excluded = (excludedOutcomeIds ?? []).Distinct().Order().ToArray();
        if (topicId == Guid.Empty || exam is not ("TYT" or "AYT" or "YDT")
            || scoreType is not ("TYT" or "SAY" or "EA" or "SOZ" or "DIL")
            || exam == "AYT" && scoreType is not ("SAY" or "EA" or "SOZ")
            || exam == "YDT" && (scoreType != "DIL" || foreignLanguage != "English")
            || exam != "YDT" && foreignLanguage is not null
            || testCode is null || !testCode.StartsWith(exam + ".", StringComparison.Ordinal)
            || excluded.Any(id => id == Guid.Empty))
            throw Rule.Invalid("Curriculum.YksScopeInvalid", "Geçerli YKS oturumu, puan türü, test ve dil kapsamı belirtin.");
        return new YksScope
        {
            TopicId = topicId, ExamCode = exam, ScoreType = scoreType, TestCode = Rule.Text(testCode, 40, "Curriculum.YksScopeInvalid"),
            ForeignLanguage = foreignLanguage, Evidence = Rule.Text(evidence, 2000, "Curriculum.YksScopeInvalid"), ExcludedOutcomeIds = excluded
        };
    }

    public void ExcludeOutcomes(IEnumerable<Guid> outcomeIds)
    {
        var ids = outcomeIds.Distinct().Order().ToArray();
        if (ids.Any(id => id == Guid.Empty)) throw Rule.Invalid("Curriculum.YksScopeInvalid", "Geçerli kapsam dışı kazanım kimlikleri belirtin.");
        ExcludedOutcomeIds = ids;
    }
}

/// <summary>Which lessons an official edition covers.</summary>
public sealed class EditionLessonBinding
{
    private EditionLessonBinding() { }
    public Guid EditionId { get; private set; }
    public Guid LessonId { get; private set; }

    public static EditionLessonBinding Create(Guid editionId, Guid lessonId) =>
        editionId == Guid.Empty || lessonId == Guid.Empty
            ? throw Rule.Invalid("Curriculum.BindingInvalid", "Program ve ders gereklidir.")
            : new EditionLessonBinding { EditionId = editionId, LessonId = lessonId };
}

/// <summary>
/// One publication of the tree (ADR-003, decision 5): an ordered list of node changes, parents first, with a sequence
/// number that only grows. Read copies apply change sets in order and ask for the ones they miss.
/// </summary>
public sealed class CurriculumChangeSet
{
    private CurriculumChangeSet() { }
    public long Sequence { get; private set; }
    public DateTime PublishedAt { get; private set; }
    public Guid? PublishedBy { get; private set; }
    public string Summary { get; private set; } = string.Empty;
    /// <summary>The node changes as JSON (schema defined with the import step).</summary>
    public string Payload { get; private set; } = "[]";

    public static CurriculumChangeSet Create(DateTime publishedAt, Guid? publishedBy, string summary, string payload) =>
        string.IsNullOrWhiteSpace(payload)
            ? throw Rule.Invalid("Curriculum.ChangeSetInvalid", "Değişiklik paketi boş olamaz.")
            : new CurriculumChangeSet
            {
                PublishedAt = publishedAt, PublishedBy = publishedBy == Guid.Empty ? null : publishedBy,
                Summary = Rule.Text(summary, 500, "Curriculum.ChangeSetInvalid"), Payload = payload
            };
}
