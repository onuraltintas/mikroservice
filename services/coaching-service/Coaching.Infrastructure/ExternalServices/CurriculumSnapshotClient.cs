using Coaching.Application.CatalogAdministration;
using EduPlatform.Shared.Security.Services;
using Microsoft.Extensions.Configuration;

namespace Coaching.Infrastructure.ExternalServices;

/// <summary>Reads the curriculum service's snapshot with the shared service key (ADR-003, step 3).</summary>
public sealed class CurriculumSnapshotClient(HttpClient http, IConfiguration configuration) : ICurriculumSnapshotSource
{
    private readonly string baseUrl = (configuration["Services:CurriculumService"] ?? "http://localhost:5013").TrimEnd('/');
    private readonly string? key = configuration["INTERNAL_SERVICE_API_KEY"] ?? configuration["Internal:ServiceApiKey"];

    public async Task<string> GetSnapshotJsonAsync(CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(key)) throw new InvalidOperationException("Internal service key is required.");
        using var request = new HttpRequestMessage(HttpMethod.Get, $"{baseUrl}/internal/curriculum/v1/snapshot");
        request.Headers.Add(InternalServiceAuthentication.HeaderName, key);
        using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadAsStringAsync(cancellationToken);
    }
}
