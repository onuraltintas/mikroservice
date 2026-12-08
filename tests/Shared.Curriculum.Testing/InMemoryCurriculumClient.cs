using System.Globalization;
using System.Text;
using Curriculum.Domain;
using EduPlatform.Shared.Curriculum;
using CurriculumExam = EduPlatform.Shared.Curriculum.CurriculumExam;
using CurriculumExamSession = EduPlatform.Shared.Curriculum.CurriculumExamSession;
using CurriculumLesson = EduPlatform.Shared.Curriculum.CurriculumLesson;

namespace Shared.Curriculum.Testing;

/// <summary>
/// The curriculum service in memory, for the tests of services that read the curriculum through <see cref="ICurriculumClient"/>
/// (ADR-003 B3.1). Tests put what the curriculum holds into the public lists; reads answer from them the way the curriculum
/// service does. Scores are computed with the curriculum service's own <see cref="ScoreCalculator"/>, so a test of a
/// consumer checks the real formula. <see cref="Calls"/> counts reads, for tests about caching or call counts.
/// </summary>
public sealed class InMemoryCurriculumClient : ICurriculumClient
{
    public List<CurriculumExam> Exams { get; } = [];
    public List<CurriculumLesson> Lessons { get; } = [];
    public List<CurriculumExamSession> ExamSessions { get; } = [];
    public Dictionary<Guid, CurriculumLessonBundle> Bundles { get; } = [];
    public List<CurriculumNode> Nodes { get; } = [];
    public List<CurriculumTargetProgram> Programs { get; } = [];
    public List<CurriculumTargetSchool> Schools { get; } = [];
    public List<ScoreModel> ScoreModels { get; } = [];
    public long Sequence { get; set; }
    public int Calls { get; private set; }

    /// <summary>When set, every read throws it (the curriculum service is down).</summary>
    public Exception? Failure { get; set; }

    public Task<IReadOnlyList<CurriculumExam>> ListExamsAsync(CancellationToken cancellationToken) =>
        Read<IReadOnlyList<CurriculumExam>>(() => Exams.OrderBy(x => x.DisplayOrder).ToArray());

    public Task<IReadOnlyList<CurriculumLesson>> ListLessonsAsync(string? examCode, int? grade, CancellationToken cancellationToken) =>
        Read<IReadOnlyList<CurriculumLesson>>(() => Lessons
            .Where(x => (examCode == null || string.Equals(x.ExamCode, examCode, StringComparison.OrdinalIgnoreCase)) && (grade == null || x.GradeNumber == grade))
            .OrderBy(x => x.Name).ToArray());

    public Task<IReadOnlyList<CurriculumExamSession>> ListExamSessionsAsync(CancellationToken cancellationToken) =>
        Read<IReadOnlyList<CurriculumExamSession>>(() => ExamSessions.OrderBy(x => x.ExamCode).ThenBy(x => x.Date).ToArray());

    public Task<CurriculumLessonBundle?> GetLessonBundleAsync(Guid lessonId, CancellationToken cancellationToken) =>
        Read(() => Bundles.GetValueOrDefault(lessonId));

    public Task<IReadOnlyDictionary<Guid, CurriculumNode>> ResolveAsync(IEnumerable<Guid> ids, CancellationToken cancellationToken)
    {
        var wanted = ids.ToHashSet();
        return Read<IReadOnlyDictionary<Guid, CurriculumNode>>(() => Nodes.Where(x => wanted.Contains(x.Id)).ToDictionary(x => x.Id));
    }

    public Task<CurriculumPlacementCheck> CheckPlacementAsync(CurriculumPlacement placement, CancellationToken cancellationToken) =>
        Read(() =>
        {
            var ids = new[] { placement.LessonId, placement.UnitId, placement.TopicId }.OfType<Guid>().Concat(placement.OutcomeIds ?? []).ToArray();
            var found = Nodes.Where(x => ids.Contains(x.Id)).ToArray();
            var issues = ids.Where(id => found.All(x => x.Id != id))
                .Select(id => new CurriculumPlacementIssue("id", "Curriculum.NotFound", $"{id} müfredatta yok.", true)).ToArray();
            return new CurriculumPlacementCheck(issues.Length == 0, issues, found);
        });

