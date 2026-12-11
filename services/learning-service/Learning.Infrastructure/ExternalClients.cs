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

    public async Task<IReadOnlyList<ContentOutcome>> OutcomesAsync(IReadOnlyCollection<Guid> contentIds, CancellationToken cancellationToken)
    {
        var all = new List<ContentOutcome>();
        foreach (var chunk in contentIds.Distinct().Chunk(500))
            all.AddRange(await SendAsync<ContentOutcome[]>(HttpMethod.Post, "/outcomes", new { contentIds = chunk }, cancellationToken) ?? Array.Empty<ContentOutcome>());
        return all;
    }

    public async Task<IReadOnlyList<ContentTeacherLibrary>> TeacherLibrariesAsync(CancellationToken cancellationToken) =>
        await SendAsync<ContentTeacherLibrary[]>(HttpMethod.Get, "/teacher-libraries", null, cancellationToken) ?? Array.Empty<ContentTeacherLibrary>();

    public async Task SetTeacherLibraryOpenAsync(Guid ownerUserId, bool open, CancellationToken cancellationToken) =>
        await SendAsync<object>(HttpMethod.Post, $"/teacher-libraries/{ownerUserId:D}/{(open ? "reopen" : "close")}", null, cancellationToken);

    public async Task<IReadOnlyList<ContentTeacherItem>> TeacherItemsAsync(Guid topicId, IReadOnlyCollection<Guid> teacherIds, CancellationToken cancellationToken) =>
        teacherIds.Count == 0 ? Array.Empty<ContentTeacherItem>()
            : await SendAsync<ContentTeacherItem[]>(HttpMethod.Post, "/teacher-items", new { topicId, teacherIds = teacherIds.Take(50).ToArray() }, cancellationToken)
              ?? Array.Empty<ContentTeacherItem>();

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

    public async Task<IReadOnlyList<CurriculumOutcomeName>> OutcomeNamesAsync(IReadOnlyCollection<Guid> outcomeIds, CancellationToken cancellationToken) =>
        outcomeIds.Count == 0 ? Array.Empty<CurriculumOutcomeName>()
            : (await client.ResolveOutcomesAsync(outcomeIds, [], cancellationToken)).Outcomes.Select(outcome => new CurriculumOutcomeName(outcome.Id, outcome.Code, outcome.Name)).ToArray();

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

/// <summary>
/// ADR-004 L3.3: maxöğren seat pools at the billing service (<c>/internal/billing/v1/seats</c>). The owner is the teacher, or
/// a kurum the teacher administers (Identity's administered-institutions). Off where billing is off or the product's
/// "abonelik iste / öğretmen ve kurumlar paket alsın" switch is off. A failure throws: a
/// seat is never assumed.
/// </summary>
public sealed class BillingLearningSeatPools(HttpClient http, IConfiguration configuration) : ILearningSeatPools
{
    private readonly string _billing = (configuration["Services:BillingService"] ?? "http://localhost:5006").TrimEnd('/');
    private readonly string _identity = (configuration["Services:IdentityService"] ?? "http://localhost:5001").TrimEnd('/');
    private readonly string? _key = configuration["INTERNAL_SERVICE_API_KEY"] ?? configuration["Internal:ServiceApiKey"];

    public bool Enabled { get; } = configuration.GetValue("Billing:Enabled", false);

