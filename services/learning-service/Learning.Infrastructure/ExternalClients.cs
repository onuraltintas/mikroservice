using System.Net;
using System.Net.Http.Json;
using EduPlatform.Shared.Contracts.Billing;
using EduPlatform.Shared.Curriculum;
using EduPlatform.Shared.Security.Services;
using Learning.Application;
using Learning.Domain;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace Learning.Infrastructure;

/// <summary>The content service's routes for maxöğren (/internal/content/v1), with the shared service key.</summary>
public sealed class ContentCatalogClient(HttpClient http, IConfiguration configuration) : IContentCatalog
{
    private readonly string _base = (configuration["Services:ContentService"] ?? "http://localhost:5012").TrimEnd('/') + "/internal/content/v1";
    private readonly string? _key = configuration["INTERNAL_SERVICE_API_KEY"] ?? configuration["Internal:ServiceApiKey"];

    public async Task<IReadOnlyList<ContentTopicItem>> ListTopicAsync(Guid topicId, CancellationToken cancellationToken) =>
        await SendAsync<ContentTopicItem[]>(HttpMethod.Get, $"/topics/{topicId:D}/items", null, cancellationToken) ?? Array.Empty<ContentTopicItem>();

    public async Task<IReadOnlyList<ContentTopicSummary>> SummarizeTopicsAsync(IReadOnlyCollection<Guid> topicIds, CancellationToken cancellationToken)
    {
        var all = new List<ContentTopicSummary>();
        foreach (var chunk in topicIds.Distinct().Chunk(1_000))
            all.AddRange(await SendAsync<ContentTopicSummary[]>(HttpMethod.Post, "/topics/summary", new { topicIds = chunk }, cancellationToken) ?? Array.Empty<ContentTopicSummary>());
        return all;
    }

    public Task<ContentDelivery?> GetAsync(Guid contentId, int versionNo, CancellationToken cancellationToken) =>
        SendAsync<ContentDelivery>(HttpMethod.Get, $"/items/{contentId:D}/versions/{versionNo}", null, cancellationToken);

    public Task<ContentMedia?> MediaAsync(Guid contentId, int versionNo, CancellationToken cancellationToken) =>
        SendAsync<ContentMedia>(HttpMethod.Get, $"/items/{contentId:D}/versions/{versionNo}/media", null, cancellationToken);

    public Task<ContentDelivery?> SolutionAsync(Guid contentId, int versionNo, CancellationToken cancellationToken) =>
        SendAsync<ContentDelivery>(HttpMethod.Get, $"/items/{contentId:D}/versions/{versionNo}/solution", null, cancellationToken);

    public Task<ContentScore?> ScoreAsync(Guid contentId, int versionNo, System.Text.Json.JsonElement response, long? durationMs, bool record,
        CancellationToken cancellationToken) =>
        SendAsync<ContentScore>(HttpMethod.Post, "/score", new { contentId, versionNo, response, durationMs, record }, cancellationToken);

    private async Task<T?> SendAsync<T>(HttpMethod method, string path, object? body, CancellationToken cancellationToken) where T : class
    {
        if (string.IsNullOrWhiteSpace(_key)) throw new InvalidOperationException("Internal service API key is not configured.");
        using var request = new HttpRequestMessage(method, _base + path);
        request.Headers.Add(InternalServiceAuthentication.HeaderName, _key);
        if (body is not null) request.Content = JsonContent.Create(body);
        using var response = await http.SendAsync(request, cancellationToken);
        if (response.StatusCode == HttpStatusCode.NotFound) return null;
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<T>(cancellationToken);
    }
}

/// <summary>The curriculum through the shared client (cache, retries, circuit breaker; ADR-003 C).</summary>
public sealed class CurriculumTreeAdapter(ICurriculumClient client) : ICurriculumTree
{
    public async Task<IReadOnlyList<CurriculumLessonInfo>> ListLessonsAsync(CancellationToken cancellationToken) =>
        (await client.ListLessonsAsync(null, null, cancellationToken)).Select(Lesson).ToArray();

    public async Task<CurriculumLessonTree?> GetLessonAsync(Guid lessonId, CancellationToken cancellationToken)
    {
        var bundle = await client.GetLessonBundleAsync(lessonId, cancellationToken);
        if (bundle is null) return null;
        return new CurriculumLessonTree(Lesson(bundle.Lesson),
            bundle.Units.Select(unit => new CurriculumUnitInfo(unit.Id, unit.Name, unit.DisplayOrder ?? 0, unit.IsActive)).ToArray(),
            bundle.Topics.Select(topic => new CurriculumTopicInfo(topic.Id, topic.UnitId, topic.ParentId, topic.Name, topic.DisplayOrder ?? 0, topic.IsActive)).ToArray());
    }

    private static CurriculumLessonInfo Lesson(CurriculumLesson lesson) =>
        new(lesson.Id, lesson.Name, lesson.ExamCode, lesson.GradeNumber, lesson.IsActive);
}

