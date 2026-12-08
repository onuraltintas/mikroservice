using System.Net.Http.Json;
using Coaching.Application.CatalogAdministration;
using EduPlatform.Shared.Security.Services;
using Microsoft.Extensions.Configuration;

namespace Coaching.Infrastructure.ExternalServices;

/// <summary>Reads the curriculum service's change feed with the shared service key (ADR-003, step 4a).</summary>
public sealed class CurriculumChangeFeedClient(HttpClient http, IConfiguration configuration) : ICurriculumChangeFeed
{
    private readonly string baseUrl = (configuration["Services:CurriculumService"] ?? "http://localhost:5013").TrimEnd('/');
    private readonly string? key = configuration["INTERNAL_SERVICE_API_KEY"] ?? configuration["Internal:ServiceApiKey"];

    public async Task<IReadOnlyList<CurriculumChangeSetItem>> ListAfterAsync(long afterSequence, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(key)) throw new InvalidOperationException("Internal service key is required.");
        using var request = new HttpRequestMessage(HttpMethod.Get, $"{baseUrl}/internal/curriculum/v1/change-sets?after={afterSequence}&limit=100");
        request.Headers.Add(InternalServiceAuthentication.HeaderName, key);
        using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<CurriculumChangeSetItem[]>(cancellationToken: cancellationToken)
            ?? throw new InvalidOperationException("The curriculum change feed was empty.");
    }
}
