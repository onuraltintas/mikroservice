using System.Net.Http.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace SiteManagement.Infrastructure.Notifications;

/// <summary>Recipients and reads of one broadcast's in-app copies (the inbox lives in the notification service since 28.11.2026).</summary>
public sealed record BroadcastReads(Guid BroadcastId, int Recipients, int Read);

public interface IInboxReadCounts
{
    /// <summary>Null when the notification service cannot be reached: the page then shows no read count.</summary>
    Task<IReadOnlyDictionary<Guid, BroadcastReads>?> GetAsync(IReadOnlyCollection<Guid> broadcastIds, CancellationToken ct);
}

/// <summary>Asks the notification service (internal key) how many read each broadcast.</summary>
public sealed class NotificationInboxReadCounts(HttpClient http, IConfiguration configuration, ILogger<NotificationInboxReadCounts> logger) : IInboxReadCounts
{
    private sealed record Row(Guid GroupId, int Recipients, int Read);

    public async Task<IReadOnlyDictionary<Guid, BroadcastReads>?> GetAsync(IReadOnlyCollection<Guid> broadcastIds, CancellationToken ct)
    {
        if (broadcastIds.Count == 0) return new Dictionary<Guid, BroadcastReads>();
        var key = configuration["INTERNAL_SERVICE_API_KEY"] ?? configuration["Internal:ServiceApiKey"];
        if (string.IsNullOrWhiteSpace(key)) return null;
        var baseUrl = (configuration["Services:NotificationService"] ?? "http://notification-service:8080").TrimEnd('/');
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, $"{baseUrl}/api/internal/notifications/inbox/group-reads")
            {
                Content = JsonContent.Create(new { app = NotificationOperations.PushApp, groupIds = broadcastIds })
            };
            request.Headers.TryAddWithoutValidation("X-Internal-Service-Key", key);
            using var response = await http.SendAsync(request, ct);
            response.EnsureSuccessStatusCode();
            var rows = await response.Content.ReadFromJsonAsync<Row[]>(ct) ?? [];
            return rows.ToDictionary(r => r.GroupId, r => new BroadcastReads(r.GroupId, r.Recipients, r.Read));
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException)
        {
            logger.LogWarning(ex, "Broadcast read counts could not be read from the notification service.");
            return null;
        }
    }
}
