using System.Net;
using System.Net.Http.Json;
using EduPlatform.Shared.Ai;
using EduPlatform.Shared.Contracts.Billing;
using EduPlatform.Shared.Security.Services;
using Microsoft.Extensions.Configuration;

namespace Learning.Infrastructure;

/// <summary>An institution's AI setting as its manager sees it (read only).</summary>
public sealed record InstitutionAiSettingView(Guid InstitutionId, string Name, bool StudentTextToCloud, DateTimeOffset? UpdatedAt);

public sealed record InstitutionAiSettingsView(bool Enabled, IReadOnlyList<InstitutionAiSettingView> Institutions);

/// <summary>
/// ADR-005 A4: a kurum manager sees, read only, where their students' text goes: "only our own server" or "masked to the
/// cloud". The setting is changed only by the platform admin in ai-service; this reads GET /internal/ai/v1/institutions/{id}/setting
/// for the institutions Identity says the user administers.
/// </summary>
public sealed class InstitutionAiSettings(IHttpClientFactory httpFactory, IConfiguration configuration, AiClientOptions options)
{
    public async Task<InstitutionAiSettingsView> ForManagerAsync(Guid userId, CancellationToken cancellationToken)
    {
        var ai = (options.BaseAddress ?? configuration["Services:AiService"])?.TrimEnd('/');
        var key = configuration["INTERNAL_SERVICE_API_KEY"] ?? configuration["Internal:ServiceApiKey"];
        if (string.IsNullOrWhiteSpace(ai) || string.IsNullOrWhiteSpace(key)) return new InstitutionAiSettingsView(false, []);
        var http = httpFactory.CreateClient("identity");
        var identity = (configuration["Services:IdentityService"] ?? "http://localhost:5001").TrimEnd('/');
        using var ask = new HttpRequestMessage(HttpMethod.Get, $"{identity}/api/internal/billing/administered-institutions?userId={userId:D}");
        ask.Headers.Add(InternalServiceAuthentication.HeaderName, key);
        using var answer = await http.SendAsync(ask, cancellationToken);
        if (answer.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.BadRequest) return new InstitutionAiSettingsView(true, []);
        answer.EnsureSuccessStatusCode();
        var institutions = (await answer.Content.ReadFromJsonAsync<BillingInstitutionsResponse>(cancellationToken))?.Institutions ?? [];
        var views = new List<InstitutionAiSettingView>();
        foreach (var institution in institutions.Take(10))
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, $"{ai}/internal/ai/v1/institutions/{institution.Id:D}/setting");
            request.Headers.Add(AiClient.ServiceKeyHeader, key);
            request.Headers.Add(AiClient.CallerHeader, "learning");
            using var response = await http.SendAsync(request, cancellationToken);
            response.EnsureSuccessStatusCode();
            var setting = await response.Content.ReadFromJsonAsync<InstitutionAiSettingView>(cancellationToken);
            views.Add(new InstitutionAiSettingView(institution.Id, institution.Name, setting?.StudentTextToCloud ?? false, setting?.UpdatedAt));
        }
        return new InstitutionAiSettingsView(true, views);
    }
}
