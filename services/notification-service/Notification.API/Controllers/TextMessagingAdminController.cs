using EduPlatform.Shared.Contracts.Authorization;
using EduPlatform.Shared.Security.Authorization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using System.Security.Claims;
using Notification.Infrastructure.Services;

namespace Notification.API.Controllers;

/// <summary>
/// 28.11.2026: the platform's SMS (Netgsm) account for the admin panel. Only the system admin; the password is never
/// returned, only whether it is set.
/// </summary>
[ApiController]
[ApiVersion(1.0)]
[Route("api/notifications/text-messaging")]
[Authorize(Roles = "SystemAdmin")]
[HasPermission(PlatformPermissions.Notifications.Templates)]
public sealed class TextMessagingAdminController(TextMessagingSettingsService settings) : ControllerBase
{
    public sealed record TestRequest(string Phone);

    [HttpGet]
    public async Task<ActionResult<TextMessagingSettingsView>> GetAsync(CancellationToken ct) => Ok(await settings.GetAsync(ct));

    [HttpPut]
    public async Task<ActionResult<TextMessagingSettingsView>> SaveAsync([FromBody] TextMessagingSettingsUpdate request, CancellationToken ct)
    {
        try { return Ok(await settings.SaveAsync(request, ActorId(), ct)); }
        catch (TextMessagingSettingsException ex) { return BadRequest(new { code = "TextMessaging.Invalid", message = ex.Message }); }
    }

    [HttpPost("test")]
    public async Task<IActionResult> TestAsync([FromBody] TestRequest request, CancellationToken ct)
    {
        try
        {
            var result = await settings.TestAsync(request.Phone, ct);
            return result.Sent ? Ok(new { sent = true, providerMessageId = result.ProviderMessageId })
                : BadRequest(new { code = "TextMessaging.TestFailed", message = result.Error });
        }
        catch (TextMessagingSettingsException ex) { return BadRequest(new { code = "TextMessaging.Off", message = ex.Message }); }
    }

    [HttpGet("stats")]
    public async Task<ActionResult<TextMessagingStats>> StatsAsync([FromQuery] int days = 30, CancellationToken ct = default) =>
        Ok(await settings.StatsAsync(Math.Clamp(days, 1, 90), ct));

    private Guid? ActorId() => Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier) ?? User.FindFirstValue("sub"), out var id) ? id : null;
}