    public Task<long> CurrentSequenceAsync(CancellationToken cancellationToken) => Read(() => Sequence);

    public Task<IReadOnlyList<CurriculumExamFormat>> ListExamFormatsAsync(CancellationToken cancellationToken) =>
        Read<IReadOnlyList<CurriculumExamFormat>>(() => ExamFormats.All.Select(format => new CurriculumExamFormat(format.Code, format.Name,
            format.WrongAnswerDivisor, format.Sections.Select(s => new CurriculumExamFormatSection(s.Code, s.Name, s.QuestionCount)).ToArray())).ToArray());

    public Task<IReadOnlyList<CurriculumScoreType>> ListScoreTypesAsync(CancellationToken cancellationToken) =>
        Read<IReadOnlyList<CurriculumScoreType>>(() => ScoreModelRules.Types.Select(type => new CurriculumScoreType(type.Code, type.Name, type.Group,
            type.Exams, type.MinScore, type.MaxScore, type.UsesDiplomaGrade, type.RanksRequired)).ToArray());

    public Task<IReadOnlyList<CurriculumScoreModel>> ListScoreModelsAsync(CancellationToken cancellationToken) =>
        Read<IReadOnlyList<CurriculumScoreModel>>(() => ScoreModels.OrderByDescending(x => x.Year).ThenBy(x => x.ScoreType).Select(x =>
            new CurriculumScoreModel(x.Id, x.Year, x.ScoreType, ScoreModelRules.Get(x.ScoreType).Name, x.BaseScore, x.DiplomaWeight, x.UncertaintyShare,
                x.UncertaintyCap, x.Coefficients().Select(c => new CurriculumScoreModelCoefficient(c.Exam, c.Section, c.Coefficient)).ToArray(),
                x.Ranks().Select(r => new CurriculumScoreModelRank(r.Score, r.Rank, r.Percentile)).ToArray(), x.ImportedAt)).ToArray());

    public Task<CurriculumTargetPage<CurriculumTargetProgram>> SearchProgramsAsync(CurriculumProgramSearch search, CancellationToken cancellationToken) =>
        Read(() =>
        {
            var rows = Programs.Where(x => (search.Active == null || x.IsActive == search.Active) && (!search.OpenToEveryone || x.OpenToEveryone)
                    && Matches(search.Search, x.Name, x.UniversityName, x.ProgramCode) && Matches(search.University, x.UniversityName)
                    && (search.ScoreType == null || x.ScoreType == ProgramScoreType(search.ScoreType)) && (search.City == null || x.City == search.City))
                .OrderBy(x => x.UniversityName).ThenBy(x => x.Name).ThenBy(x => x.Id).ToArray();
            return Page(rows, search.Page, search.PageSize);
        });

    public Task<CurriculumTargetPage<CurriculumTargetSchool>> SearchSchoolsAsync(CurriculumSchoolSearch search, CancellationToken cancellationToken) =>
        Read(() =>
        {
            var rows = Schools.Where(x => (search.Active == null || x.IsActive == search.Active) && Matches(search.Search, x.Name)
                    && (search.City == null || x.City == search.City) && (search.District == null || x.District == search.District)
                    && (search.ProvinceId == null || x.ProvinceId == search.ProvinceId) && (search.DistrictId == null || x.DistrictId == search.DistrictId))
                .OrderBy(x => x.City).ThenBy(x => x.District).ThenBy(x => x.Name).ThenBy(x => x.Id).ToArray();
            return Page(rows, search.Page, search.PageSize);
        });

