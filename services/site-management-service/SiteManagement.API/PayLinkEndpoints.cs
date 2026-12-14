using SiteManagement.Application.Charges;
using SiteManagement.Infrastructure.Payments;

namespace SiteManagement.API;

/// <summary>
/// 14.12.2026: the personal payment link of a resident without an app account (/o/{token} on the web site). Anonymous;
/// the 12-character random token is the key, and the gateway limits how often these are called.
/// </summary>
public static class PayLinkEndpoints
{
    public static void MapPayLinkEndpoints(this WebApplication app)
    {
        var pub = app.MapGroup("/api/site-management/v1/public/pay").AllowAnonymous()
            .AddEndpointFilter(async (context, next) =>
            {
                try { return await next(context); }
                catch (FinanceRuleException ex) { return Results.BadRequest(new { code = ex.Code, message = ex.Message }); }
            });
        const string gone = "Bağlantı geçersiz ya da süresi dolmuş. Güncel bağlantı bir sonraki hatırlatmayla gelir; site yönetimine de sorabilirsiniz.";

        pub.MapGet("/{token}", async (string token, PayLinkOperations ops, CancellationToken ct) =>
            await ops.GetAsync(token, ct) is { } dto ? Results.Ok(dto) : Results.NotFound(new { code = "PayLink.NotFound", message = gone }));

        pub.MapPost("/{token}/card", async (string token, PayLinkStartRequest request, HttpContext http, IConfiguration configuration, PayLinkOperations ops, CancellationToken ct) =>
        {
            var webBase = configuration["SiteManagement:WebBaseUrl"] ?? $"{http.Request.Scheme}://{http.Request.Host}";
            return await ops.StartCardAsync(token, request ?? new PayLinkStartRequest(null), ClientIp(http), webBase, ct) is { } started
                ? Results.Ok(started) : Results.NotFound(new { code = "PayLink.NotFound", message = gone });
        });

        pub.MapGet("/{token}/card/{intentId:guid}", async (string token, Guid intentId, PayLinkOperations ops, CancellationToken ct) =>
            await ops.StatusAsync(token, intentId, ct) is { } status ? Results.Ok(status) : Results.NotFound());

        pub.MapPost("/{token}/stop", async (string token, PayLinkOperations ops, CancellationToken ct) =>
            await ops.StopAsync(token, ct) ? Results.NoContent() : Results.NotFound(new { code = "PayLink.NotFound", message = gone }));
    }

    private static string ClientIp(HttpContext http)
    {
        var forwarded = http.Request.Headers["X-Forwarded-For"].ToString();
        return !string.IsNullOrWhiteSpace(forwarded) ? forwarded.Split(',')[0].Trim() : http.Connection.RemoteIpAddress?.ToString() ?? "127.0.0.1";
    }
}
