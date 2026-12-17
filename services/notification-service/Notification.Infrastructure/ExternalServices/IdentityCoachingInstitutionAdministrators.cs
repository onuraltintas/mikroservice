using System.Net.Http.Json;
using EduPlatform.Shared.Security.Services;
using Microsoft.Extensions.Configuration;
using Notification.Application.Interfaces;

namespace Notification.Infrastructure.ExternalServices;

public sealed class IdentityCoachingInstitutionAdministrators(HttpClient http, IConfiguration configuration) : ICoachingInstitutionAdministrators
{
    private readonly string baseUrl = configuration["Services:IdentityService"] ?? "http://localhost:5001";
    private readonly string? key = configuration["INTERNAL_SERVICE_API_KEY"] ?? configuration["Internal:ServiceApiKey"];

    private sealed record Answer(Guid[]? UserIds);

    public async Task<IReadOnlyList<Guid>> GetAsync(Guid institutionId, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(key)) throw new InvalidOperationException("Internal service API key is not configured.");
        using var request = new HttpRequestMessage(HttpMethod.Get, $"{baseUrl}/api/internal/coaching/institutions/{institutionId}/administrators");
        request.Headers.Add(InternalServiceAuthentication.HeaderName, key);
        try
        {
            using var response = await http.SendAsync(request, ct);
            if (!response.IsSuccessStatusCode)
                throw new RecipientDirectoryUnavailableException($"Identity answered {(int)response.StatusCode} to the administrator lookup.");
            return (await response.Content.ReadFromJsonAsync<Answer>(cancellationToken: ct))?.UserIds ?? [];
        }
        catch (HttpRequestException error) { throw new RecipientDirectoryUnavailableException("Identity could not be reached.", error); }
        catch (TaskCanceledException error) when (!ct.IsCancellationRequested)
        { throw new RecipientDirectoryUnavailableException("The administrator lookup timed out.", error); }
    }
}