    public Task<CurriculumTargets> ResolveTargetsAsync(IEnumerable<Guid> ids, CancellationToken cancellationToken)
    {
        var wanted = ids.ToHashSet();
        return Read(() => new CurriculumTargets(Programs.Where(x => wanted.Contains(x.Id)).OrderBy(x => x.Id).ToArray(),
            Schools.Where(x => wanted.Contains(x.Id)).OrderBy(x => x.Id).ToArray()));
    }

    public Task<CurriculumTargetPage<CurriculumAdmission>> SearchAdmissionsAsync(CurriculumAdmissionFilter f, CancellationToken cancellationToken) =>
        Read(() =>
        {
            var rows = Admissions(f).ToArray();
            IEnumerable<CurriculumAdmission> ordered = f.Sort switch
            {
                "score-desc" => rows.OrderByDescending(x => x.MinimumScore.HasValue).ThenByDescending(x => x.MinimumScore),
                "percentile" => rows.OrderByDescending(x => x.Percentile.HasValue).ThenBy(x => x.Percentile),
                _ => rows.OrderBy(x => x.Institution, StringComparer.Ordinal).ThenBy(x => x.Name, StringComparer.Ordinal)
            };
            return new CurriculumTargetPage<CurriculumAdmission>(ordered.Skip((f.PageNumber - 1) * f.PageSize).Take(f.PageSize).ToArray(), rows.Length,
                f.PageNumber, f.PageSize);
        });

    public Task<IReadOnlyDictionary<string, string[]>> AdmissionFacetsAsync(CurriculumAdmissionFilter f, CancellationToken cancellationToken) =>
        Read<IReadOnlyDictionary<string, string[]>>(() =>
        {
            string[] Values(Func<CurriculumAdmissionFilter, CurriculumAdmissionFilter> without, Func<CurriculumAdmission, string?> value) =>
                Admissions(without(f)).Select(value).OfType<string>().Distinct().Order(StringComparer.Ordinal).ToArray();
            return f.ExamCode == "YKS"
                ? new Dictionary<string, string[]>
                {
                    ["programType"] = Values(x => x with { ProgramType = null }, x => x.Degree),
                    ["scoreType"] = Values(x => x with { ScoreType = null }, x => x.ScoreType)
                }
                : new Dictionary<string, string[]>
                {
                    ["city"] = Values(x => x with { City = null }, x => x.City),
                    ["district"] = Values(x => x with { District = null }, x => x.District),
                    ["institutionType"] = Values(x => x with { InstitutionType = null }, x => x.InstitutionType),
                    ["language"] = Values(x => x with { Language = null }, x => x.Language),
                    ["field"] = Values(x => x with { Field = null }, x => x.Field)
                };
        });

    public Task<CurriculumScore?> ScoreAsync(CurriculumScoreRequest request, CancellationToken cancellationToken) =>
        Read(() =>
        {
            var type = ScoreModelRules.Normalize(request.ScoreType);
            var model = ScoreModels.Where(x => x.ScoreType == type && (request.Year == null || x.Year == request.Year)).MaxBy(x => x.Year);
            if (model is null) return null;
            var result = ScoreCalculator.Calculate(model, request.Sittings.Select(x => new ScoreSitting(x.ExamCode,
                x.Sections.ToDictionary(s => s.Code, s => s.Net, StringComparer.Ordinal))).ToArray(), request.DiplomaGrade);
            return new CurriculumScore(result.ScoreType, result.Name, result.Group, result.Year, result.Computed, result.Score, result.Low, result.High,
                result.Rank, result.RankHigh, result.RankLow, result.Percentile, result.Margin, result.ScaleMin, result.ScaleMax, result.UsedDiplomaGrade,
                result.MinimumRawScore, result.FailedConditions.Select(c => new CurriculumScoreCondition(c.AnyOf.Select(v =>
                    new CurriculumScoreRawValue(v.Code, v.Name, v.RawScore)).ToArray())).ToArray(), result.Sittings);
        });