    public async Task<bool> RequiredAsync(Guid teacherId, CancellationToken cancellationToken)
    {
        if (!Enabled) return false;
        try
        {
            using var request = Request(HttpMethod.Get, $"{_billing}/internal/billing/v1/entitlements?userId={teacherId:D}&product={BillingProductCodes.Learning}");
            using var response = await http.SendAsync(request, cancellationToken);
            if (response.StatusCode == HttpStatusCode.NotFound) return false;
            response.EnsureSuccessStatusCode();
            var access = await response.Content.ReadFromJsonAsync<BillingProductAccessResponse>(cancellationToken);
            return access is null || access.RequireSubscription || access.StaffSeatsRequired;
        }
        catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException
            && !cancellationToken.IsCancellationRequested)
        {
            return true;
        }
    }

    public async Task<LearningSeatPool?> FindAsync(Guid teacherId, CancellationToken cancellationToken)
    {
        if (!Enabled) return null;
        if (await PoolAsync($"ownerUserId={teacherId:D}", teacherId, null, "Öğretmen paketin", cancellationToken) is { } own) return own;
        // ADR-004 L3.3: then a kurum the teacher administers, then the kurum the teacher works in.
        foreach (var path in new[] { "administered-institutions", "teaching-institutions" })
            foreach (var institution in await InstitutionsAsync(path, teacherId, cancellationToken))
                if (await PoolAsync($"organizationId={institution.Id:D}", null, institution.Id, institution.Name, cancellationToken) is { } pool) return pool;
        return null;
    }

    private async Task<IReadOnlyList<BillingInstitution>> InstitutionsAsync(string path, Guid teacherId, CancellationToken cancellationToken)
    {
        using var request = Request(HttpMethod.Get, $"{_identity}/api/internal/billing/{path}?userId={teacherId:D}");
        using var response = await http.SendAsync(request, cancellationToken);
        if (response.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.BadRequest) return [];
        response.EnsureSuccessStatusCode();
        return ((await response.Content.ReadFromJsonAsync<BillingInstitutionsResponse>(cancellationToken))?.Institutions ?? []).Take(10).ToArray();
    }

    public Task<LearningSeatAnswer> AssignAsync(LearningSeatPool pool, Guid studentId, Guid actorId, CancellationToken cancellationToken) =>
        ChangeAsync("assign", pool, studentId, actorId, null, cancellationToken);

    public Task<LearningSeatAnswer> ReleaseAsync(LearningSeatPool pool, Guid studentId, Guid actorId, CancellationToken cancellationToken) =>
        ChangeAsync("release", pool, studentId, actorId, "Öğretmen maxöğren koltuğunu geri aldı.", cancellationToken);

    private async Task<LearningSeatPool?> PoolAsync(string owner, Guid? userId, Guid? organizationId, string name, CancellationToken cancellationToken)
    {
        using var request = Request(HttpMethod.Get, $"{_billing}/internal/billing/v1/seats?product={BillingProductCodes.Learning}&{owner}");
        using var response = await http.SendAsync(request, cancellationToken);
        if (response.StatusCode == HttpStatusCode.NotFound) return null;
        response.EnsureSuccessStatusCode();
        var pool = await response.Content.ReadFromJsonAsync<BillingSeatPoolResponse>(cancellationToken);
        return pool is null ? null : Map(pool, userId, organizationId, name);
    }

    private async Task<LearningSeatAnswer> ChangeAsync(string path, LearningSeatPool pool, Guid studentId, Guid actorId, string? reason,
        CancellationToken cancellationToken)
    {
        using var request = Request(HttpMethod.Post, $"{_billing}/internal/billing/v1/seats/{path}");
        request.Content = JsonContent.Create(new BillingSeatChangeRequest(BillingProductCodes.Learning, pool.OwnerUserId, pool.OrganizationId, studentId, actorId, reason));
        using var response = await http.SendAsync(request, cancellationToken);
        response.EnsureSuccessStatusCode();
        var answer = await response.Content.ReadFromJsonAsync<BillingSeatChangeResponse>(cancellationToken)
            ?? throw new HttpRequestException("The billing service returned an empty answer.");
        return new LearningSeatAnswer(answer.Done, answer.Code, answer.Pool is null ? null : Map(answer.Pool, pool.OwnerUserId, pool.OrganizationId, pool.Owner));
    }

    private static LearningSeatPool Map(BillingSeatPoolResponse pool, Guid? userId, Guid? organizationId, string name) =>
        new(userId, organizationId, name, pool.PlanName, pool.EndsAt, pool.Capacity, pool.Used, pool.Waiting,
            (pool.Seats ?? []).Select(seat => new LearningSeat(seat.UserId, seat.IsSuspended, seat.IsCovered, seat.HoldsPlaceUntil)).ToArray());

    private HttpRequestMessage Request(HttpMethod method, string url)
    {
        if (string.IsNullOrWhiteSpace(_key)) throw new InvalidOperationException("Internal service API key is not configured.");
        var request = new HttpRequestMessage(method, url);
        request.Headers.Add(InternalServiceAuthentication.HeaderName, _key);
        return request;
    }
}
