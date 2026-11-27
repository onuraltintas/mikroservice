using System.Security.Claims;
using System.Text.Json;
using SiteManagement.Application;
using SiteManagement.API.Security;
using SiteManagement.Infrastructure;

namespace SiteManagement.API;

public static class Phase4Endpoints
{
    public static void MapPhase4Endpoints(this WebApplication app)
    {
        var api = app.MapGroup("/api/site-management/v1/properties/{propertyId:guid}")
            .RequireAuthorization("SiteManagement");
        var managers = api.MapGroup("").RequirePropertyRoles(PropertyRoleSets.Manager);
        var members = api.MapGroup("").RequirePropertyRoles(PropertyRoleSets.AnyMember);

        members.MapGet("/payment-providers", (IEnumerable<IPaymentGatewayProvider> providers) =>
            Results.Ok(providers.Select(p => new
            {
                providerKey = p.ProviderKey,
                supportsOnlineCheckout = p.SupportsOnlineCheckout
            })));

        members.MapPost("/payments/online/initiate", async (
            Guid propertyId,
            OnlinePaymentInitiateRequest request,
            ClaimsPrincipal user,
            HttpContext http,
            SiteManagementDbContext db,
            IEnumerable<IPaymentGatewayProvider> providers,
            ISiteManagementPhase4Operations ops,
            CancellationToken ct) =>
        {
            if (request.PrincipalMinorUnits <= 0)
                return Results.BadRequest(new { code = "OnlinePayment.InvalidAmount", message = "Ödeme tutarı sıfırdan büyük olmalıdır." });
            // Review K3: until a real provider (iyzico/PayTR, the site's own account) is configured, card payment is closed.
            if (!providers.Any(p => p.SupportsOnlineCheckout && p.ProviderKey.Equals(request.ProviderKey, StringComparison.OrdinalIgnoreCase)))
                return Results.Conflict(new { code = "OnlinePayment.NotAvailable", message = "Bu sitede kartla ödeme henüz açık değil." });
            if (!await PropertyAccessContext.Get(http).CanActOnUnitAsync(db, request.UnitId, ct))
                return Results.BadRequest(new { code = "OnlinePayment.UnitNotAllowed", message = "Bu daire için ödeme başlatamazsınız." });

            var result = await ops.InitiateOnlinePaymentAsync(propertyId, request, GetUserId(user), ct);
            return Results.Ok(result);
        });

        managers.MapPost("/bank-statements/import-mt940", async (
            Guid propertyId,
            Mt940ImportPayload payload,
            ClaimsPrincipal user,
            HttpContext http,
            SiteManagementDbContext db,
            ISiteManagementPhase4Operations ops,
            CancellationToken ct) =>
        {
            if (string.IsNullOrWhiteSpace(payload.Mt940Content))
                return Results.BadRequest(new { code = "Mt940.Empty", message = "MT940 içeriği boş olamaz." });
            if (!await PropertyAccessContext.Get(http).AccountBelongsAsync(db, payload.FinancialAccountId, ct))
                return Results.BadRequest(new { code = "Mt940.InvalidAccount", message = "Hesap bu siteye ait değil." });

            var result = await ops.ImportMt940StatementAsync(
                propertyId, payload.FinancialAccountId, payload.SourceFileName ?? "ekstre.sta", payload.Mt940Content, GetUserId(user), ct);
            return Results.Ok(result);
        });

        managers.MapPost("/reminders/run-due-check", async (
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

            // Review K3: fail closed. Without a configured secret no notification is accepted.
            if (string.IsNullOrWhiteSpace(secret))
                return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);

            var sig = httpRequest.Headers["X-Webhook-Signature"].ToString();
            if (!PaymentSecurityHelper.VerifyHmacSha256(rawBody, secret, sig))
                return Results.Unauthorized();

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
