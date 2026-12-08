using Curriculum.Application;
using Curriculum.Domain;
using EduPlatform.Shared.Kernel.Exceptions;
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

    // ---------------------------------------------------------------- the student-facing search (moved from Koçluk, B3.0)

    public static void Validate(TargetAdmissionFilter f)
    {
        if (f.ExamCode is not ("LGS" or "YKS") || f.Year < 2026 || f.Year > 2100
            || f.PageNumber is < 1 or > 10000 || f.PageSize is < 1 or > 50
            || f.MinimumScore < 0 || f.MaximumScore < 0 || f.MinimumScore > f.MaximumScore
            || f.MaximumPercentile is < 0 or > 100
            || f.Sort is not ("name" or "score-desc" or "percentile"))
            throw new BusinessRuleException("Targets.Invalid", "Hedef arama süzgeçlerini kontrol edin.");

        foreach (var value in new[] { f.ProgramType, f.University, f.Faculty, f.ProgramName, f.ScoreType,
                     f.Search, f.City, f.District, f.InstitutionType, f.Language, f.Field })
            if (value?.Length > 300) throw new BusinessRuleException("Targets.Invalid", "Arama değeri en fazla 300 karakter olabilir.");

        if (f.ExamCode == "YKS")
        {
            if (f.ProgramType is not (null or "Associate" or "Bachelor")
                || (f.ScoreType is not null && NormalizeScoreType(f.ScoreType) is not ("TYT" or "SAY" or "EA" or "SOZ" or "YDT"))
                || f.Search is not null || f.City is not null || f.District is not null || f.InstitutionType is not null
                || f.MinimumScore.HasValue || f.MaximumScore.HasValue || f.MaximumPercentile.HasValue
                || f.Sort == "percentile" || f.Language is not null || f.Field is not null)
                throw new BusinessRuleException("Targets.Invalid", "Üniversite programı süzgeçlerini kontrol edin.");
        }
        else if (f.ProgramType is not null || f.University is not null || f.Faculty is not null || f.ProgramName is not null
                 || f.ScoreType is not (null or "LGS"))
            throw new BusinessRuleException("Targets.Invalid", "Okul süzgeçlerini kontrol edin.");
    }

    private IQueryable<TargetAdmissionView> Base(TargetAdmissionFilter f)
    {
        if (f.ExamCode == "YKS")
            // E2 (#17): nationality-restricted quotas ("(KKTC Uyruklu)") are not offered.
            return from p in db.TargetPrograms.AsNoTracking().Where(x => !x.Name.ToUpper().Contains(NationalityMarker))
                   where p.IsActive && (p.CatalogYear == null || p.CatalogYear == f.Year)
                   select new TargetAdmissionView
                   {
                       Id = p.Id, TargetId = p.Id, Name = p.Name, Institution = p.UniversityName,
                       ExternalCode = p.ProgramCode ?? p.SourceId, ScoreType = p.ScoreType ?? "",
                       Degree = p.ProgramType, Field = p.FacultyName,
                       City = p.City, District = p.District, InstitutionType = p.InstitutionType,
                       Language = p.Language, Scholarship = p.Scholarship, EducationType = p.EducationType,
                       Quota = p.Quota, Placed = p.Placed, MinimumScore = p.MinimumScore,
                       MaximumScore = p.MaximumScore, Rank = p.Rank, Percentile = p.Percentile,
                       Year = p.ScoreYear, Stage = p.PlacementStage, SourceUrl = p.SourceUrl ?? ""
                   };

        return from s in db.TargetSchools.AsNoTracking()
               where s.IsActive
               select new TargetAdmissionView
               {
                   Id = s.Id, TargetId = s.Id, Name = s.Name, Institution = s.Name,
                   ExternalCode = s.SourceId, ScoreType = "LGS", City = s.City, District = s.District,
                   InstitutionType = s.InstitutionType, Language = s.Language, Field = s.Field,
                   Quota = s.Quota, Placed = s.Placed, MinimumScore = s.MinimumScore, MaximumScore = s.MaximumScore,
                   Rank = s.Rank, Percentile = s.Percentile, Year = s.ScoreYear, Stage = s.PlacementStage,
                   SourceUrl = s.SourceUrl ?? "https://ogmmateryal.eba.gov.tr/mebi/lgs-hazirlik/hedef-belirle"
               };
    }

    private static IQueryable<TargetAdmissionView> Apply(TargetAdmissionFilter f,
        IQueryable<TargetAdmissionView> query, string? exceptFacet = null)
    {
        if (f.ExamCode == "YKS")
        {
            if (exceptFacet != "programType" && f.ProgramType is not null) query = query.Where(x => x.Degree == f.ProgramType);
            // E7 (#30): Turkish case-insensitive, whatever the collation ("Ankara Üniversitesi" finds "ANKARA ÜNİVERSİTESİ").
            if (exceptFacet != "university") query = query.WhereContains(f.University, x => x.Institution);
            if (exceptFacet != "faculty") query = query.WhereContains(f.Faculty, x => x.Field);
            if (exceptFacet != "programName") query = query.WhereContains(f.ProgramName, x => x.Name);
            if (exceptFacet != "scoreType" && f.ScoreType is not null)
            {
                var scoreType = NormalizeScoreType(f.ScoreType);
                query = query.Where(x => x.ScoreType == scoreType);
            }
            return query;
        }

        query = query.WhereContains(f.Search, x => x.Name, x => x.ExternalCode);
        if (exceptFacet != "city" && f.City is not null) query = query.Where(x => x.City == f.City);
        if (exceptFacet != "district" && f.District is not null) query = query.Where(x => x.District == f.District);
        if (exceptFacet != "institutionType" && f.InstitutionType is not null) query = query.Where(x => x.InstitutionType == f.InstitutionType);
        if (exceptFacet != "language" && f.Language is not null) query = query.Where(x => x.Language == f.Language);
        if (exceptFacet != "field" && f.Field is not null) query = query.Where(x => x.Field == f.Field);
        if (f.MinimumScore.HasValue) query = query.Where(x => x.MinimumScore >= f.MinimumScore);
        if (f.MaximumScore.HasValue) query = query.Where(x => x.MinimumScore <= f.MaximumScore);
        if (f.MaximumPercentile.HasValue) query = query.Where(x => x.Percentile <= f.MaximumPercentile);
        return query;
    }

    public async Task<TargetPage<TargetAdmissionView>> AdmissionsAsync(TargetAdmissionFilter f, CancellationToken ct)
    {
        Validate(f);
        var query = Apply(f, Base(f));
        var count = await query.CountAsync(ct);
        IOrderedQueryable<TargetAdmissionView> ordered = f.Sort switch
        {
            "score-desc" => query.OrderByDescending(x => x.MinimumScore.HasValue).ThenByDescending(x => x.MinimumScore),
            "percentile" => query.OrderByDescending(x => x.Percentile.HasValue).ThenBy(x => x.Percentile),
            _ => f.ExamCode == "YKS" ? query.OrderBy(x => x.Institution).ThenBy(x => x.Name)
                : query.OrderBy(x => x.Institution).ThenBy(x => x.Name)
        };
        var items = await ordered.ThenBy(x => x.Id).Skip((f.PageNumber - 1) * f.PageSize)
            .Take(f.PageSize).ToListAsync(ct);
        return new(items, count, f.PageNumber, f.PageSize);
    }

    public async Task<Dictionary<string, string[]>> AdmissionFacetsAsync(TargetAdmissionFilter f, CancellationToken ct)
    {
        Validate(f);
        var baseQuery = Base(f);
        if (f.ExamCode == "YKS")
        {
            var programTypes = await Apply(f, baseQuery, "programType").Select(x => x.Degree).Where(x => x != null).Select(x => x!).Distinct().Order().ToArrayAsync(ct);
            var scoreTypes = await Apply(f, baseQuery, "scoreType").Select(x => x.ScoreType).Distinct().Order().ToArrayAsync(ct);
            return new()
            {
                ["programType"] = programTypes, ["scoreType"] = scoreTypes
            };
        }

        return new()
        {
            ["city"] = await Apply(f, baseQuery, "city").Select(x => x.City).Where(x => x != null).Select(x => x!).Distinct().Order().ToArrayAsync(ct),
            ["district"] = await Apply(f, baseQuery, "district").Select(x => x.District).Where(x => x != null).Select(x => x!).Distinct().Order().ToArrayAsync(ct),
            ["institutionType"] = await Apply(f, baseQuery, "institutionType").Select(x => x.InstitutionType).Where(x => x != null).Select(x => x!).Distinct().Order().ToArrayAsync(ct),
            ["language"] = await Apply(f, baseQuery, "language").Select(x => x.Language).Where(x => x != null).Select(x => x!).Distinct().Order().ToArrayAsync(ct),
            ["field"] = await Apply(f, baseQuery, "field").Select(x => x.Field).Where(x => x != null).Select(x => x!).Distinct().Order().ToArrayAsync(ct)
        };
    }

    private static string NormalizeScoreType(string value) => value.Trim().ToUpperInvariant() switch
    {
        "DIL" or "DİL" or "YDT" => "YDT",
        "SOZ" or "SÖZ" => "SOZ",
        var other => other
    };

    // ---------------------------------------------------------------- catalog lists

    public async Task<TargetPage<TargetProgramResponse>> ProgramsAsync(TargetProgramQuery q, CancellationToken cancellationToken)
    {
        var (page, size) = Paging(q.Page, q.PageSize);
        var query = db.TargetPrograms.AsNoTracking().AsQueryable();
        if (q.Active is { } active) query = query.Where(x => x.IsActive == active);
        if (q.OpenToEveryone) query = query.Where(x => !x.Name.ToUpper().Contains(NationalityMarker));
        // Turkish case- and mark-insensitive, as Koçluk searched ("ankara universitesi" finds "ANKARA ÜNİVERSİTESİ").
        query = query.WhereEveryWord(Text(q.Search), x => x.Name, x => x.UniversityName, x => x.ProgramCode);
        query = query.WhereContains(Text(q.University), x => x.UniversityName);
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
        if (q.ScoreYear is { } year) query = query.Where(x => x.ScoreYear == year);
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
        query = query.WhereEveryWord(Text(q.Search), x => x.Name, x => x.District);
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
        x.ProvinceId, x.DistrictId, x.InstitutionType, x.Language, x.Field, x.Quota, x.MinimumScore, x.Percentile, x.ScoreYear, x.IsActive, x.Rank,
        x.CatalogYear, x.PlacementStage);

    internal static ScoreModelResponse Model(ScoreModel x) => new(x.Id, x.Year, x.ScoreType, ScoreModelRules.Get(x.ScoreType).Name, x.BaseScore,
        x.DiplomaWeight, x.UncertaintyShare, x.UncertaintyCap,
        x.Coefficients().Select(c => new ScoreModelCoefficientResponse(c.Exam, c.Section, c.Coefficient)).ToArray(),
        x.Ranks().Select(r => new ScoreModelRankResponse(r.Score, r.Rank, r.Percentile)).ToArray(), x.ImportedAt);

    private static (int Page, int Size) Paging(int page, int size) => (Math.Max(1, page), Math.Clamp(size, 1, MaxPageSize));

    private static string? Text(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static EduPlatform.Shared.Kernel.Exceptions.BusinessRuleException Rule(string message) => new("Targets.Invalid", message);
}
