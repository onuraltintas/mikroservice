using System.Security.Claims;
using EduPlatform.Shared.Contracts.Authorization;
using EduPlatform.Shared.Security.Authorization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Notification.Domain.Entities;
using Notification.Infrastructure.Services;

namespace Notification.API.Controllers;

/// <summary>
/// 28.11.2026: push for every product. A signed-in user (any product's token) registers their phone with the app's
/// key; the system admin sets each app's Firebase project. The private key is never returned.
/// </summary>
[ApiController]
[ApiVersion(1.0)]
[Route("api/notifications/push")]
[Authorize]
public sealed class PushController(PushOperations push) : ControllerBase
{
    public sealed record UnregisterRequest(string App, string Token);
    public sealed record TestRequest(string? Token);

    [HttpPost("devices")]
    public async Task<IActionResult> RegisterAsync([FromBody] PushDeviceRegistration request, CancellationToken ct)
    {
        if (UserId() is not { } user) return Unauthorized();
        try { await push.RegisterDeviceAsync(user, request, ct); return NoContent(); }
        catch (PushSettingsException ex) { return BadRequest(new { code = "Push.Device", message = ex.Message }); }
    }

    [HttpDelete("devices")]
    public async Task<IActionResult> UnregisterAsync([FromBody] UnregisterRequest request, CancellationToken ct)
    {
        if (UserId() is not { } user) return Unauthorized();
        await push.UnregisterDeviceAsync(user, request.App, request.Token, ct);
        return NoContent();
    }

    [HttpGet("apps")]
    [Authorize(Roles = "SystemAdmin")]
    [HasPermission(PlatformPermissions.Notifications.Templates)]
    public async Task<ActionResult<IReadOnlyList<PushAppView>>> AppsAsync(CancellationToken ct) => Ok(await push.AppsAsync(ct));

    /// <summary>17.12.2026: asked by the app when it starts, before sign-in.</summary>
    [HttpGet("apps/{key}/version")]
    [AllowAnonymous]
    public async Task<ActionResult<AppVersionView>> VersionAsync(string key, [FromQuery] PushPlatform platform, [FromQuery] string? version, CancellationToken ct) =>
        Ok(await push.VersionAsync(key, platform, version, ct));

    [HttpPut("apps/{key}")]
    [Authorize(Roles = "SystemAdmin")]
    [HasPermission(PlatformPermissions.Notifications.Templates)]
    public async Task<ActionResult<PushAppView>> SaveAppAsync(string key, [FromBody] PushAppUpdate request, CancellationToken ct)
    {
        try { return Ok(await push.SaveAppAsync(key, request, UserId(), ct)); }
        catch (PushSettingsException ex) { return BadRequest(new { code = "Push.App", message = ex.Message }); }
    }

    [HttpPost("apps/{key}/test")]
    [Authorize(Roles = "SystemAdmin")]
    [HasPermission(PlatformPermissions.Notifications.Templates)]
    public async Task<IActionResult> TestAsync(string key, [FromBody] TestRequest request, CancellationToken ct)
    {
        if (UserId() is not { } user) return Unauthorized();
        try
        {
            var (sent, failed, error) = await push.TestAsync(key, user, request.Token, ct);
            return sent > 0 ? Ok(new { sent, failed }) : BadRequest(new { code = "Push.TestFailed", message = error ?? "Gönderilemedi." });
        }
        catch (PushSettingsException ex) { return BadRequest(new { code = "Push.Test", message = ex.Message }); }
    }

    private Guid? UserId() => Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier) ?? User.FindFirstValue("sub"), out var id) && id != Guid.Empty ? id : null;
}
