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
    int? ScoreYear, bool IsActive);

/// <param name="OpenToEveryone">True leaves out places reserved for citizens of one country ("(KKTC Uyruklu)").</param>
/// <param name="Sort">name (default), score-desc, score-asc or percentile.</param>
public sealed record TargetProgramQuery(string? Search = null, string? ScoreType = null, string? City = null, string? District = null,
    string? University = null, string? ProgramType = null, string? InstitutionType = null, string? Language = null, decimal? MinScore = null,
    decimal? MaxScore = null, decimal? MaxPercentile = null, bool? Active = true, bool OpenToEveryone = true, string? Sort = null, int Page = 1,
    int PageSize = 50);

public sealed record TargetSchoolQuery(string? Search = null, string? City = null, string? District = null, string? ProvinceId = null,
    string? DistrictId = null, bool? Active = true, int Page = 1, int PageSize = 50);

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

public interface ITargetReader
{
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
