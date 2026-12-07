using EduPlatform.Shared.Kernel.Exceptions;

namespace Curriculum.Domain;

/// <summary>
/// The target catalog: university programmes (YKS) and secondary schools (LGS), moved from Koçluk with the same ids
/// (ADR-003, B2, 07.12.2026). Students' chosen targets stay in Koçluk and keep these ids.
/// </summary>
public sealed record TargetAdmissionData(string ExternalCode, string Institution, string Name, string ScoreType,
    string? City, string? District, string? InstitutionType, string? Degree, string? Language, string? Scholarship,
    string? EducationType, string? Field, int? Quota, int? Placed, decimal? MinimumScore, decimal? MaximumScore,
    int? Rank, decimal? Percentile);

/// <summary>A target a student can aim at; the fields shared by programmes and schools.</summary>
public abstract class TargetCatalogEntry
{
    public Guid Id { get; protected set; } = Guid.NewGuid();
    public string Source { get; protected set; } = string.Empty;
    public string SourceId { get; protected set; } = string.Empty;
    public string Name { get; protected set; } = string.Empty;
    public string? City { get; protected set; }
    public string? District { get; protected set; }
    public string? ScoreType { get; protected set; }
    public string? InstitutionType { get; protected set; }
    public string? Language { get; protected set; }
    public string? Field { get; protected set; }
    public int? Quota { get; protected set; }
    public int? Placed { get; protected set; }
    public decimal? MinimumScore { get; protected set; }
    public decimal? MaximumScore { get; protected set; }
    public int? Rank { get; protected set; }
    public decimal? Percentile { get; protected set; }
    public string? Scholarship { get; protected set; }
    public string? EducationType { get; protected set; }
    public int? CatalogYear { get; protected set; }
    public int? ScoreYear { get; protected set; }
    public string? PlacementStage { get; protected set; }
    public string? SourceUrl { get; protected set; }
    public DateTimeOffset? UpdatedAt { get; protected set; }
    public bool IsActive { get; protected set; }

    public void SetActive(bool active) => IsActive = active;

    public void UpdateDetails(TargetAdmissionData data, int? catalogYear, int? placementYear,
        string? placementStage, string sourceUrl)
    {
        if (data.Quota < 0 || data.Placed < 0 || data.Rank <= 0 || data.Percentile is < 0 or > 100
            || data.MinimumScore < 0 || data.MaximumScore < 0 || data.MinimumScore > data.MaximumScore
            || (this is TargetSchool && (data.MinimumScore > 500 || data.MaximumScore > 500))
            || catalogYear is < 2026 or > 2100 || placementYear is < 1900 or > 2100
            || !Uri.TryCreate(sourceUrl, UriKind.Absolute, out var uri) || uri.Scheme != "https")
            throw TargetText.Invalid("Hedef kaydının kontenjan, puan, sıralama, yıl ya da kaynak bilgisi geçersiz.");
        City = Optional(data.City); District = Optional(data.District);
        InstitutionType = Optional(data.InstitutionType); Language = Optional(data.Language);
        Field = Optional(data.Field); Scholarship = Optional(data.Scholarship);
        EducationType = Optional(data.EducationType); Quota = data.Quota; Placed = data.Placed;
        MinimumScore = data.MinimumScore; MaximumScore = data.MaximumScore;
        Rank = data.Rank; Percentile = data.Percentile; CatalogYear = catalogYear;
        ScoreYear = placementYear; PlacementStage = placementStage is null ? null : TargetText.Require(placementStage, 40);
        SourceUrl = TargetText.Require(sourceUrl, 2000); UpdatedAt = DateTimeOffset.UtcNow;
    }

    private static string? Optional(string? value) => string.IsNullOrWhiteSpace(value)
        ? null : TargetText.Require(value, 300);
}

