using System.Security.Claims;
using System.Text.Json;
using SiteManagement.Application;
using SiteManagement.Infrastructure;

namespace SiteManagement.API;

public static class Phase4Endpoints
{
    public static void MapPhase4Endpoints(this WebApplication app)
    {
        var api = app.MapGroup("/api/site-management/v1/properties/{propertyId:guid}")
            .RequireAuthorization("SiteManagement");

        api.MapGet("/payment-providers", (IEnumerable<IPaymentGatewayProvider> providers) =>
            Results.Ok(providers.Select(p => new
            {
                providerKey = p.ProviderKey,
                supportsOnlineCheckout = p.SupportsOnlineCheckout
            })));

        api.MapPost("/payments/online/initiate", async (
            Guid propertyId,
            OnlinePaymentInitiateRequest request,
            ClaimsPrincipal user,
            ISiteManagementPhase4Operations ops,
            CancellationToken ct) =>
        {
            if (request.PrincipalMinorUnits <= 0)
                return Results.BadRequest(new { code = "OnlinePayment.InvalidAmount", message = "Ödeme tutarı sıfırdan büyük olmalıdır." });

            var result = await ops.InitiateOnlinePaymentAsync(propertyId, request, GetUserId(user), ct);
            return Results.Ok(result);
        });

        api.MapPost("/bank-statements/import-mt940", async (
            Guid propertyId,
            Mt940ImportPayload payload,
            ClaimsPrincipal user,
            ISiteManagementPhase4Operations ops,
            CancellationToken ct) =>
        {
            if (string.IsNullOrWhiteSpace(payload.Mt940Content))
                return Results.BadRequest(new { code = "Mt940.Empty", message = "MT940 içeriği boş olamaz." });

            var result = await ops.ImportMt940StatementAsync(
                propertyId, payload.FinancialAccountId, payload.SourceFileName ?? "ekstre.sta", payload.Mt940Content, GetUserId(user), ct);
            return Results.Ok(result);
        });

        api.MapPost("/reminders/run-due-check", async (
            Guid propertyId,
            DateOnly? asOf,
            ISiteManagementPhase4Operations ops,
            CancellationToken ct) =>
        {
            var date = asOf ?? DateOnly.FromDateTime(DateTime.UtcNow);
            return Results.Ok(await ops.RunDueRemindersAsync(propertyId, date, ct));
        });

        // ---- BDDK Lisanslı Ödeme Kuruluşu Webhook Alıcısı (HMAC-SHA256 imzalı) ----
        app.MapPost("/api/site-management/v1/webhooks/payments/{providerKey}", async (
            string providerKey,
            HttpRequest httpRequest,
            IConfiguration configuration,
            ISiteManagementPhase4Operations ops,
            CancellationToken ct) =>
        {
            using var reader = new StreamReader(httpRequest.Body);
            var rawBody = await reader.ReadToEndAsync(ct);

            var secret = configuration[$"SiteManagement:Payments:{providerKey}:WebhookSecret"]
                ?? configuration["SiteManagement:Payments:DefaultWebhookSecret"];

            if (!string.IsNullOrWhiteSpace(secret))
            {
                var sig = httpRequest.Headers["X-Webhook-Signature"].ToString();
                if (!PaymentSecurityHelper.VerifyHmacSha256(rawBody, secret, sig))
                    return Results.Unauthorized();
            }

            var payload = JsonSerializer.Deserialize<PaymentWebhookPayload>(rawBody, new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
            if (payload is null || string.IsNullOrWhiteSpace(payload.ExternalEventId))
                return Results.BadRequest(new { code = "Webhook.InvalidPayload" });

            var (accepted, alreadyProcessed, message) = await ops.ProcessPaymentWebhookAsync(providerKey, payload, ct);
            return accepted
                ? Results.Ok(new { accepted, alreadyProcessed, message })
                : Results.NotFound(new { accepted, message });
        }).AllowAnonymous();
    }

    private static Guid GetUserId(ClaimsPrincipal user)
    {
        var raw = user.FindFirstValue("sub");
        return Guid.TryParse(raw, out var id) ? id : Guid.Empty;
    }

    public sealed record Mt940ImportPayload(Guid FinancialAccountId, string? SourceFileName, string Mt940Content);
}
