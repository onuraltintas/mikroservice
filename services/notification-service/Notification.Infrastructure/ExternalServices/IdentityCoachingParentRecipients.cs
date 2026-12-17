using System.Net.Http.Json;
using EduPlatform.Shared.Security.Services;
using Microsoft.Extensions.Configuration;
using Notification.Application.Interfaces;

namespace Notification.Infrastructure.ExternalServices;

/// <summary>
/// Asks Identity which parents may see a child's Coaching data. A link without the visibility field (an older Identity)
/// counts as hidden, so nothing the child hid can leak.
/// </summary>
public sealed class IdentityCoachingParentRecipients(HttpClient http, IConfiguration configuration) : ICoachingParentRecipients
{
    private readonly string baseUrl = configuration["Services:IdentityService"] ?? "http://localhost:5001";
    private readonly string? key = configuration["INTERNAL_SERVICE_API_KEY"] ?? configuration["Internal:ServiceApiKey"];

    private sealed record Row(Guid ParentUserId, Guid StudentUserId, string? StudentName, bool CoachingVisible = false);

    public async Task<IReadOnlyList<CoachingParentRecipient>> GetAsync(IReadOnlyCollection<Guid> studentUserIds, CancellationToken ct)
    {
        var ids = studentUserIds.Where(x => x != Guid.Empty).Distinct().ToArray();
        if (ids.Length == 0) return [];
        if (string.IsNullOrWhiteSpace(key)) throw new InvalidOperationException("Internal service API key is not configured.");
        var result = new List<CoachingParentRecipient>();
        foreach (var chunk in ids.Chunk(200))
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, $"{baseUrl}/api/internal/coaching/parent-links")
            { Content = JsonContent.Create(new { studentUserIds = chunk }) };
            request.Headers.Add(InternalServiceAuthentication.HeaderName, key);
            try
            {
                using var response = await http.SendAsync(request, ct);
                if (!response.IsSuccessStatusCode)
                    throw new RecipientDirectoryUnavailableException($"Identity answered {(int)response.StatusCode} to the parent lookup.");
                var rows = await response.Content.ReadFromJsonAsync<Row[]>(cancellationToken: ct) ?? [];
                result.AddRange(rows.Where(x => x.CoachingVisible)
                    .Select(x => new CoachingParentRecipient(x.ParentUserId, x.StudentUserId, x.StudentName?.Trim() ?? "")));
            }
            catch (HttpRequestException error) { throw new RecipientDirectoryUnavailableException("Identity could not be reached.", error); }
            catch (TaskCanceledException error) when (!ct.IsCancellationRequested)
            { throw new RecipientDirectoryUnavailableException("The parent lookup timed out.", error); }
        }
        return result;
    }
}
