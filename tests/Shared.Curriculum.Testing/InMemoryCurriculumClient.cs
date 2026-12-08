using System.Text.Json;
using Curriculum.Application;
using Curriculum.Domain;
using Curriculum.Infrastructure;
using EduPlatform.Shared.Curriculum;
using EduPlatform.Shared.Kernel.Exceptions;
using Microsoft.EntityFrameworkCore;
using CurriculumExam = EduPlatform.Shared.Curriculum.CurriculumExam;
using CurriculumExamSession = EduPlatform.Shared.Curriculum.CurriculumExamSession;
using CurriculumLesson = EduPlatform.Shared.Curriculum.CurriculumLesson;
using CurriculumNode = EduPlatform.Shared.Curriculum.CurriculumNode;

namespace Shared.Curriculum.Testing;

/// <summary>
/// The curriculum service in-process, for the tests of services that read the curriculum through <see cref="ICurriculumClient"/>
/// (ADR-003 B3). Targets and score models live in <see cref="Db"/>, an in-memory curriculum database, and are read by the
/// curriculum service's own readers (<see cref="TargetReader"/>, <see cref="TargetListReader"/>): a consumer's test sees the
/// real search, lists, scores and refusals. Every answer goes through JSON like the HTTP client's, so the wire shapes are
/// checked too. Exams, lessons, sessions, bundles and nodes are plain lists until their readers move (B3.3, B3.4).
/// </summary>
public sealed class InMemoryCurriculumClient : ICurriculumClient
{
    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    public CurriculumDbContext Db { get; } = new(new DbContextOptionsBuilder<CurriculumDbContext>()
        .UseInMemoryDatabase("curriculum-" + Guid.NewGuid().ToString("N")).Options);

    public List<CurriculumExam> Exams { get; } = [];
    public List<CurriculumLesson> Lessons { get; } = [];
    public List<CurriculumVersionInfo> Versions { get; } = [];
    /// <summary>Outcomes and estimates the service knows beyond the bundles (any outcome resolves by id, linked or not).</summary>
    public List<CurriculumResolvedOutcome> Outcomes { get; } = [];
    public List<CurriculumResolvedEstimate> Estimates { get; } = [];
    public List<CurriculumExamSession> ExamSessions { get; } = [];
    public Dictionary<Guid, CurriculumLessonBundle> Bundles { get; } = [];
    public List<CurriculumNode> Nodes { get; } = [];
    public long Sequence { get; set; }
    public int Calls { get; private set; }

    /// <summary>When set, every read throws it (the curriculum service is down).</summary>
    public Exception? Failure { get; set; }

    /// <summary>Runs before every read of <see cref="Exams"/>, <see cref="Lessons"/>, <see cref="ExamSessions"/> and the other lists,
    /// not of a bundle (a consumer's test can refresh them from data it still keeps elsewhere during a move).</summary>
    public Action? BeforeRead { get; set; }

    /// <summary>The stored score models (read-only; add them with <see cref="UploadScoreModels"/> or <see cref="AddScoreModel"/>).</summary>
    public IReadOnlyList<ScoreModel> ScoreModels { get { Db.SaveChanges(); return Db.ScoreModels.AsNoTracking().ToList(); } }

    private TargetReader Targets => new(Db);
    private TargetListReader Lists => new(Db);

    // ---------------------------------------------------------------- curriculum

    public Task<IReadOnlyList<CurriculumExam>> ListExamsAsync(CancellationToken cancellationToken) =>
        Read<IReadOnlyList<CurriculumExam>>(() => Exams.OrderBy(x => x.DisplayOrder).ToArray());

    public Task<IReadOnlyList<CurriculumLesson>> ListLessonsAsync(string? examCode, int? grade, CancellationToken cancellationToken) =>
        Read<IReadOnlyList<CurriculumLesson>>(() => Lessons
            .Where(x => (examCode == null || string.Equals(x.ExamCode, examCode, StringComparison.OrdinalIgnoreCase)) && (grade == null || x.GradeNumber == grade))
            .OrderBy(x => x.Name).ToArray());

