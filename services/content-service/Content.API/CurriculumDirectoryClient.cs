using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Content.Application;
using Content.Domain;
using EduPlatform.Shared.Security.Services;
using Microsoft.Extensions.Caching.Memory;

namespace Content.API;

/// <summary>
/// Asks curriculum-service (its internal routes, with the shared service key) for nodes and placement checks. Resolved
/// nodes are kept in memory for a few minutes so a page of questions costs one call; nothing is stored.
/// </summary>
public sealed class CurriculumDirectoryClient(HttpClient http, IMemoryCache cache, IConfiguration configuration) : ICurriculumDirectory
{
    public static readonly TimeSpan CacheFor = TimeSpan.FromMinutes(5);
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter() } };

    public async Task<IReadOnlyDictionary<Guid, CurriculumNode>> ResolveAsync(IEnumerable<Guid> ids, CancellationToken cancellationToken)
    {
        var result = new Dictionary<Guid, CurriculumNode>();
        var missing = new List<Guid>();
        foreach (var id in ids.Distinct())
        {
            if (cache.TryGetValue(Key(id), out CurriculumNode? node) && node is not null) result[id] = node;
            else missing.Add(id);
        }
        if (missing.Count == 0) return result;
        foreach (var node in await PostAsync<CurriculumNode[]>("resolve", new { ids = missing }, cancellationToken))
        {
            Remember(node);
            result[node.Id] = node;
        }
        return result;
    }

    public async Task<PlacementCheck> CheckAsync(ContentClassification classification, CancellationToken cancellationToken)
    {
        // Always asked fresh: a check decides what is stored.
        var check = await PostAsync<PlacementCheck>("placements/check", new
        {
            lessonId = classification.LessonId,
            unitId = classification.UnitId,
            topicId = classification.TopicId,
            outcomeIds = classification.Outcomes.Select(outcome => outcome.NodeId).ToArray()
        }, cancellationToken);
        foreach (var node in check.Nodes) Remember(node);
        return check;
    }

    private void Remember(CurriculumNode node) =>
        cache.Set(Key(node.Id), node, new MemoryCacheEntryOptions { AbsoluteExpirationRelativeToNow = CacheFor, Size = 1 });

    private static string Key(Guid id) => "curriculum-node:" + id;

    private async Task<T> PostAsync<T>(string path, object body, CancellationToken cancellationToken)
    {
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, $"internal/curriculum/v1/{path}") { Content = JsonContent.Create(body, options: Json) };
            request.Headers.Add(InternalServiceAuthentication.HeaderName,
                Environment.GetEnvironmentVariable("INTERNAL_SERVICE_API_KEY") ?? configuration["INTERNAL_SERVICE_API_KEY"]);
            using var response = await http.SendAsync(request, cancellationToken);
            if (!response.IsSuccessStatusCode) throw new CurriculumUnavailableException(new HttpRequestException($"curriculum-service {(int)response.StatusCode}"));
            return await response.Content.ReadFromJsonAsync<T>(Json, cancellationToken)
                ?? throw new CurriculumUnavailableException();
        }
        catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException or JsonException && !cancellationToken.IsCancellationRequested)
        {
            throw new CurriculumUnavailableException(exception);
        }
    }
}
