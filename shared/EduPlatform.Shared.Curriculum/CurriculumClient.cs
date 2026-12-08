using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace EduPlatform.Shared.Curriculum;

/// <summary>
/// How every service reads the curriculum. curriculum-service is the only owner (ADR-003, 07.12.2026); this client
/// asks it and keeps answers in memory only:
/// <list type="bullet">
/// <item>fresh for <see cref="CurriculumClientOptions.FreshFor"/>; a newer change-set sequence empties it at once
/// (<see cref="CurriculumCacheRefresher"/>);</item>
/// <item>when curriculum-service does not answer, the last known answer is used for up to
/// <see cref="CurriculumClientOptions.StaleFor"/> so students' screens keep working;</item>
/// <item>after several failures in a row it stops calling for a short while instead of piling up timeouts.</item>
/// </list>
/// Placement checks decide what is stored, so they are never answered from memory.
/// </summary>
public interface ICurriculumClient
{
    Task<IReadOnlyList<CurriculumExam>> ListExamsAsync(CancellationToken cancellationToken);
    Task<IReadOnlyList<CurriculumLesson>> ListLessonsAsync(string? examCode, int? grade, CancellationToken cancellationToken);
    Task<IReadOnlyList<CurriculumExamSession>> ListExamSessionsAsync(CancellationToken cancellationToken);
    /// <summary>ADR-003 B3.4: the curriculum programmes (published or not), newest first.</summary>
    Task<IReadOnlyList<CurriculumVersionInfo>> ListCurriculumVersionsAsync(CancellationToken cancellationToken);
    /// <summary>The lesson's bundle; null when curriculum-service has no such lesson.</summary>
    Task<CurriculumLessonBundle?> GetLessonBundleAsync(Guid lessonId, CancellationToken cancellationToken);
    Task<IReadOnlyDictionary<Guid, CurriculumNode>> ResolveAsync(IEnumerable<Guid> ids, CancellationToken cancellationToken);
    /// <summary>ADR-003 B3.4: outcomes and duration estimates by id; unknown ids are left out.</summary>
    Task<CurriculumOutcomeDetails> ResolveOutcomesAsync(IEnumerable<Guid> outcomeIds, IEnumerable<Guid> estimateIds, CancellationToken cancellationToken);
    Task<CurriculumPlacementCheck> CheckPlacementAsync(CurriculumPlacement placement, CancellationToken cancellationToken);
    Task<long> CurrentSequenceAsync(CancellationToken cancellationToken);

    // Targets and placement (ADR-003 B2).
    Task<IReadOnlyList<CurriculumExamFormat>> ListExamFormatsAsync(CancellationToken cancellationToken);
    Task<IReadOnlyList<CurriculumScoreType>> ListScoreTypesAsync(CancellationToken cancellationToken);
    Task<IReadOnlyList<CurriculumScoreModel>> ListScoreModelsAsync(CancellationToken cancellationToken);
    Task<CurriculumTargetPage<CurriculumTargetProgram>> SearchProgramsAsync(CurriculumProgramSearch search, CancellationToken cancellationToken);
    Task<CurriculumTargetPage<CurriculumTargetSchool>> SearchSchoolsAsync(CurriculumSchoolSearch search, CancellationToken cancellationToken);
    /// <summary>Programmes and schools by id, inactive ones included; unknown ids are left out.</summary>
    Task<CurriculumTargets> ResolveTargetsAsync(IEnumerable<Guid> ids, CancellationToken cancellationToken);
    /// <summary>The student-facing target search (ADR-003 B3.0): active targets of the year, Turkish case- and mark-insensitive.</summary>
    Task<CurriculumTargetPage<CurriculumAdmission>> SearchAdmissionsAsync(CurriculumAdmissionFilter filter, CancellationToken cancellationToken);
    Task<IReadOnlyDictionary<string, string[]>> AdmissionFacetsAsync(CurriculumAdmissionFilter filter, CancellationToken cancellationToken);
    // The first-login wizard's target lists (ADR-003 B3.2b). Never cached: they depend on the filters.
    Task<IReadOnlyList<CurriculumListOption>> SchoolCitiesAsync(CancellationToken cancellationToken);
    Task<IReadOnlyList<CurriculumListOption>> SchoolTypesAsync(string city, CancellationToken cancellationToken);
    Task<CurriculumTargetPage<CurriculumSchoolListItem>> SchoolListAsync(string city, string? type, string? search, int page, string? district,
        CancellationToken cancellationToken);
    Task<string?> OwnSchoolTypeAsync(Guid schoolId, CancellationToken cancellationToken);
    Task<IReadOnlyList<CurriculumListOption>> ProgramCitiesAsync(string programType, string? scoreType, CancellationToken cancellationToken);
    Task<IReadOnlyList<CurriculumListOption>> UniversitiesAsync(string programType, string? scoreType, string city, string? search,
        CancellationToken cancellationToken);
    Task<CurriculumTargetPage<CurriculumProgramListItem>> ProgramListAsync(string programType, string? scoreType, string city, string university,
        string? search, int page, CancellationToken cancellationToken);
    Task<IReadOnlyList<CurriculumProgramField>> ProgramFieldsAsync(string? search, CancellationToken cancellationToken);
    /// <summary>Null when there is no score model for the score type (and year). Never cached: the answer depends on the nets.</summary>
    Task<CurriculumScore?> ScoreAsync(CurriculumScoreRequest request, CancellationToken cancellationToken);
    /// <summary>Forgets every fresh answer (stale ones stay as a fallback).</summary>
    void Invalidate();
}

