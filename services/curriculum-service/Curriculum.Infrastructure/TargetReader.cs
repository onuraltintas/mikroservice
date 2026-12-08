using Curriculum.Application;
using Curriculum.Domain;
using Microsoft.EntityFrameworkCore;

namespace Curriculum.Infrastructure;

/// <summary>Reads the targets and placement module (ADR-003 B2): the catalog, exam formats, score types, models and scores.</summary>
public sealed class TargetReader(CurriculumDbContext db) : ITargetReader
{
    private const int MaxPageSize = 200;
    private const string NationalityMarker = "UYRUKLU";

    public IReadOnlyList<ExamFormatResponse> ExamFormats() =>
        Domain.ExamFormats.All.Select(format => new ExamFormatResponse(format.Code, format.Name, format.WrongAnswerDivisor,
            format.Sections.Select(section => new ExamFormatSectionResponse(section.Code, section.Name, section.QuestionCount)).ToArray())).ToArray();

    public IReadOnlyList<ScoreTypeResponse> ScoreTypes() =>
        ScoreModelRules.Types.Select(type => new ScoreTypeResponse(type.Code, type.Name, type.Group, type.Exams, type.MinScore, type.MaxScore,
            type.UsesDiplomaGrade, type.RanksRequired)).ToArray();

    public async Task<TargetPage<TargetProgramResponse>> ProgramsAsync(TargetProgramQuery q, CancellationToken cancellationToken)
    {
        var (page, size) = Paging(q.Page, q.PageSize);
        var query = db.TargetPrograms.AsNoTracking().AsQueryable();
        if (q.Active is { } active) query = query.Where(x => x.IsActive == active);
        if (q.OpenToEveryone) query = query.Where(x => !x.Name.ToUpper().Contains(NationalityMarker));
        if (Like(q.Search) is { } search)
            query = query.Where(x => EF.Functions.ILike(x.Name, search) || EF.Functions.ILike(x.UniversityName, search)
                || (x.ProgramCode != null && EF.Functions.ILike(x.ProgramCode, search)));
        if (Like(q.University) is { } university) query = query.Where(x => EF.Functions.ILike(x.UniversityName, university));
        if (Text(q.ScoreType) is { } scoreType)
        {
            var code = scoreType.ToUpperInvariant() is "DIL" or "DİL" ? "YDT" : scoreType.ToUpperInvariant().Replace("SÖZ", "SOZ");
            query = query.Where(x => x.ScoreType == code);
        }
        if (Text(q.City) is { } city) query = query.Where(x => x.City == city);
        if (Text(q.District) is { } district) query = query.Where(x => x.District == district);
        if (Text(q.ProgramType) is { } programType) query = query.Where(x => x.ProgramType == programType);
        if (Text(q.InstitutionType) is { } institutionType) query = query.Where(x => x.InstitutionType == institutionType);
        if (Text(q.Language) is { } language) query = query.Where(x => x.Language == language);
        if (q.MinScore is { } min) query = query.Where(x => x.MinimumScore >= min);
        if (q.MaxScore is { } max) query = query.Where(x => x.MinimumScore <= max);
        if (q.MaxPercentile is { } percentile) query = query.Where(x => x.Percentile <= percentile);
        var total = await query.CountAsync(cancellationToken);
        query = q.Sort switch
        {
            "score-desc" => query.OrderByDescending(x => x.MinimumScore.HasValue).ThenByDescending(x => x.MinimumScore).ThenBy(x => x.Id),
            "score-asc" => query.OrderByDescending(x => x.MinimumScore.HasValue).ThenBy(x => x.MinimumScore).ThenBy(x => x.Id),
            "percentile" => query.OrderByDescending(x => x.Percentile.HasValue).ThenBy(x => x.Percentile).ThenBy(x => x.Id),
            _ => query.OrderBy(x => x.UniversityName).ThenBy(x => x.Name).ThenBy(x => x.Id)
        };
        var rows = await query.Skip((page - 1) * size).Take(size).ToListAsync(cancellationToken);
        return new(rows.Select(Program).ToArray(), total, page, size);
    }

    public async Task<TargetPage<TargetSchoolResponse>> SchoolsAsync(TargetSchoolQuery q, CancellationToken cancellationToken)
    {
        var (page, size) = Paging(q.Page, q.PageSize);
        var query = db.TargetSchools.AsNoTracking().AsQueryable();
        if (q.Active is { } active) query = query.Where(x => x.IsActive == active);
        if (Like(q.Search) is { } search) query = query.Where(x => EF.Functions.ILike(x.Name, search));
        if (Text(q.City) is { } city) query = query.Where(x => x.City == city);
        if (Text(q.District) is { } district) query = query.Where(x => x.District == district);
        if (Text(q.ProvinceId) is { } provinceId) query = query.Where(x => x.ProvinceId == provinceId);
        if (Text(q.DistrictId) is { } districtId) query = query.Where(x => x.DistrictId == districtId);
        var total = await query.CountAsync(cancellationToken);
        var rows = await query.OrderBy(x => x.City).ThenBy(x => x.District).ThenBy(x => x.Name).ThenBy(x => x.Id)
            .Skip((page - 1) * size).Take(size).ToListAsync(cancellationToken);
        return new(rows.Select(School).ToArray(), total, page, size);
    }