    public void Invalidate() { }

    // ---------------------------------------------------------------- seeding helpers

    /// <summary>A programme as the catalog import would write it (active, open to everyone unless the name says otherwise).</summary>
    public CurriculumTargetProgram AddProgram(string programCode, string universityName, string name, string scoreType, string programType = "Bachelor",
        decimal? minimumScore = null, int? rank = null, string? city = null, string? faculty = null, bool isActive = true, int? catalogYear = null,
        int? scoreYear = null, Guid? id = null)
    {
        var program = new CurriculumTargetProgram(id ?? Guid.NewGuid(), "mebi-yks", programCode, universityName, name, faculty, programType,
            ProgramScoreType(scoreType), city, null, null, null, null, null, null, null, minimumScore, null, rank, null, catalogYear, scoreYear, null,
            null, isActive, !name.ToUpperInvariant().Contains("UYRUKLU"));
        Programs.Add(program);
        return program;
    }

    public CurriculumTargetSchool AddSchool(string name, string city, string district, decimal? minimumScore = null, bool isActive = true,
        string? provinceId = null, string? districtId = null, int? scoreYear = null, Guid? id = null, string source = "mebi-lgs")
    {
        var school = new CurriculumTargetSchool(id ?? Guid.NewGuid(), source, Guid.NewGuid().ToString("N"), name, city, district, provinceId,
            districtId, null, null, null, null, minimumScore, null, scoreYear, isActive);
        Schools.Add(school);
        return school;
    }

    /// <summary>A score model built the way the curriculum service validates it.</summary>
    public ScoreModel AddScoreModel(int year, string scoreType, decimal baseScore, IReadOnlyDictionary<(string Exam, string Section), decimal> coefficients,
        IReadOnlyList<(decimal Score, int Rank, decimal? Percentile)> ranks, decimal diplomaWeight = 0, decimal uncertaintyShare = 0,
        decimal? uncertaintyCap = null)
    {
        var model = ScoreModel.Create(year, scoreType, baseScore, diplomaWeight,
            coefficients.Select(x => new ScoreModelCoefficient(x.Key.Exam, x.Key.Section, x.Value)).ToArray(),
            ranks.Select(x => new ScoreModelRank(x.Score, x.Rank, x.Percentile)).ToArray(), Guid.NewGuid(), DateTime.UtcNow, uncertaintyShare, uncertaintyCap);
        ScoreModels.RemoveAll(x => x.Year == year && x.ScoreType == model.ScoreType);
        ScoreModels.Add(model);
        return model;
    }

    /// <summary>
    /// A yearly score model file applied as the curriculum service's admin would (preview without errors, then apply): each
    /// score type in the file replaces that year's model. Returns the number of models; a file with errors throws.
    /// </summary>
    public int UploadScoreModels(int year, string csv)
    {
        var parsed = ScoreModelFile.Parse(year, csv);
        if (parsed.Errors.Count > 0 || parsed.Models.Count == 0)
            throw new InvalidOperationException("Puan modeli dosyası hatalı: " + string.Join("; ", parsed.Errors.Select(x => $"{x.Line}: {x.Message}")));
        foreach (var model in parsed.Models)
        {
            ScoreModels.RemoveAll(x => x.Year == year && x.ScoreType == model.ScoreType);
            ScoreModels.Add(ScoreModel.Create(year, model.ScoreType, model.BaseScore, model.DiplomaWeight, model.Coefficients, model.Ranks, Guid.NewGuid(),
                DateTime.UtcNow, model.UncertaintyShare, model.UncertaintyCap));
        }
        return parsed.Models.Count;
    }

    /// <summary>The file header of <see cref="UploadScoreModels"/> (Koçluk's tests built their files with it).</summary>
    public const string ScoreModelHeader = ScoreModelFile.Header;

    // ---------------------------------------------------------------- internals