    /// <summary>Outcomes and estimates from the bundles (an estimate has shares when any bundle splits it).</summary>
    public Task<CurriculumOutcomeDetails> ResolveOutcomesAsync(IEnumerable<Guid> outcomeIds, IEnumerable<Guid> estimateIds, CancellationToken cancellationToken)
    {
        var outcomes = outcomeIds.ToHashSet(); var estimates = estimateIds.ToHashSet();
        return Read(() =>
        {
            var bundles = Bundles.Values.ToArray();
            var shared = bundles.SelectMany(x => x.Shares).Select(x => x.EstimateId).ToHashSet();
            return new CurriculumOutcomeDetails(
                bundles.SelectMany(x => x.Outcomes).Select(x => new CurriculumResolvedOutcome(x.Id, x.Code, x.Name, x.DisplayOrder, x.IsArchived))
                    .Concat(Outcomes).Where(x => outcomes.Contains(x.Id)).DistinctBy(x => x.Id)
                    .OrderBy(x => x.DisplayOrder).ThenBy(x => x.Code, StringComparer.Ordinal).ToArray(),
                bundles.SelectMany(x => x.Estimates).Select(x => new CurriculumResolvedEstimate(x.Id, x.OutcomeId, x.Number, x.TotalMinutes, x.IsPublished,
                        shared.Contains(x.Id)))
                    .Concat(Estimates).Where(x => estimates.Contains(x.Id)).DistinctBy(x => x.Id).ToArray());
        });
    }

    public Task<IReadOnlyList<CurriculumVersionInfo>> ListCurriculumVersionsAsync(CancellationToken cancellationToken) =>
        Read<IReadOnlyList<CurriculumVersionInfo>>(() => Versions.OrderByDescending(x => x.ValidFromYear).ThenBy(x => x.Code, StringComparer.Ordinal).ToArray());

    public Task<IReadOnlyList<CurriculumExamSession>> ListExamSessionsAsync(CancellationToken cancellationToken) =>
        Read<IReadOnlyList<CurriculumExamSession>>(() => ExamSessions.OrderBy(x => x.ExamCode).ThenBy(x => x.Date).ToArray());

    public Task<CurriculumLessonBundle?> GetLessonBundleAsync(Guid lessonId, CancellationToken cancellationToken) =>
        Read(() => Bundles.GetValueOrDefault(lessonId), refresh: false); // a bundle is read after the lesson list that refreshed it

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

    // ---------------------------------------------------------------- targets and placement (the curriculum service's readers)

    public Task<IReadOnlyList<CurriculumExamFormat>> ListExamFormatsAsync(CancellationToken cancellationToken) =>
        Wire<IReadOnlyList<CurriculumExamFormat>>(() => Task.FromResult<object?>(Targets.ExamFormats()));

    public Task<IReadOnlyList<CurriculumScoreType>> ListScoreTypesAsync(CancellationToken cancellationToken) =>
        Wire<IReadOnlyList<CurriculumScoreType>>(() => Task.FromResult<object?>(Targets.ScoreTypes()));

    public Task<IReadOnlyList<CurriculumScoreModel>> ListScoreModelsAsync(CancellationToken cancellationToken) =>
        Wire<IReadOnlyList<CurriculumScoreModel>>(async () => await Targets.ScoreModelsAsync(null, cancellationToken));

    public Task<CurriculumTargetPage<CurriculumTargetProgram>> SearchProgramsAsync(CurriculumProgramSearch search, CancellationToken cancellationToken) =>
        Wire<CurriculumTargetPage<CurriculumTargetProgram>>(async () => await Targets.ProgramsAsync(Convert<TargetProgramQuery>(search), cancellationToken));