    public async Task<TargetResolveResponse> ResolveAsync(TargetResolveRequest request, CancellationToken cancellationToken)
    {
        var ids = (request.Ids ?? []).Distinct().ToArray();
        if (ids.Length > 500) throw Rule("En fazla 500 hedef birlikte çözülebilir.");
        var programs = await db.TargetPrograms.AsNoTracking().Where(x => ids.Contains(x.Id)).ToListAsync(cancellationToken);
        var schools = await db.TargetSchools.AsNoTracking().Where(x => ids.Contains(x.Id)).ToListAsync(cancellationToken);
        return new(programs.OrderBy(x => x.Id).Select(Program).ToArray(), schools.OrderBy(x => x.Id).Select(School).ToArray());
    }

    public async Task<IReadOnlyList<ScoreModelResponse>> ScoreModelsAsync(int? year, CancellationToken cancellationToken)
    {
        var models = await db.ScoreModels.AsNoTracking().Where(x => year == null || x.Year == year)
            .OrderByDescending(x => x.Year).ThenBy(x => x.ScoreType).ToListAsync(cancellationToken);
        return models.Select(Model).ToArray();
    }

    public async Task<ScoreResponse?> ScoreAsync(ScoreRequest request, CancellationToken cancellationToken)
    {
        var scoreType = ScoreModelRules.Normalize(request.ScoreType) ?? throw Rule("Bilinmeyen puan türü.");
        if (request.Sittings is null || request.Sittings.Count is 0 or > 50 || request.Sittings.Any(x => x?.Sections is null || x.Sections.Count > 20))
            throw Rule("1–50 deneme oturumu girin.");
        var model = await db.ScoreModels.AsNoTracking().Where(x => x.ScoreType == scoreType && (request.Year == null || x.Year == request.Year))
            .OrderByDescending(x => x.Year).FirstOrDefaultAsync(cancellationToken);
        if (model is null) return null;
        var sittings = request.Sittings.Select(x =>
        {
            if (x.Sections.Select(s => s.Code).Distinct().Count() != x.Sections.Count) throw Rule("Bir oturumda her bölüm bir kez girilmelidir.");
            return new ScoreSitting((x.ExamCode ?? "").Trim().ToUpperInvariant(), x.Sections.ToDictionary(s => s.Code, s => s.Net, StringComparer.Ordinal));
        }).ToArray();
        var result = ScoreCalculator.Calculate(model, sittings, request.DiplomaGrade);
        return new ScoreResponse(result.ScoreType, result.Name, result.Group, result.Year, result.Computed, result.Score, result.Low, result.High,
            result.Rank, result.RankHigh, result.RankLow, result.Percentile, result.Margin, result.ScaleMin, result.ScaleMax, result.UsedDiplomaGrade,
            result.MinimumRawScore,
            result.FailedConditions.Select(c => new ScoreCondition(c.AnyOf.Select(v => new ScoreRawValue(v.Code, v.Name, v.RawScore)).ToArray())).ToArray(),
            result.Sittings);
    }

    internal static TargetProgramResponse Program(TargetUniversityProgram x) => new(x.Id, x.Source, x.ProgramCode, x.UniversityName, x.Name,
        x.FacultyName, x.ProgramType, x.ScoreType, x.City, x.District, x.InstitutionType, x.Language, x.Scholarship, x.EducationType, x.Quota,
        x.Placed, x.MinimumScore, x.MaximumScore, x.Rank, x.Percentile, x.CatalogYear, x.ScoreYear, x.PlacementStage, x.SourceUrl, x.IsActive,
        !x.Name.ToUpperInvariant().Contains(NationalityMarker));

    internal static TargetSchoolResponse School(TargetSchool x) => new(x.Id, x.Source, x.SourceId, x.Name, x.City ?? "", x.District ?? "",
        x.ProvinceId, x.DistrictId, x.InstitutionType, x.Language, x.Field, x.Quota, x.MinimumScore, x.Percentile, x.ScoreYear, x.IsActive);

    internal static ScoreModelResponse Model(ScoreModel x) => new(x.Id, x.Year, x.ScoreType, ScoreModelRules.Get(x.ScoreType).Name, x.BaseScore,
        x.DiplomaWeight, x.UncertaintyShare, x.UncertaintyCap,
        x.Coefficients().Select(c => new ScoreModelCoefficientResponse(c.Exam, c.Section, c.Coefficient)).ToArray(),
        x.Ranks().Select(r => new ScoreModelRankResponse(r.Score, r.Rank, r.Percentile)).ToArray(), x.ImportedAt);

    private static (int Page, int Size) Paging(int page, int size) => (Math.Max(1, page), Math.Clamp(size, 1, MaxPageSize));

    private static string? Text(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static string? Like(string? value) => Text(value) is { } text
        ? "%" + text.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_") + "%"
        : null;

    private static EduPlatform.Shared.Kernel.Exceptions.BusinessRuleException Rule(string message) => new("Targets.Invalid", message);
}
