using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using SiteManagement.Application.Charges;

namespace SiteManagement.Infrastructure.Payments;

/// <summary>One parsed statement line, with a key that is stable when the same file is uploaded again.</summary>
public sealed record StatementFileLine(
    int Index, DateOnly Date, bool IsIncoming, long AmountMinorUnits, string Description, string? Counterparty, string? Iban,
    long? BalanceMinorUnits, string? Reference, string Key, string? PaymentCode = null);

public sealed record PaymentAccount(string Provider, bool Enabled, bool TestMode, string? MerchantIdOrApiKey, bool HasSecret, bool HasSalt);

public sealed record PaymentAccountUpdate(string Provider, bool Enabled, bool TestMode, string? MerchantIdOrApiKey, string? Secret, string? Salt);

public sealed record PaymentBuyer(string Name, string Surname, string Email, string Phone, string Ip, string? City, string? Address);

/// <summary>Status 1 pending, 2 succeeded, 3 failed (the payment service's CheckoutStatus).</summary>
public sealed record PaymentCheckout(Guid Id, string Reference, string Provider, int Status, long AmountMinorUnits, long PaidMinorUnits,
    string? CheckoutUrl, string? ExternalReference, string? FailureReason);

/// <summary>
/// 28.11.2026: Site Takip's card payments and statement reading go through the shared payment service. Each site is an
/// owner there (its id); this product's key is "site-takip". Rule errors come back as <see cref="FinanceRuleException"/>.
/// </summary>
public interface IPaymentService
{
    Task<PaymentAccount> GetAccountAsync(Guid propertyId, CancellationToken ct);
    Task<PaymentAccount> SaveAccountAsync(Guid propertyId, PaymentAccountUpdate update, CancellationToken ct);
    Task<PaymentCheckout> StartAsync(Guid propertyId, Guid reference, long amountMinorUnits, string description, PaymentBuyer buyer, string returnUrl, CancellationToken ct);
    Task<PaymentCheckout?> GetCheckoutAsync(Guid checkoutId, CancellationToken ct);
    Task<IReadOnlyList<StatementFileLine>> ParseStatementAsync(string fileName, byte[] content, string codePrefix, CancellationToken ct);
}

public sealed class PaymentServiceClient(HttpClient http, IConfiguration configuration) : IPaymentService
{
    public const string App = "site-takip";
    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    private sealed record ParsedLines(List<StatementFileLine> Lines);
    private sealed record Problem(string? Code, string? Message);

    public async Task<PaymentAccount> GetAccountAsync(Guid propertyId, CancellationToken ct) =>
        await SendAsync<PaymentAccount>(HttpMethod.Get, $"accounts/{App}/{propertyId}", null, ct);

    public async Task<PaymentAccount> SaveAccountAsync(Guid propertyId, PaymentAccountUpdate update, CancellationToken ct) =>
        await SendAsync<PaymentAccount>(HttpMethod.Put, $"accounts/{App}/{propertyId}", update, ct);

    public async Task<PaymentCheckout> StartAsync(Guid propertyId, Guid reference, long amountMinorUnits, string description, PaymentBuyer buyer,
        string returnUrl, CancellationToken ct) =>
        await SendAsync<PaymentCheckout>(HttpMethod.Post, "checkouts", new
        {
            app = App, ownerId = propertyId.ToString(), reference = reference.ToString(), amountMinorUnits, description, buyer, returnUrl, category = "Aidat"
        }, ct);

    public async Task<PaymentCheckout?> GetCheckoutAsync(Guid checkoutId, CancellationToken ct)
    {
        try { return await SendAsync<PaymentCheckout>(HttpMethod.Get, $"checkouts/{App}/{checkoutId}", null, ct); }
        catch (FinanceRuleException ex) when (ex.Code == "Payment.NotFound") { return null; }
    }

    public async Task<IReadOnlyList<StatementFileLine>> ParseStatementAsync(string fileName, byte[] content, string codePrefix, CancellationToken ct) =>
        (await SendAsync<ParsedLines>(HttpMethod.Post, "statements/parse", new { fileName, contentBase64 = Convert.ToBase64String(content), codePrefix }, ct)).Lines;

    private async Task<T> SendAsync<T>(HttpMethod method, string path, object? body, CancellationToken ct)
    {
        var key = configuration["INTERNAL_SERVICE_API_KEY"] ?? configuration["Internal:ServiceApiKey"]
            ?? throw new FinanceRuleException("Payment.Unavailable", "Ödeme servisi yapılandırılmamış.");
        var baseUrl = (configuration["Services:PaymentService"] ?? "http://payment-service:8080").TrimEnd('/');
        using var request = new HttpRequestMessage(method, $"{baseUrl}/api/internal/payments/{path}");
        if (body is not null) request.Content = JsonContent.Create(body, options: Web);
        request.Headers.TryAddWithoutValidation("X-Internal-Service-Key", key);
        HttpResponseMessage response;
        try { response = await http.SendAsync(request, ct); }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            throw new FinanceRuleException("Payment.Unavailable", "Ödeme servisine şu an ulaşılamıyor. Biraz sonra yeniden deneyin.");
        }
        using (response)
        {
            if (response.StatusCode == HttpStatusCode.NotFound) throw new FinanceRuleException("Payment.NotFound", "Ödeme bulunamadı.");
            if (response.StatusCode == HttpStatusCode.BadRequest)
            {
                var problem = await response.Content.ReadFromJsonAsync<Problem>(Web, ct);
                throw new FinanceRuleException(problem?.Code ?? "Payment.Rejected", problem?.Message ?? "Ödeme servisi isteği reddetti.");
            }
            if (!response.IsSuccessStatusCode) throw new FinanceRuleException("Payment.Unavailable", "Ödeme servisine şu an ulaşılamıyor. Biraz sonra yeniden deneyin.");
            return await response.Content.ReadFromJsonAsync<T>(Web, ct) ?? throw new FinanceRuleException("Payment.Unavailable", "Ödeme servisi boş yanıt verdi.");
        }
    }
}