public sealed class TargetUniversityProgram : TargetCatalogEntry
{
    public string UniversityName { get; private set; } = string.Empty;
    public string? ProgramCode { get; private set; }
    public string? FacultyName { get; private set; }
    public string? ProgramType { get; private set; }
    private TargetUniversityProgram() { }


    public void UpdateOfficial(string universityName, string name, string programCode, string? facultyName,
        string? programType, string? scoreType)
    {
        var validated = Create(programCode, universityName, name, facultyName, programType, scoreType);
        UniversityName = validated.UniversityName;
        Name = validated.Name;
        ProgramCode = validated.ProgramCode;
        FacultyName = validated.FacultyName;
        ProgramType = validated.ProgramType;
        ScoreType = validated.ScoreType;
    }

    /// <summary>KM7: a program the administrator adds by hand (not from the official MEBİ/YÖK Atlas import).</summary>
    public static TargetUniversityProgram CreateManual(string universityName, string name, string? programCode,
        string? facultyName, string? programType, string scoreType, string? city)
    {
        if (string.IsNullOrWhiteSpace(scoreType)) throw TargetText.Invalid("Puan türü seçin.");
        return new TargetUniversityProgram
        {
            Source = "admin-manual", SourceId = Guid.NewGuid().ToString("N"),
            UniversityName = TargetText.Require(universityName, 300), Name = TargetText.Require(name, 300),
            ProgramCode = string.IsNullOrWhiteSpace(programCode) ? null : TargetText.Require(programCode, 50),
            FacultyName = string.IsNullOrWhiteSpace(facultyName) ? null : TargetText.Require(facultyName, 300),
            ProgramType = NormalizeProgramType(programType), ScoreType = NormalizeScoreType(scoreType),
            City = string.IsNullOrWhiteSpace(city) ? null : TargetText.Require(city, 300), UpdatedAt = DateTimeOffset.UtcNow
        };
    }

    /// <summary>KM7: the fields an administrator may correct; other admission data stays as imported.</summary>
    public void EditAdmin(string name, string? facultyName, decimal? minimumScore, decimal? maximumScore, int? rank,
        int? quota, int? placed, int? year)
    {
        if (minimumScore is < 0 or > 1000 || maximumScore is < 0 or > 1000 || minimumScore > maximumScore || rank <= 0
            || quota < 0 || placed < 0 || year is < 1900 or > 2100)
            throw TargetText.Invalid("Puan, sıralama, kontenjan ve yılı kontrol edin.");
        Name = TargetText.Require(name, 300);
        FacultyName = string.IsNullOrWhiteSpace(facultyName) ? null : TargetText.Require(facultyName, 300);
        MinimumScore = minimumScore; MaximumScore = maximumScore; Rank = rank; Quota = quota; Placed = placed; ScoreYear = year;
        UpdatedAt = DateTimeOffset.UtcNow;
    }

    public static TargetUniversityProgram Create(string programCode, string universityName, string name,
        string? facultyName, string? programType, string? scoreType)
    {
        return new TargetUniversityProgram
        {
            Source = "mebi-yks", SourceId = TargetText.Require(programCode, 50),
            UniversityName = TargetText.Require(universityName, 300), Name = TargetText.Require(name, 300),
            ProgramCode = TargetText.Require(programCode, 50),
            FacultyName = string.IsNullOrWhiteSpace(facultyName) ? null : TargetText.Require(facultyName, 300),
            ProgramType = NormalizeProgramType(programType),
            ScoreType = NormalizeScoreType(scoreType)
        };
    }

    private static string? NormalizeProgramType(string? value) => value?.Trim().ToUpperInvariant() switch
    {
        "ASSOCIATE" or "ÖNLİSANS" or "ÖNLISANS" => "Associate",
        "BACHELOR" or "LİSANS" or "LISANS" => "Bachelor",
        null or "" => null,
        _ => throw TargetText.Invalid("Program türü ön lisans ya da lisans olmalıdır.")
    };