    private IEnumerable<CurriculumAdmission> Admissions(CurriculumAdmissionFilter f)
    {
        if (f.ExamCode == "YKS")
            return Programs.Where(p => p.IsActive && p.OpenToEveryone && (p.CatalogYear == null || p.CatalogYear == f.Year)
                    && (f.ProgramType == null || p.ProgramType == f.ProgramType) && Matches(f.University, p.UniversityName)
                    && Matches(f.Faculty, p.FacultyName) && Matches(f.ProgramName, p.Name)
                    && (f.ScoreType == null || p.ScoreType == ProgramScoreType(f.ScoreType)))
                .Select(p => new CurriculumAdmission(p.Id, p.Id, p.Name, p.UniversityName, p.ProgramCode ?? "", p.ScoreType ?? "", p.City, p.District,
                    p.InstitutionType, p.ProgramType, p.Language, p.Scholarship, p.EducationType, p.FacultyName, p.Quota, p.Placed, p.MinimumScore,
                    p.MaximumScore, p.Rank, p.Percentile, p.ScoreYear, p.PlacementStage, p.SourceUrl ?? ""));
        return Schools.Where(s => s.IsActive && Matches(f.Search, s.Name, s.SourceId) && (f.City == null || s.City == f.City)
                && (f.District == null || s.District == f.District) && (f.InstitutionType == null || s.InstitutionType == f.InstitutionType)
                && (f.Language == null || s.Language == f.Language) && (f.Field == null || s.Field == f.Field)
                && (f.MinimumScore == null || s.MinimumScore >= f.MinimumScore) && (f.MaximumScore == null || s.MinimumScore <= f.MaximumScore)
                && (f.MaximumPercentile == null || s.Percentile <= f.MaximumPercentile))
            .Select(s => new CurriculumAdmission(s.Id, s.Id, s.Name, s.Name, s.SourceId, "LGS", s.City, s.District, s.InstitutionType, null, s.Language,
                null, null, s.Field, s.Quota, null, s.MinimumScore, null, null, s.Percentile, s.ScoreYear, null,
                "https://ogmmateryal.eba.gov.tr/mebi/lgs-hazirlik/hedef-belirle"));
    }

    private async Task<T> Read<T>(Func<T> answer)
    {
        await Task.Yield();
        Calls++;
        if (Failure is not null) throw Failure;
        return answer();
    }

    private static CurriculumTargetPage<T> Page<T>(IReadOnlyList<T> rows, int page, int size)
    {
        page = Math.Max(1, page);
        size = Math.Clamp(size, 1, 200);
        return new(rows.Skip((page - 1) * size).Take(size).ToArray(), rows.Count, page, size);
    }

    private static string? ProgramScoreType(string? value) => value?.Trim().ToUpperInvariant() switch
    {
        null or "" => null,
        "DIL" or "DİL" or "YDT" => "YDT",
        "SOZ" or "SÖZ" => "SOZ",
        var other => other
    };

    /// <summary>Every word of the term is in one of the texts, Turkish case- and mark-insensitively (as the service searches).</summary>
    private static bool Matches(string? term, params string?[] texts)
    {
        if (string.IsNullOrWhiteSpace(term)) return true;
        var folded = texts.OfType<string>().Select(Fold).ToArray();
        return Fold(term).Split(' ', StringSplitOptions.RemoveEmptyEntries).All(word => folded.Any(text => text.Contains(word, StringComparison.Ordinal)));
    }

    private static string Fold(string value)
    {
        var lower = value.Replace("İ", "i", StringComparison.Ordinal).Replace("I", "ı", StringComparison.Ordinal).ToLowerInvariant()
            .Normalize(NormalizationForm.FormD);
        var text = new StringBuilder(lower.Length);
        foreach (var c in lower)
            if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark) text.Append(c == 'ı' ? 'i' : c);
        return text.ToString().Normalize(NormalizationForm.FormC);
    }
}
