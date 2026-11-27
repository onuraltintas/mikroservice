using Identity.API.Security;
using Identity.Application.Commands.ConfirmEmail;
using Identity.Application.Commands.ForgotPassword;
using Identity.Application.Commands.Login;
using Identity.Application.Commands.RefreshToken;
using Identity.Application.Commands.RegisterSiteManagement;
using Identity.Application.Commands.ResendVerificationEmail;
using Identity.Application.Commands.ResetPassword;
using Identity.Application.Commands.RevokeToken;
using Identity.Domain.Enums;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Identity.API.Controllers;

/// <summary>
/// Site Management (site-management) ürününe özel kimlik doğrulama sınır noktası.
/// Diğer ürünlerin (coaching, speed-reading, course-management) auth akışlarına dokunmaz.
/// </summary>
[ApiController]
[ApiVersion(1.0)]
[Route("api/auth/site-management")]
public sealed class SiteManagementAuthController(IMediator mediator, IWebHostEnvironment environment) : ControllerBase
{
    [HttpPost("register")]
    [AllowAnonymous]
    public async Task<IActionResult> Register([FromBody] RegisterSiteManagementCommand command, CancellationToken cancellationToken)
    {
        var result = await mediator.Send(command, cancellationToken);
        if (result.IsFailure) return BadRequest(result.Error);
        return Ok(result.Value);
    }

    [HttpPost("register/join")]
    [AllowAnonymous]
    public async Task<IActionResult> JoinProduct([FromBody] RegisterSiteManagementCommand command, CancellationToken cancellationToken)
    {
        var result = await mediator.Send(command, cancellationToken);
        if (result.IsFailure) return BadRequest(result.Error);
        return Ok(result.Value);
    }

    [HttpPost("login")]
    [AllowAnonymous]
    public async Task<IActionResult> Login([FromBody] LoginCommand command, CancellationToken cancellationToken)
    {
        var result = await mediator.Send(command with { Product = PlatformProduct.SiteManagement }, cancellationToken);
        if (result.IsFailure) return BadRequest(result.Error);
        if (result.Value.RequiresMfa) return Ok(result.Value);
        return Ok(RefreshTokenCookiePolicy.IssueSiteManagement(Response, result.Value, !environment.IsDevelopment()));
    }

    [HttpPost("confirm-email")]
    [AllowAnonymous]
    public async Task<IActionResult> ConfirmEmail([FromBody] ConfirmEmailCommand command, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(command.Token))
            return BadRequest(ConfirmEmailErrors.InvalidToken);

        var result = await mediator.Send(command, cancellationToken);
        if (result.IsFailure)
        {
            return BadRequest(result.Error.Code == ConfirmEmailErrors.TokenExpiredCode
                ? result.Error
                : ConfirmEmailErrors.InvalidToken);
        }

        return Ok(new { status = result.Value == ConfirmEmailOutcome.AlreadyConfirmed ? "alreadyConfirmed" : "confirmed" });
    }

    [HttpPost("resend-verification-email")]
    [AllowAnonymous]
    public async Task<IActionResult> ResendVerificationEmail([FromBody] ResendVerificationEmailCommand command, CancellationToken cancellationToken)
    {
        var result = await mediator.Send(command with { Product = PlatformProduct.SiteManagement.ToRouteValue() }, cancellationToken);
        if (result.IsFailure) return BadRequest(result.Error);
        return Ok(new { message = "Doğrulama e-postası gönderildi." });
    }

    [HttpPost("forgot-password")]
    [AllowAnonymous]
    public async Task<IActionResult> ForgotPassword([FromBody] ForgotPasswordCommand command, CancellationToken cancellationToken)
    {
        var result = await mediator.Send(command with { Product = PlatformProduct.SiteManagement.ToRouteValue() }, cancellationToken);
        if (result.IsFailure) return BadRequest(result.Error);
        return Ok(new { message = "Eğer bu e-posta sistemimizde kayıtlıysa şifre sıfırlama bağlantısı gönderildi." });
    }

    [HttpPost("reset-password")]
    [AllowAnonymous]
    public async Task<IActionResult> ResetPassword([FromBody] ResetPasswordCommand command, CancellationToken cancellationToken)
    {
        var result = await mediator.Send(command, cancellationToken);
        if (result.IsFailure) return BadRequest(result.Error);
        return Ok(new { message = "Şifreniz başarıyla güncellendi." });
    }

    [HttpPost("refresh-token")]
    [AllowAnonymous]
    public async Task<IActionResult> RefreshToken(CancellationToken cancellationToken)
    {
        var refreshToken = Request.Cookies[RefreshTokenCookiePolicy.SiteManagementCookieName];
        if (string.IsNullOrWhiteSpace(refreshToken))
            return BadRequest(new { code = "Auth.RefreshTokenRequired", message = "Refresh token gereklidir." });

        var result = await mediator.Send(new RefreshTokenCommand(refreshToken, PlatformProduct.SiteManagement), cancellationToken);
        if (result.IsFailure) return BadRequest(result.Error);
        return Ok(RefreshTokenCookiePolicy.IssueSiteManagement(Response, result.Value, !environment.IsDevelopment()));
    }

    [HttpPost("revoke-token")]
    [AllowAnonymous]
    public async Task<IActionResult> RevokeToken(CancellationToken cancellationToken)
    {
        var refreshToken = Request.Cookies[RefreshTokenCookiePolicy.SiteManagementCookieName];
        if (string.IsNullOrWhiteSpace(refreshToken))
        {
            RefreshTokenCookiePolicy.ClearSiteManagement(Response, !environment.IsDevelopment());
            return Ok();
        }

        var result = await mediator.Send(
            new RevokeTokenCommand(refreshToken, HttpContext.Connection.RemoteIpAddress?.ToString() ?? "0.0.0.0"),
            cancellationToken);
        if (result.IsFailure) return BadRequest(result.Error);

        RefreshTokenCookiePolicy.ClearSiteManagement(Response, !environment.IsDevelopment());
        return Ok();
    }
}