    public Task<CurriculumTargetPage<CurriculumTargetSchool>> SearchSchoolsAsync(CurriculumSchoolSearch search, CancellationToken cancellationToken) =>
        Wire<CurriculumTargetPage<CurriculumTargetSchool>>(async () => await Targets.SchoolsAsync(Convert<TargetSchoolQuery>(search), cancellationToken));

    public Task<CurriculumTargets> ResolveTargetsAsync(IEnumerable<Guid> ids, CancellationToken cancellationToken)
    {
        var wanted = ids.Where(id => id != Guid.Empty).Distinct().ToArray();
        return Wire<CurriculumTargets>(async () => await Targets.ResolveAsync(new TargetResolveRequest(wanted), cancellationToken));
    }

    public Task<CurriculumTargetPage<CurriculumAdmission>> SearchAdmissionsAsync(CurriculumAdmissionFilter filter, CancellationToken cancellationToken) =>
        Wire<CurriculumTargetPage<CurriculumAdmission>>(async () => await Targets.AdmissionsAsync(Convert<TargetAdmissionFilter>(filter), cancellationToken));

    public Task<IReadOnlyDictionary<string, string[]>> AdmissionFacetsAsync(CurriculumAdmissionFilter filter, CancellationToken cancellationToken) =>
        Wire<IReadOnlyDictionary<string, string[]>>(async () =>
            await Targets.AdmissionFacetsAsync(Convert<TargetAdmissionFilter>(filter), cancellationToken));

    public Task<IReadOnlyList<CurriculumListOption>> SchoolCitiesAsync(CancellationToken cancellationToken) =>
        Wire<IReadOnlyList<CurriculumListOption>>(async () => await Lists.SchoolCitiesAsync(cancellationToken));

    public Task<IReadOnlyList<CurriculumListOption>> SchoolTypesAsync(string city, CancellationToken cancellationToken) =>
        Wire<IReadOnlyList<CurriculumListOption>>(async () => await Lists.SchoolTypesAsync(city, cancellationToken));

    public Task<CurriculumTargetPage<CurriculumSchoolListItem>> SchoolListAsync(string city, string? type, string? search, int page, string? district,
        CancellationToken cancellationToken) =>
        Wire<CurriculumTargetPage<CurriculumSchoolListItem>>(async () => await Lists.SchoolsAsync(city, type, search, page, cancellationToken, district));

    public async Task<string?> OwnSchoolTypeAsync(Guid schoolId, CancellationToken cancellationToken) =>
        (await Wire<OwnType>(async () => new OwnType(await Lists.OwnSchoolTypeAsync(schoolId, cancellationToken)))).Type;

    public Task<IReadOnlyList<CurriculumListOption>> ProgramCitiesAsync(string programType, string? scoreType, CancellationToken cancellationToken) =>
        Wire<IReadOnlyList<CurriculumListOption>>(async () => await Lists.ProgramCitiesAsync(programType, scoreType, cancellationToken));

    public Task<IReadOnlyList<CurriculumListOption>> UniversitiesAsync(string programType, string? scoreType, string city, string? search,
        CancellationToken cancellationToken) =>
        Wire<IReadOnlyList<CurriculumListOption>>(async () => await Lists.UniversitiesAsync(programType, scoreType, city, search, cancellationToken));

    public Task<CurriculumTargetPage<CurriculumProgramListItem>> ProgramListAsync(string programType, string? scoreType, string city, string university,
        string? search, int page, CancellationToken cancellationToken) =>
        Wire<CurriculumTargetPage<CurriculumProgramListItem>>(async () =>
            await Lists.ProgramsAsync(programType, scoreType, city, university, search, page, cancellationToken));

    public Task<IReadOnlyList<CurriculumProgramField>> ProgramFieldsAsync(string? search, CancellationToken cancellationToken) =>
        Wire<IReadOnlyList<CurriculumProgramField>>(async () => await Lists.ProgramFieldsAsync(search, cancellationToken));

    public async Task<CurriculumScore?> ScoreAsync(CurriculumScoreRequest request, CancellationToken cancellationToken)
    {
        var score = await Wire<CurriculumScore?>(async () => await Targets.ScoreAsync(Convert<ScoreRequest>(request), cancellationToken));
        return score;
    }

