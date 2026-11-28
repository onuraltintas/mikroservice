using System.Net.Http.Json;

namespace SiteManagement.API;

/// <summary>
/// 28.11.2026: the robot check of the contact form. Identity alone holds the reCAPTCHA secret and checks the token, its
/// action and the site name (onalsitetakip.com must be in its allowed hostnames); this asks it with the service key.
/// Without Identity only a development or test host lets the form through.
/// </summary>
public class ContactCaptcha(HttpClient http, IConfiguration configuration, IHostEnvironment environment, ILogger<ContactCaptcha> logger)
{
    public const string Action = "site_takip_contact";

    public virtual async Task<bool> AcceptedAsync(string? token, CancellationToken ct)
    {
        var identity = configuration["Services:IdentityService"];
        var key = configuration["INTERNAL_SERVICE_API_KEY"] ?? configuration["Internal:ServiceApiKey"];
        if (string.IsNullOrWhiteSpace(identity) || string.IsNullOrWhiteSpace(key))
        {
            if (environment.IsDevelopment() || environment.IsEnvironment("Testing")) return true;
            logger.LogError("The contact form's robot check is not configured; the message is refused.");
            return false;
        }
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, $"{identity.TrimEnd('/')}/api/internal/captcha/verify")
            {
                Content = JsonContent.Create(new { token, action = Action })
            };
            request.Headers.TryAddWithoutValidation("X-Internal-Service-Key", key);
            using var response = await http.SendAsync(request, ct);
            if (!response.IsSuccessStatusCode) return false;
            return (await response.Content.ReadFromJsonAsync<Answer>(ct))?.Accepted == true;
        }
        catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested)
        {
            logger.LogWarning(exception, "The robot check could not be reached; the contact message is refused.");
            return false;
        }
    }

    private sealed record Answer(bool Accepted);
}