/// <summary>
/// What billing says a student holds of maxöğren. An answer is used for a minute; if billing cannot be reached, the last
/// answer of the past day stands, and a student billing was never asked about is let in, as in Koçluk: an outage of billing
/// stops new purchases, not studying. Where billing is off (development), everything is open.
/// </summary>
public sealed class BillingLearningAccess(HttpClient http, IConfiguration configuration, IMemoryCache cache, TimeProvider clock,
    ILogger<BillingLearningAccess> logger) : ILearningAccess
{
    public const string ProductCode = "learning";
    private static readonly TimeSpan FreshFor = TimeSpan.FromMinutes(1);
    private static readonly TimeSpan RememberedFor = TimeSpan.FromHours(24);

    private readonly bool _enabled = configuration.GetValue("Billing:Enabled", false);
    private readonly string _base = (configuration["Services:BillingService"] ?? "http://localhost:5006").TrimEnd('/');
    private readonly string? _key = configuration["INTERNAL_SERVICE_API_KEY"] ?? configuration["Internal:ServiceApiKey"];

    public async Task<LearningAccessScope> GetScopeAsync(Guid userId, CancellationToken cancellationToken)
    {
        if (!_enabled) return LearningAccessScope.All;
        if (cache.TryGetValue(("learning-access", userId), out BillingProductAccessResponse? fresh) && fresh is not null) return Decide(fresh);
        if (string.IsNullOrWhiteSpace(_key)) throw new InvalidOperationException("Internal service API key is not configured.");
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, $"{_base}/internal/billing/v1/entitlements?userId={userId:D}&product={ProductCode}");
            request.Headers.Add(InternalServiceAuthentication.HeaderName, _key);
            using var response = await http.SendAsync(request, cancellationToken);
            if (response.StatusCode == HttpStatusCode.NotFound) return LearningAccessScope.All;
            response.EnsureSuccessStatusCode();
            var access = await response.Content.ReadFromJsonAsync<BillingProductAccessResponse>(cancellationToken)
                ?? throw new HttpRequestException("The billing service returned an empty answer.");
            cache.Set(("learning-access", userId), access, FreshFor);
            cache.Set(("learning-access-remembered", userId), access, RememberedFor);
            return Decide(access);
        }
        catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException
            && !cancellationToken.IsCancellationRequested)
        {
            if (cache.TryGetValue(("learning-access-remembered", userId), out BillingProductAccessResponse? remembered) && remembered is not null)
            {
                logger.LogWarning(exception, "The billing service could not be asked; the last known answer is used.");
                return Decide(remembered);
            }
            logger.LogError(exception, "The billing service could not be asked and nothing is remembered; the student is let in.");
            return LearningAccessScope.All;
        }
    }

    private LearningAccessScope Decide(BillingProductAccessResponse access)
    {
        if (!access.RequireSubscription) return LearningAccessScope.All;
        var now = clock.GetUtcNow().UtcDateTime;
        return LearningAccessScope.FromEntitlements((access.Entitlements ?? Array.Empty<BillingGrantedEntitlement>()).Where(item => item.EndsAt > now).Select(item => item.Key));
    }
}

/// <summary>
/// ADR-004 L2.4: Identity's <c>POST api/internal/parents/authorize-read</c> for product Learning. 200 allows; 401, 403 and 404
/// refuse; transport failures and server errors throw so they are never taken for an answer.
/// </summary>
public sealed class IdentityLearningParentAccess(HttpClient http, IConfiguration configuration, ILogger<IdentityLearningParentAccess> logger)
    : ILearningParentAccess
{
    private readonly string _base = (configuration["Services:IdentityService"] ?? "http://localhost:5001").TrimEnd('/');
    private readonly string? _key = configuration["INTERNAL_SERVICE_API_KEY"] ?? configuration["Internal:ServiceApiKey"];

    public async Task<bool> CanReadAsync(Guid parentUserId, Guid studentUserId, CancellationToken cancellationToken)
    {
        if (parentUserId == Guid.Empty || studentUserId == Guid.Empty || parentUserId == studentUserId) return false;
        if (string.IsNullOrWhiteSpace(_key)) throw new InvalidOperationException("Internal service API key is not configured.");
        using var request = new HttpRequestMessage(HttpMethod.Post, $"{_base}/api/internal/parents/authorize-read")
        {
            Content = JsonContent.Create(new { parentUserId, studentUserId, product = "Learning" })
        };
        request.Headers.Add(InternalServiceAuthentication.HeaderName, _key);
        try
        {
            using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
            if (response.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.Unauthorized or HttpStatusCode.NotFound) return false;
            response.EnsureSuccessStatusCode();
            return true;
        }
        catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException && !cancellationToken.IsCancellationRequested)
        {
            logger.LogError(exception, "Identity parent read authorization failed");
            throw new InvalidOperationException("Identity authorization service is unavailable.", exception);
        }
    }
}