    public void Invalidate() { }

    // ---------------------------------------------------------------- seeding (what the curriculum service's admins and imports write)

    /// <summary>A school as the catalog import writes it; active unless said otherwise. Saved before the next read.</summary>
    public TargetSchool AddSchool(string source, string sourceId, string name, string city, string district, decimal? minimumScore, int? scoreYear = null,
        bool active = true)
    {
        var school = TargetSchool.Create(source, sourceId, name, city, district, minimumScore, scoreYear);
        school.SetActive(active);
        Db.TargetSchools.Add(school);
        return school;
    }

    /// <summary>A programme as the official import writes it; active unless said otherwise. Saved before the next read.</summary>
    public TargetUniversityProgram AddProgram(string programCode, string universityName, string name, string? facultyName, string? programType,
        string? scoreType, bool active = true)
    {
        var program = TargetUniversityProgram.Create(programCode, universityName, name, facultyName, programType, scoreType);
        program.SetActive(active);
        Db.TargetPrograms.Add(program);
        return program;
    }

    /// <summary>Saves what the test changed on the seeded entities.</summary>
    public void Save() => Db.SaveChanges();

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
            Replace(ScoreModel.Create(year, model.ScoreType, model.BaseScore, model.DiplomaWeight, model.Coefficients, model.Ranks, Guid.NewGuid(),
                DateTime.UtcNow, model.UncertaintyShare, model.UncertaintyCap));
        return parsed.Models.Count;
    }

    /// <summary>The file header of <see cref="UploadScoreModels"/>.</summary>
    public const string ScoreModelHeader = ScoreModelFile.Header;

    /// <summary>A score model built the way the curriculum service validates it.</summary>
    public ScoreModel AddScoreModel(int year, string scoreType, decimal baseScore, IReadOnlyDictionary<(string Exam, string Section), decimal> coefficients,
        IReadOnlyList<(decimal Score, int Rank, decimal? Percentile)> ranks, decimal diplomaWeight = 0, decimal uncertaintyShare = 0,
        decimal? uncertaintyCap = null) =>
        Replace(ScoreModel.Create(year, scoreType, baseScore, diplomaWeight,
            coefficients.Select(x => new ScoreModelCoefficient(x.Key.Exam, x.Key.Section, x.Value)).ToArray(),
            ranks.Select(x => new ScoreModelRank(x.Score, x.Rank, x.Percentile)).ToArray(), Guid.NewGuid(), DateTime.UtcNow, uncertaintyShare, uncertaintyCap));

    private ScoreModel Replace(ScoreModel model)
    {
        Db.ScoreModels.RemoveRange(Db.ScoreModels.Where(x => x.Year == model.Year && x.ScoreType == model.ScoreType));
        Db.ScoreModels.Add(model);
        Db.SaveChanges();
        return model;
    }

    // ---------------------------------------------------------------- internals

    private sealed record OwnType(string? Type);

    private async Task<T> Read<T>(Func<T> answer, bool refresh = true)
    {
        await Task.Yield();
        Calls++;
        if (Failure is not null) throw Failure;
        if (refresh) BeforeRead?.Invoke();
        return answer();
    }

    /// <summary>Runs one of the curriculum service's readers and returns its answer the way the HTTP client would read it.</summary>
    private async Task<T> Wire<T>(Func<Task<object?>> answer)
    {
        Calls++;
        if (Failure is not null) throw Failure;
        Db.SaveChanges();
        try
        {
            return Convert<T>(await answer());
        }
        catch (BusinessRuleException refused)
        {
            // The HTTP client turns the curriculum service's 400 into the same exception.
            throw new CurriculumRejectedException(400, refused.Code, refused.Message);
        }
    }

    private static T Convert<T>(object? value) => JsonSerializer.Deserialize<T>(JsonSerializer.Serialize(value, Web), Web)!;
}
