using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Notification.Domain.Entities;
using Notification.Infrastructure.Services;

namespace Notification.API.Controllers;

/// <summary>28.11.2026: a product's in-app inbox for the signed-in user (any product's token), e.g. ?app=site-takip.</summary>
[ApiController]
[ApiVersion(1.0)]
[Route("api/notifications/inbox")]
[Authorize]
public sealed class InboxController(InboxOperations inbox) : ControllerBase
{
    public sealed record ReadRequest(string App, Guid? Id, string? Scope);

    [HttpGet]
    public async Task<IActionResult> ListAsync([FromQuery] string app, [FromQuery] string? scope, CancellationToken ct)
    {
        if (UserId() is not { } user) return Unauthorized();
        if (!PushApp.IsValidKey(app)) return BadRequest(new { code = "Inbox.App", message = "Geçerli bir uygulama anahtarı gerekli." });
        return Ok(await inbox.ListAsync(user, app, scope, ct));
    }

    [HttpPost("read")]
    public async Task<IActionResult> ReadAsync([FromBody] ReadRequest request, CancellationToken ct)
    {
        if (UserId() is not { } user) return Unauthorized();
        if (!PushApp.IsValidKey(request.App)) return BadRequest(new { code = "Inbox.App", message = "Geçerli bir uygulama anahtarı gerekli." });
        await inbox.MarkReadAsync(user, request.App, request.Id, request.Scope, ct);
        return NoContent();
    }

    private Guid? UserId() =>
        Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier) ?? User.FindFirstValue("sub"), out var id) ? id : null;
}

/// <summary>For the service that sent a broadcast: recipients and reads per group. Only counts leave.</summary>
[ApiController]
[Route("api/internal/notifications/inbox")]
[AllowAnonymous]
[Notification.API.InternalServiceKey]
public sealed class InternalInboxController(InboxOperations inbox) : ControllerBase
{
    public sealed record GroupReadsRequest(string? App, IReadOnlyCollection<Guid>? GroupIds);

    [HttpPost("group-reads")]
    [RequestSizeLimit(65_536)]
    public async Task<IActionResult> GroupReadsAsync([FromBody] GroupReadsRequest request, CancellationToken ct)
    {
        if (!PushApp.IsValidKey(request.App) || request.GroupIds is null || request.GroupIds.Count is 0 or > InboxOperations.MaxGroups)
            return BadRequest(new { success = false, message = $"An app key and 1–{InboxOperations.MaxGroups} group ids are required." });
        return Ok(await inbox.GroupReadsAsync(request.App!, request.GroupIds, ct));
    }
}