    private static string? NormalizeScoreType(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var normalized = value.Trim().ToUpperInvariant();
        return normalized switch
        {
            "DIL" or "DİL" or "YDT" => "YDT",
            "SOZ" or "SÖZ" => "SOZ",
            "TYT" or "SAY" or "EA" => normalized,
            _ => throw TargetText.Invalid("Program puan türü TYT, SAY, EA, SÖZ ya da DİL olmalıdır.")
        };
    }
}

public sealed class TargetSchool : TargetCatalogEntry
{
    public string? ProvinceId { get; private set; }
    public string? DistrictId { get; private set; }
    private TargetSchool() { }


    public void SetProgramDetails(string? schoolType, string? language, string? field)
    {
        InstitutionType = string.IsNullOrWhiteSpace(schoolType) ? null : TargetText.Require(schoolType, 300);
        Language = string.IsNullOrWhiteSpace(language) ? null : TargetText.Require(language, 300);
        Field = string.IsNullOrWhiteSpace(field) ? null : TargetText.Require(field, 300);
    }

    public void Edit(string name, decimal? minimumScore, int? scoreYear)
    {
        var validated = Create(Source, SourceId, name, City!, District!, minimumScore, scoreYear);
        Name = validated.Name;
        MinimumScore = validated.MinimumScore;
        ScoreYear = validated.ScoreYear;
    }

    // Call only after the shared Identity directory has verified this exact pair.
    public void SetVerifiedLocation(string provinceId, string districtId)
    {
        var province = TargetText.Require(provinceId, 20);
        var district = TargetText.Require(districtId, 20);
        ProvinceId = province;
        DistrictId = district;
    }

    public static TargetSchool Create(string source, string sourceId, string name, string city,
        string district, decimal? minimumScore, int? scoreYear = null)
    {
        if (minimumScore is < 0 or > 500) throw TargetText.Invalid("Hedef kaydı geçersiz.");
        return new TargetSchool
        {
            ScoreType = "LGS", Source = TargetText.Require(source, 100), SourceId = TargetText.Require(sourceId, 100),
            Name = TargetText.Require(name, 300), City = TargetText.Require(city, 100),
            District = TargetText.Require(district, 100), MinimumScore = minimumScore, ScoreYear = scoreYear
        };
    }
}

internal static class TargetText
{
    internal static BusinessRuleException Invalid(string message) => Rule.Invalid("Targets.Invalid", message);

    internal static string Require(string? value, int maxLength) => Rule.Text(value, maxLength, "Targets.Invalid");
}

/// <summary>
/// One administrator change to the targets module (ADR-003 B2): what was done to which record, by whom, why, and the
/// record's fingerprint before and after. Score models also keep their versions (<see cref="ScoreModelVersion"/>).
/// </summary>
public sealed class TargetAuditEntry
{
    public Guid Id { get; private set; }
    public DateTime At { get; private set; }
    public Guid By { get; private set; }
    public string Action { get; private set; } = string.Empty;
    public string Kind { get; private set; } = string.Empty;
    public string EntityId { get; private set; } = string.Empty;
    public string Label { get; private set; } = string.Empty;
    public string Reason { get; private set; } = string.Empty;
    public string? Before { get; private set; }
    public string? After { get; private set; }

    private TargetAuditEntry() { }

    public static TargetAuditEntry Create(DateTime at, Guid by, string action, string kind, string entityId, string label, string reason,
        string? before, string? after)
    {
        if (at.Kind != DateTimeKind.Utc || by == Guid.Empty || kind is not ("Program" or "School" or "ScoreModel"))
            throw TargetText.Invalid("Hedef işlem kaydı geçersiz.");
        var text = label.Trim();
        return new()
        {
            Id = Guid.NewGuid(), At = at, By = by, Action = TargetText.Require(action, 40), Kind = kind, EntityId = TargetText.Require(entityId, 100),
            Label = text.Length <= 300 ? text : text[..300], Reason = TargetText.Require(reason, 500), Before = before, After = after
        };
    }
}
