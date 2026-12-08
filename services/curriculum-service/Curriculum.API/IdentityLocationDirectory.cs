using System.Net.Http.Json;
using Curriculum.Application;

namespace Curriculum.API;

/// <summary>The shared province/district directory of the identity service (public, read-only), as Koçluk read it.</summary>
public sealed class IdentityLocationDirectory(HttpClient http, IConfiguration configuration) : ILocationDirectory
{
    private readonly string baseUrl = (configuration["Services:IdentityService"] ?? "http://identity-service:8080").TrimEnd('/');

    public Task<IReadOnlyList<LocationProvince>> ProvincesAsync(CancellationToken cancellationToken) =>
        ReadAsync<LocationProvince>("provinces", cancellationToken);

    public Task<IReadOnlyList<LocationDistrict>> DistrictsAsync(string provinceId, CancellationToken cancellationToken) =>
        ReadAsync<LocationDistrict>($"provinces/{Uri.EscapeDataString(provinceId)}/districts", cancellationToken);

    private async Task<IReadOnlyList<T>> ReadAsync<T>(string path, CancellationToken cancellationToken)
    {
        using var response = await http.GetAsync($"{baseUrl}/api/locations/{path}", cancellationToken);
        if (response.StatusCode == System.Net.HttpStatusCode.NotFound) return [];
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<T[]>(cancellationToken) ?? [];
    }
}