public sealed class CurriculumClientOptions
{
    public const string Section = "Curriculum:Client";

    /// <summary>curriculum-service base address; <c>Services:CurriculumService</c> when not set here.</summary>
    public string? BaseAddress { get; set; }
    public TimeSpan Timeout { get; set; } = TimeSpan.FromSeconds(5);
    public TimeSpan FreshFor { get; set; } = TimeSpan.FromMinutes(5);
    public TimeSpan StaleFor { get; set; } = TimeSpan.FromHours(24);
    public TimeSpan RefreshEvery { get; set; } = TimeSpan.FromSeconds(30);
    public int FailuresBeforePause { get; set; } = 5;
    public TimeSpan PauseFor { get; set; } = TimeSpan.FromSeconds(30);
}

public sealed class CurriculumClient(
    HttpClient http,
    IMemoryCache cache,
    IConfiguration configuration,
    IOptions<CurriculumClientOptions> options,
    TimeProvider clock,
    ILogger<CurriculumClient> logger) : ICurriculumClient
{
    /// <summary>The same header curriculum-service checks (EduPlatform.Shared.Security InternalServiceAuthentication).</summary>
    public const string ServiceKeyHeader = "X-Internal-Service-Key";

    internal static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter() } };

    private static readonly object Gate = new();
    private static int _generation;
    private static int _failures;
    private static long _pausedUntilTicks;

    private CurriculumClientOptions Options => options.Value;

    public async Task<IReadOnlyList<CurriculumExam>> ListExamsAsync(CancellationToken cancellationToken) =>
        await CachedAsync<IReadOnlyList<CurriculumExam>>("exams", async () => await GetAsync<CurriculumExam[]>("exams", cancellationToken), cancellationToken)
        ?? [];

    public async Task<IReadOnlyList<CurriculumExamSession>> ListExamSessionsAsync(CancellationToken cancellationToken) =>
        await CachedAsync<IReadOnlyList<CurriculumExamSession>>("exam-sessions",
            async () => await GetAsync<CurriculumExamSession[]>("exam-sessions", cancellationToken), cancellationToken) ?? [];

    public async Task<CurriculumOutcomeDetails> ResolveOutcomesAsync(IEnumerable<Guid> outcomeIds, IEnumerable<Guid> estimateIds,
        CancellationToken cancellationToken)
    {
        var outcomes = new List<CurriculumResolvedOutcome>(); var estimates = new List<CurriculumResolvedEstimate>();
        var outcomeChunks = outcomeIds.Distinct().Chunk(500).ToArray(); var estimateChunks = estimateIds.Distinct().Chunk(500).ToArray();
        for (var i = 0; i < Math.Max(outcomeChunks.Length, estimateChunks.Length); i++)
        {
            var part = await PostAsync<CurriculumOutcomeDetails>("outcomes/resolve", new
            {
                outcomeIds = i < outcomeChunks.Length ? outcomeChunks[i] : Array.Empty<Guid>(),
                estimateIds = i < estimateChunks.Length ? estimateChunks[i] : Array.Empty<Guid>()
            }, cancellationToken);
            outcomes.AddRange(part.Outcomes); estimates.AddRange(part.Estimates);
        }
        return new CurriculumOutcomeDetails(outcomes, estimates);
    }

    public async Task<IReadOnlyList<CurriculumVersionInfo>> ListCurriculumVersionsAsync(CancellationToken cancellationToken) =>
        await CachedAsync<IReadOnlyList<CurriculumVersionInfo>>("curriculum-versions",
            async () => await GetAsync<CurriculumVersionInfo[]>("curriculum-versions", cancellationToken), cancellationToken) ?? [];

    public async Task<IReadOnlyList<CurriculumLesson>> ListLessonsAsync(string? examCode, int? grade, CancellationToken cancellationToken)
    {
        var query = string.Join("&", new[]
        {
            string.IsNullOrWhiteSpace(examCode) ? null : "exam=" + Uri.EscapeDataString(examCode.Trim()),
            grade is null ? null : "grade=" + grade
        }.Where(part => part is not null));
        var path = query.Length == 0 ? "lessons" : "lessons?" + query;
        return await CachedAsync<IReadOnlyList<CurriculumLesson>>(path, async () => await GetAsync<CurriculumLesson[]>(path, cancellationToken),
            cancellationToken) ?? [];
    }

    public Task<CurriculumLessonBundle?> GetLessonBundleAsync(Guid lessonId, CancellationToken cancellationToken) =>
        CachedAsync("bundle:" + lessonId, () => GetAsync<CurriculumLessonBundle>($"lessons/{lessonId}/bundle", cancellationToken, notFoundIsNull: true),
            cancellationToken);

    public async Task<IReadOnlyDictionary<Guid, CurriculumNode>> ResolveAsync(IEnumerable<Guid> ids, CancellationToken cancellationToken)
    {
        var result = new Dictionary<Guid, CurriculumNode>();
        var missing = new List<Guid>();
        foreach (var id in ids.Distinct())
        {
            if (cache.TryGetValue(FreshKey("node:" + id), out CurriculumNode? node) && node is not null) result[id] = node;
            else missing.Add(id);
        }
        if (missing.Count == 0) return result;
        try
        {
            foreach (var chunk in missing.Chunk(500))
                foreach (var node in await PostAsync<CurriculumNode[]>("resolve", new { ids = chunk }, cancellationToken))
                {
                    Remember("node:" + node.Id, node);
                    result[node.Id] = node;
                }
        }
        catch (CurriculumUnavailableException) when (missing.All(id => cache.TryGetValue(StaleKey("node:" + id), out CurriculumNode? _)))
        {
            foreach (var id in missing) result[id] = cache.Get<CurriculumNode>(StaleKey("node:" + id))!;
        }
        return result;
    }

    public async Task<CurriculumPlacementCheck> CheckPlacementAsync(CurriculumPlacement placement, CancellationToken cancellationToken)
    {
        var check = await PostAsync<CurriculumPlacementCheck>("placements/check", new
        {
            lessonId = placement.LessonId,
            unitId = placement.UnitId,
            topicId = placement.TopicId,
            outcomeIds = placement.OutcomeIds
        }, cancellationToken);
        foreach (var node in check.Nodes) Remember("node:" + node.Id, node);
        return check;
    }

    public async Task<IReadOnlyList<CurriculumExamFormat>> ListExamFormatsAsync(CancellationToken cancellationToken) =>
        await CachedAsync<IReadOnlyList<CurriculumExamFormat>>("exam-formats",
            async () => await GetAsync<CurriculumExamFormat[]>("exam-formats", cancellationToken), cancellationToken) ?? [];

    public async Task<IReadOnlyList<CurriculumScoreType>> ListScoreTypesAsync(CancellationToken cancellationToken) =>
        await CachedAsync<IReadOnlyList<CurriculumScoreType>>("score-types",
            async () => await GetAsync<CurriculumScoreType[]>("score-types", cancellationToken), cancellationToken) ?? [];

    public async Task<IReadOnlyList<CurriculumScoreModel>> ListScoreModelsAsync(CancellationToken cancellationToken) =>
        await CachedAsync<IReadOnlyList<CurriculumScoreModel>>("score-models",
            async () => await GetAsync<CurriculumScoreModel[]>("score-models", cancellationToken), cancellationToken) ?? [];

    public async Task<CurriculumTargetPage<CurriculumTargetProgram>> SearchProgramsAsync(CurriculumProgramSearch search,
        CancellationToken cancellationToken) =>
        (await GetAsync<CurriculumTargetPage<CurriculumTargetProgram>>("targets/programs" + Query(search), cancellationToken))!;

    public async Task<CurriculumTargetPage<CurriculumTargetSchool>> SearchSchoolsAsync(CurriculumSchoolSearch search,
        CancellationToken cancellationToken) =>
        (await GetAsync<CurriculumTargetPage<CurriculumTargetSchool>>("targets/schools" + Query(search), cancellationToken))!;

    public async Task<CurriculumTargetPage<CurriculumAdmission>> SearchAdmissionsAsync(CurriculumAdmissionFilter filter,
        CancellationToken cancellationToken) =>
        (await GetAsync<CurriculumTargetPage<CurriculumAdmission>>("targets/admissions" + Query(filter), cancellationToken))!;

    public async Task<IReadOnlyDictionary<string, string[]>> AdmissionFacetsAsync(CurriculumAdmissionFilter filter, CancellationToken cancellationToken) =>
        (await GetAsync<Dictionary<string, string[]>>("targets/admissions/facets" + Query(filter), cancellationToken))!;

    public async Task<CurriculumTargets> ResolveTargetsAsync(IEnumerable<Guid> ids, CancellationToken cancellationToken)
    {
        var wanted = ids.Where(id => id != Guid.Empty).Distinct().ToArray();
        if (wanted.Length == 0) return new([], []);
        var programs = new List<CurriculumTargetProgram>();
        var schools = new List<CurriculumTargetSchool>();
        foreach (var chunk in wanted.Chunk(500))
        {
            var part = await PostAsync<CurriculumTargets>("targets/resolve", new { ids = chunk }, cancellationToken);
            programs.AddRange(part.Programs);
            schools.AddRange(part.Schools);
        }
        return new(programs, schools);
    }

    public async Task<IReadOnlyList<CurriculumListOption>> SchoolCitiesAsync(CancellationToken cancellationToken) =>
        (await GetAsync<CurriculumListOption[]>("targets/lists/school-cities", cancellationToken))!;

    public async Task<IReadOnlyList<CurriculumListOption>> SchoolTypesAsync(string city, CancellationToken cancellationToken) =>
        (await GetAsync<CurriculumListOption[]>("targets/lists/school-types" + Query(new { City = city }), cancellationToken))!;

    public async Task<CurriculumTargetPage<CurriculumSchoolListItem>> SchoolListAsync(string city, string? type, string? search, int page, string? district,
        CancellationToken cancellationToken) =>
        (await GetAsync<CurriculumTargetPage<CurriculumSchoolListItem>>("targets/lists/schools" + Query(new { City = city, Type = type, Search = search,
            Page = page, District = district }), cancellationToken))!;

    public async Task<string?> OwnSchoolTypeAsync(Guid schoolId, CancellationToken cancellationToken) =>
        (await GetAsync<OwnType>($"targets/lists/schools/{schoolId}/own-type", cancellationToken))?.Type;

    public async Task<IReadOnlyList<CurriculumListOption>> ProgramCitiesAsync(string programType, string? scoreType, CancellationToken cancellationToken) =>
        (await GetAsync<CurriculumListOption[]>("targets/lists/program-cities" + Query(new { ProgramType = programType, ScoreType = scoreType }),
            cancellationToken))!;

    public async Task<IReadOnlyList<CurriculumListOption>> UniversitiesAsync(string programType, string? scoreType, string city, string? search,
        CancellationToken cancellationToken) =>
        (await GetAsync<CurriculumListOption[]>("targets/lists/universities" + Query(new { ProgramType = programType, ScoreType = scoreType, City = city,
            Search = search }), cancellationToken))!;

    public async Task<CurriculumTargetPage<CurriculumProgramListItem>> ProgramListAsync(string programType, string? scoreType, string city,
        string university, string? search, int page, CancellationToken cancellationToken) =>
        (await GetAsync<CurriculumTargetPage<CurriculumProgramListItem>>("targets/lists/programs" + Query(new { ProgramType = programType,
            ScoreType = scoreType, City = city, University = university, Search = search, Page = page }), cancellationToken))!;

    public async Task<IReadOnlyList<CurriculumProgramField>> ProgramFieldsAsync(string? search, CancellationToken cancellationToken) =>
        (await GetAsync<CurriculumProgramField[]>("targets/lists/program-fields" + Query(new { Search = search }), cancellationToken))!;

    private sealed record OwnType(string? Type);

    public Task<CurriculumScore?> ScoreAsync(CurriculumScoreRequest request, CancellationToken cancellationToken) =>
        SendAsync<CurriculumScore>(() => new HttpRequestMessage(HttpMethod.Post, Address("score")) { Content = JsonContent.Create(request, options: Json) },
            cancellationToken, notFoundIsNull: true);

    /// <summary>The non-null properties of a search record as a query string.</summary>
    private static string Query(object search)
    {
        var parts = search.GetType().GetProperties()
            .Select(property => (property.Name, Value: property.GetValue(search)))
            .Where(x => x.Value is not null)
            .Select(x => Uri.EscapeDataString(char.ToLowerInvariant(x.Name[0]) + x.Name[1..]) + "=" + Uri.EscapeDataString(x.Value is bool flag
                ? (flag ? "true" : "false")
                : Convert.ToString(x.Value, System.Globalization.CultureInfo.InvariantCulture)!))
            .ToArray();
        return parts.Length == 0 ? "" : "?" + string.Join("&", parts);
    }

    public async Task<long> CurrentSequenceAsync(CancellationToken cancellationToken) =>
        (await GetAsync<SequenceAnswer>("sequence", cancellationToken))!.Sequence;

    public void Invalidate() => Interlocked.Increment(ref _generation);

    private sealed record SequenceAnswer(long Sequence);

    private async Task<T?> CachedAsync<T>(string key, Func<Task<T?>> load, CancellationToken cancellationToken) where T : class
    {
        if (cache.TryGetValue(FreshKey(key), out T? fresh)) return fresh;
        try
        {
            var value = await load();
            if (value is not null) Remember(key, value);
            return value;
        }
        catch (CurriculumUnavailableException) when (cache.TryGetValue(StaleKey(key), out T? stale) && stale is not null)
        {
            logger.LogWarning("curriculum-service did not answer; using the last known {Key}", key);
            return stale;
        }
    }

    private void Remember<T>(string key, T value)
    {
        cache.Set(FreshKey(key), value, new MemoryCacheEntryOptions { AbsoluteExpirationRelativeToNow = Options.FreshFor, Size = 1 });
        cache.Set(StaleKey(key), value, new MemoryCacheEntryOptions { AbsoluteExpirationRelativeToNow = Options.StaleFor, Size = 1 });
    }

    private static string FreshKey(string key) => $"curriculum:{Volatile.Read(ref _generation)}:{key}";

    private static string StaleKey(string key) => "curriculum:stale:" + key;

    private Task<T?> GetAsync<T>(string path, CancellationToken cancellationToken, bool notFoundIsNull = false) =>
        SendAsync<T>(() => new HttpRequestMessage(HttpMethod.Get, Address(path)), cancellationToken, notFoundIsNull);

    private async Task<T> PostAsync<T>(string path, object body, CancellationToken cancellationToken) =>
        (await SendAsync<T>(() => new HttpRequestMessage(HttpMethod.Post, Address(path)) { Content = JsonContent.Create(body, options: Json) },
            cancellationToken, notFoundIsNull: false))!;

    /// <summary>The problem details the curriculum service answers a refused request with (code and Turkish detail).</summary>
    private static async Task<CurriculumRejectedException> RejectedAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        var status = (int)response.StatusCode;
        try
        {
            using var problem = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken));
            var root = problem.RootElement;
            var code = root.TryGetProperty("code", out var c) && c.ValueKind == JsonValueKind.String ? c.GetString()! : "Curriculum.Rejected";
            var detail = root.TryGetProperty("detail", out var d) && d.ValueKind == JsonValueKind.String ? d.GetString()! : "Müfredat servisi isteği kabul etmedi.";
            return new CurriculumRejectedException(status, code, detail);
        }
        catch (JsonException)
        {
            return new CurriculumRejectedException(status, "Curriculum.Rejected", "Müfredat servisi isteği kabul etmedi.");
        }
    }

    private Uri Address(string path)
    {
        var baseAddress = Options.BaseAddress ?? configuration["Services:CurriculumService"] ?? "http://curriculum-service:8080/";
        return new Uri(new Uri(baseAddress.EndsWith('/') ? baseAddress : baseAddress + "/"), "internal/curriculum/v1/" + path);
    }

    /// <summary>One retry on a network error or a 5xx; a pause after repeated failures. Reads only, so a retry is safe.</summary>
    private async Task<T?> SendAsync<T>(Func<HttpRequestMessage> build, CancellationToken cancellationToken, bool notFoundIsNull)
    {
        if (clock.GetUtcNow().UtcTicks < Interlocked.Read(ref _pausedUntilTicks))
            throw new CurriculumUnavailableException();
        Exception? last = null;
        for (var attempt = 0; attempt < 2; attempt++)
        {
            try
            {
                using var request = build();
                request.Headers.Add(ServiceKeyHeader, Environment.GetEnvironmentVariable("INTERNAL_SERVICE_API_KEY") ?? configuration["INTERNAL_SERVICE_API_KEY"]);
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                timeout.CancelAfter(Options.Timeout);
                using var response = await http.SendAsync(request, timeout.Token);
                if (notFoundIsNull && response.StatusCode == HttpStatusCode.NotFound)
                {
                    Succeeded();
                    return default;
                }
                if ((int)response.StatusCode >= 500)
                {
                    last = new HttpRequestException($"curriculum-service {(int)response.StatusCode}");
                    continue;
                }
                if (response.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.NotFound or HttpStatusCode.Conflict)
                {
                    Succeeded();
                    throw await RejectedAsync(response, cancellationToken);
                }
                if (!response.IsSuccessStatusCode)
                    throw new InvalidOperationException($"curriculum-service refused the call: {(int)response.StatusCode}. Check the service key and the request.");
                var value = await response.Content.ReadFromJsonAsync<T>(Json, cancellationToken);
                Succeeded();
                return value;
            }
            catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException or JsonException
                                              && !cancellationToken.IsCancellationRequested)
            {
                last = exception;
            }
        }
        Failed();
        throw new CurriculumUnavailableException(last);
    }

    private static void Succeeded() => Interlocked.Exchange(ref _failures, 0);

    private void Failed()
    {
        if (Interlocked.Increment(ref _failures) < Options.FailuresBeforePause) return;
        lock (Gate)
        {
            Interlocked.Exchange(ref _pausedUntilTicks, (clock.GetUtcNow() + Options.PauseFor).UtcTicks);
            _failures = 0;
        }
        logger.LogError("curriculum-service failed {Count} times in a row; pausing calls for {Pause}", Options.FailuresBeforePause, Options.PauseFor);
    }
}
