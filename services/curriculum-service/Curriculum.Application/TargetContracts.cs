namespace Curriculum.Application;

// Targets and placement (ADR-003 B2, 07.12.2026): the target catalog, exam formats, score types and yearly score models
// live in the curriculum service; Koçluk keeps the student's chosen target (by id) and practice results, and asks for scores.

public sealed record ExamFormatSectionResponse(string Code, string Name, int QuestionCount);

public sealed record ExamFormatResponse(string Code, string Name, int WrongAnswerDivisor, IReadOnlyList<ExamFormatSectionResponse> Sections);

public sealed record ScoreTypeResponse(string Code, string Name, string Group, IReadOnlyList<string> Exams, decimal MinScore, decimal MaxScore,
    bool UsesDiplomaGrade, bool RanksRequired);

public sealed record TargetProgramResponse(Guid Id, string Source, string? ProgramCode, string UniversityName, string Name, string? FacultyName,
    string? ProgramType, string? ScoreType, string? City, string? District, string? InstitutionType, string? Language, string? Scholarship,
    string? EducationType, int? Quota, int? Placed, decimal? MinimumScore, decimal? MaximumScore, int? Rank, decimal? Percentile,
    int? CatalogYear, int? ScoreYear, string? PlacementStage, string? SourceUrl, bool IsActive, bool OpenToEveryone);

public sealed record TargetSchoolResponse(Guid Id, string Source, string SourceId, string Name, string City, string District, string? ProvinceId,
    string? DistrictId, string? InstitutionType, string? Language, string? Field, int? Quota, decimal? MinimumScore, decimal? Percentile,
    int? ScoreYear, bool IsActive, int? Rank = null, int? CatalogYear = null, string? PlacementStage = null);

/// <param name="OpenToEveryone">True leaves out places reserved for citizens of one country ("(KKTC Uyruklu)").</param>
/// <param name="Sort">name (default), score-desc, score-asc or percentile.</param>
public sealed record TargetProgramQuery(string? Search = null, string? ScoreType = null, string? City = null, string? District = null,
    string? University = null, string? ProgramType = null, string? InstitutionType = null, string? Language = null, decimal? MinScore = null,
    decimal? MaxScore = null, decimal? MaxPercentile = null, bool? Active = null, bool OpenToEveryone = true, string? Sort = null, int Page = 1,
    int PageSize = 50, int? ScoreYear = null);

public sealed record TargetSchoolQuery(string? Search = null, string? City = null, string? District = null, string? ProvinceId = null,
    string? DistrictId = null, bool? Active = null, int Page = 1, int PageSize = 50);

public sealed record TargetPage<T>(IReadOnlyList<T> Items, int Total, int Page, int PageSize);

public sealed record TargetResolveRequest(IReadOnlyList<Guid> Ids);

public sealed record TargetResolveResponse(IReadOnlyList<TargetProgramResponse> Programs, IReadOnlyList<TargetSchoolResponse> Schools);

public sealed record ScoreModelCoefficientResponse(string Exam, string Section, decimal Coefficient);

public sealed record ScoreModelRankResponse(decimal Score, int Rank, decimal? Percentile);

public sealed record ScoreModelResponse(Guid Id, int Year, string ScoreType, string Name, decimal BaseScore, decimal DiplomaWeight,
    decimal UncertaintyShare, decimal? UncertaintyCap, IReadOnlyList<ScoreModelCoefficientResponse> Coefficients,
    IReadOnlyList<ScoreModelRankResponse> Ranks, DateTime ImportedAt);

public sealed record ScoreSectionNet(string Code, decimal Net);

public sealed record ScoreSittingRequest(string ExamCode, IReadOnlyList<ScoreSectionNet> Sections);

/// <summary>Year null: the latest model of the score type.</summary>
public sealed record ScoreRequest(string ScoreType, IReadOnlyList<ScoreSittingRequest> Sittings, decimal? DiplomaGrade = null, int? Year = null);

public sealed record ScoreRawValue(string Code, string Name, decimal RawScore);

public sealed record ScoreCondition(IReadOnlyList<ScoreRawValue> AnyOf);

public sealed record ScoreResponse(string ScoreType, string Name, string Group, int Year, bool Computed, decimal? Score, decimal? Low, decimal? High,
    int? Rank, int? RankHigh, int? RankLow, decimal? Percentile, decimal? Margin, decimal ScaleMin, decimal ScaleMax, bool UsedDiplomaGrade,
    decimal MinimumRawScore, IReadOnlyList<ScoreCondition> FailedConditions, int Sittings);

/// <summary>The student-facing target search, moved from Koçluk with its rules (ADR-003 B3.0). ExamCode YKS: programmes; LGS: schools.</summary>
public sealed record TargetAdmissionFilter(string ExamCode = "YKS", int Year = 2026,
    string? ProgramType = null, string? University = null, string? Faculty = null, string? ProgramName = null,
    string? ScoreType = null, string? Search = null, string? City = null, string? District = null,
    string? InstitutionType = null, decimal? MinimumScore = null, decimal? MaximumScore = null,
    decimal? MaximumPercentile = null, int PageNumber = 1, int PageSize = 20, string Sort = "name",
    string? Language = null, string? Field = null);

