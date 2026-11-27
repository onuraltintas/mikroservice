using System.Net.Http.Json;
using Identity.Application.Interfaces;

namespace Identity.API.Services;

/// <summary>
/// Site Management servisine server-to-server sorarak davet token'ının verilen e-posta için geçerli olduğunu doğrular.
/// </summary>
public sealed class HttpSiteManagementInviteVerifier(
    HttpClient httpClient,
    IConfiguration configuration,
    ILogger<HttpSiteManagementInviteVerifier> logger) : ISiteManagementInviteVerifier
{
    public async Task<bool> VerifyInviteForEmailAsync(string inviteToken, string email, CancellationToken cancellationToken)
    {
        var baseUrl = configuration["SiteManagement:InternalBaseUrl"]
            ?? configuration["Services:SiteManagementUrl"]
            ?? "http://localhost:5010";

        if (string.IsNullOrWhiteSpace(baseUrl))
            return false;

        try
        {
            var url = $"{baseUrl.TrimEnd('/')}/api/site-management/v1/public/invitations/verify-email";
            using var response = await httpClient.PostAsJsonAsync(
                url,
                new { token = inviteToken, email },
                cancellationToken);

            if (!response.IsSuccessStatusCode)
                return false;

            var payload = await response.Content.ReadFromJsonAsync<VerifyInviteResponse>(cancellationToken: cancellationToken);
            return payload?.IsValid == true;
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "SiteManagement invite verification failed for token; falling back to standard email verification.");
            return false;
        }
    }

    private sealed record VerifyInviteResponse(bool IsValid);
}
