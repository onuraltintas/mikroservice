using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Billing.Application;
using Billing.Domain;
using EduPlatform.Shared.Kernel.Exceptions;
using Microsoft.Extensions.Configuration;

namespace Billing.Infrastructure;

/// <summary>Reads statements through the shared payment service (internal key), with Billing's EDU- code alphabet.</summary>
public sealed class PaymentStatementReader(HttpClient http, IConfiguration configuration) : IStatementReader
{
    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);
    private sealed record Problem(string? Code, string? Message);
    private sealed record Preview(List<List<string>> Rows, int TotalRows, StatementMapping? Suggested);
    private sealed record Line(DateTime BookedAt, decimal Amount, string Description, string? Sender, string? Reference, string? PaymentCode);
    private sealed record Read(string? Iban, List<Line> Lines);

    public async Task<StatementPreview> PreviewAsync(string fileName, byte[] content, CancellationToken cancellationToken = default)
    {
        var preview = await SendAsync<Preview>("statements/preview", new { fileName, contentBase64 = Convert.ToBase64String(content) }, cancellationToken);
        return new StatementPreview(preview.Rows, preview.TotalRows, preview.Suggested);
    }

    public async Task<ReadStatement> ReadAsync(string fileName, byte[] content, StatementMapping mapping, CancellationToken cancellationToken = default)
    {
        var read = await SendAsync<Read>("statements/read", new
        {
            fileName, contentBase64 = Convert.ToBase64String(content), mapping,
            codePrefix = BillingRules.PaymentCodePrefix.TrimEnd('-'), codeAlphabet = BillingRules.PaymentCodeAlphabet
        }, cancellationToken);
        return new ReadStatement(read.Iban, read.Lines.Select(l => new ReadStatementLine(
            new StatementLine(DateTime.SpecifyKind(l.BookedAt, DateTimeKind.Utc), l.Amount, l.Description, l.Sender, l.Reference), l.PaymentCode)).ToList());
    }

    private async Task<T> SendAsync<T>(string path, object body, CancellationToken cancellationToken)
    {
        var key = configuration["INTERNAL_SERVICE_API_KEY"] ?? configuration["Internal:ServiceApiKey"]
            ?? throw new BusinessRuleException("Billing.PaymentServiceUnavailable", "Ödeme servisi yapılandırılmamış.");
        var baseUrl = (configuration["Services:PaymentService"] ?? "http://payment-service:8080").TrimEnd('/');
        using var request = new HttpRequestMessage(HttpMethod.Post, $"{baseUrl}/api/internal/payments/{path}") { Content = JsonContent.Create(body, options: Web) };
        request.Headers.TryAddWithoutValidation("X-Internal-Service-Key", key);
        HttpResponseMessage response;
        try { response = await http.SendAsync(request, cancellationToken); }
        catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException)
        {
            throw new BusinessRuleException("Billing.PaymentServiceUnavailable", "Ekstre şu an okunamıyor (ödeme servisine ulaşılamadı); biraz sonra yeniden deneyin.");
        }
        using (response)
        {
            if (response.StatusCode == HttpStatusCode.BadRequest)
            {
                var problem = await response.Content.ReadFromJsonAsync<Problem>(Web, cancellationToken);
                throw new BusinessRuleException("Billing.StatementInvalid", problem?.Message ?? "Ekstre dosyası okunamadı.");
            }
            if (!response.IsSuccessStatusCode)
                throw new BusinessRuleException("Billing.PaymentServiceUnavailable", "Ekstre şu an okunamıyor (ödeme servisine ulaşılamadı); biraz sonra yeniden deneyin.");
            return await response.Content.ReadFromJsonAsync<T>(Web, cancellationToken)
                ?? throw new BusinessRuleException("Billing.PaymentServiceUnavailable", "Ödeme servisi boş yanıt verdi.");
        }
    }
}