public sealed class TargetAdmissionView
{
    public Guid Id { get; init; }
    public Guid TargetId { get; init; }
    public string Name { get; init; } = "";
    public string Institution { get; init; } = "";
    public string ExternalCode { get; init; } = "";
    public string ScoreType { get; init; } = "";
    public string? City { get; init; }
    public string? District { get; init; }
    public string? InstitutionType { get; init; }
    public string? Degree { get; init; }
    public string? Language { get; init; }
    public string? Scholarship { get; init; }
    public string? EducationType { get; init; }
    public string? Field { get; init; }
    public int? Quota { get; init; }
    public int? Placed { get; init; }
    public decimal? MinimumScore { get; init; }
    public decimal? MaximumScore { get; init; }
    public int? Rank { get; init; }
    public decimal? Percentile { get; init; }
    public int? Year { get; init; }
    public string? Stage { get; init; }
    public string SourceUrl { get; init; } = "";
}

public interface ITargetReader
{
    /// <summary>The target search students and coaches use: active targets of the year, Turkish case- and mark-insensitive.</summary>
    Task<TargetPage<TargetAdmissionView>> AdmissionsAsync(TargetAdmissionFilter filter, CancellationToken cancellationToken);
    /// <summary>The values each filter can still take with the other filters applied.</summary>
    Task<Dictionary<string, string[]>> AdmissionFacetsAsync(TargetAdmissionFilter filter, CancellationToken cancellationToken);
    IReadOnlyList<ExamFormatResponse> ExamFormats();
    IReadOnlyList<ScoreTypeResponse> ScoreTypes();
    Task<TargetPage<TargetProgramResponse>> ProgramsAsync(TargetProgramQuery query, CancellationToken cancellationToken);
    Task<TargetPage<TargetSchoolResponse>> SchoolsAsync(TargetSchoolQuery query, CancellationToken cancellationToken);
    /// <summary>Programmes and schools by id, inactive ones included (a student's old target still reads).</summary>
    Task<TargetResolveResponse> ResolveAsync(TargetResolveRequest request, CancellationToken cancellationToken);
    /// <summary>The current models; with a year, that year's only.</summary>
    Task<IReadOnlyList<ScoreModelResponse>> ScoreModelsAsync(int? year, CancellationToken cancellationToken);
    /// <summary>Null when there is no model for the score type (and year).</summary>
    Task<ScoreResponse?> ScoreAsync(ScoreRequest request, CancellationToken cancellationToken);
}

// ---------------------------------------------------------------- Koçluk's wizard lists (ADR-003 B3.2b)

/// <summary>Value is the catalog's own spelling (sent back as the filter); Label is the same name for display.</summary>
public sealed record TargetListOption(string Value, int Count)
{
    public string Label { get; init; } = Value;
}

public sealed record TargetSchoolListItem(Guid Id, string Name, string? District, decimal? MinimumScore, int? ScoreYear)
{
    /// <summary>The school is in the student's own district (those come first).</summary>
    public bool InHomeDistrict { get; init; }
    /// <summary>The catalog's school type (Anadolu Lisesi, Fen Lisesi, …).</summary>
    public string? Type { get; init; }
}

/// <summary>A programme name (without its parenthesised variants) and the score type it admits with.</summary>
public sealed record TargetProgramField(string Name, string ScoreType);

public sealed record TargetProgramListItem(Guid Id, string Name, string University, string? Faculty, string? ScoreType, string? ProgramType,
    decimal? MinimumScore, int? Rank, int? ScoreYear, string? EducationType, string? Scholarship, string? Language);

/// <summary>
/// The filtered target lists of the first-login wizard (moved from Koçluk with their rules). City: a catalog value or a place
/// name ("Adıyaman"); both match the catalog's spelling. Never the whole catalog.
/// </summary>
public interface ITargetLists
{
    Task<IReadOnlyList<TargetListOption>> SchoolCitiesAsync(CancellationToken cancellationToken);
    Task<IReadOnlyList<TargetListOption>> SchoolTypesAsync(string? city, CancellationToken cancellationToken);
    /// <summary>Without a type: the student's own school (one entry per school); with a type: LGS targets (one row per programme).</summary>
    Task<TargetPage<TargetSchoolListItem>> SchoolsAsync(string? city, string? type, string? search, int page, CancellationToken cancellationToken,
        string? district = null);
    /// <summary>The school's only type, or null when its rows differ (the type saved with the student's own school).</summary>
    Task<string?> OwnSchoolTypeAsync(Guid schoolId, CancellationToken cancellationToken);
    Task<IReadOnlyList<TargetListOption>> ProgramCitiesAsync(string? programType, string? scoreType, CancellationToken cancellationToken);
    Task<IReadOnlyList<TargetListOption>> UniversitiesAsync(string? programType, string? scoreType, string? city, string? search,
        CancellationToken cancellationToken);
    Task<TargetPage<TargetProgramListItem>> ProgramsAsync(string? programType, string? scoreType, string? city, string? university, string? search,
        int page, CancellationToken cancellationToken);
    Task<IReadOnlyList<TargetProgramField>> ProgramFieldsAsync(string? search, CancellationToken cancellationToken);
}
