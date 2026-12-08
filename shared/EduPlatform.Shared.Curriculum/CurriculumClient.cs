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
    /// <summary>The lesson's bundle; null when curriculum-service has no such lesson.</summary>
    Task<CurriculumLessonBundle?> GetLessonBundleAsync(Guid lessonId, CancellationToken cancellationToken);
    Task<IReadOnlyDictionary<Guid, CurriculumNode>> ResolveAsync(IEnumerable<Guid> ids, CancellationToken cancellationToken);
    Task<CurriculumPlacementCheck> CheckPlacementAsync(CurriculumPlacement placement, CancellationToken cancellationToken);
    Task<long> CurrentSequenceAsync(CancellationToken cancellationToken);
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
