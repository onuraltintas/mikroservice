using System.Collections.Concurrent;
using Payment.Domain;
using SiteManagement.Application.Charges;
using SiteManagement.Infrastructure.Payments;

namespace SiteManagement.IntegrationTests;

/// <summary>The shared payment service as Site Takip sees it; statements are read with the real shared parser.</summary>
public sealed class FakePaymentService : IPaymentService
{
    private readonly ConcurrentDictionary<Guid, PaymentAccount> _accounts = new();
    private readonly ConcurrentDictionary<Guid, PaymentCheckout> _checkouts = new();
    public ConcurrentBag<(Guid PropertyId, string Secret)> SecretsReceived { get; } = [];

    public Task<PaymentAccount> GetAccountAsync(Guid propertyId, CancellationToken ct) =>
        Task.FromResult(_accounts.GetValueOrDefault(propertyId) ?? new PaymentAccount("iyzico", false, true, null, false, false));

    public Task<PaymentAccount> SaveAccountAsync(Guid propertyId, PaymentAccountUpdate update, CancellationToken ct)
    {
        var old = _accounts.GetValueOrDefault(propertyId);
        var same = old?.Provider == update.Provider;
        var account = new PaymentAccount(update.Provider, update.Enabled, update.TestMode, update.MerchantIdOrApiKey ?? old?.MerchantIdOrApiKey,
            !string.IsNullOrWhiteSpace(update.Secret) || (same && old!.HasSecret), !string.IsNullOrWhiteSpace(update.Salt) || (same && old!.HasSalt));
        if (account.Enabled && (account.MerchantIdOrApiKey is null || !account.HasSecret || (account.Provider == "paytr" && !account.HasSalt)))
            throw new FinanceRuleException("Payment.Incomplete", "Kartla ödemeyi açmak için sağlayıcı bilgileri eksiksiz olmalıdır.");
        if (!string.IsNullOrWhiteSpace(update.Secret)) SecretsReceived.Add((propertyId, update.Secret));
        _accounts[propertyId] = account;
        return Task.FromResult(account);
    }

    public Task<PaymentCheckout> StartAsync(Guid propertyId, Guid reference, long amountMinorUnits, string description, PaymentBuyer buyer, string returnUrl, CancellationToken ct)
    {
        if (_accounts.GetValueOrDefault(propertyId) is not { Enabled: true } account) throw new FinanceRuleException("Payment.Disabled", "Kartla ödeme açık değil.");
        var existing = _checkouts.Values.FirstOrDefault(c => c.Reference == reference.ToString());
        if (existing is not null) return Task.FromResult(existing);
        var checkout = new PaymentCheckout(Guid.NewGuid(), reference.ToString(), account.Provider, 1, amountMinorUnits, 0,
            account.Provider == "paytr" ? "https://www.paytr.com/odeme/guvenli/tok123" : "https://sandbox-cpp.iyzipay.com?token=tok", null, null);
        _checkouts[checkout.Id] = checkout;
        return Task.FromResult(checkout);
    }

    public Task<PaymentCheckout?> GetCheckoutAsync(Guid checkoutId, CancellationToken ct) => Task.FromResult(_checkouts.GetValueOrDefault(checkoutId));

    /// <summary>What the provider's verified callback does in the real service.</summary>
    public PaymentCheckout Complete(Guid checkoutId, long paid, bool succeeded = true)
    {
        var c = _checkouts[checkoutId];
        var ok = succeeded && paid == c.AmountMinorUnits;
        return _checkouts[checkoutId] = c with { Status = ok ? 2 : 3, PaidMinorUnits = paid, ExternalReference = "ext-" + checkoutId.ToString("N")[..6],
            FailureReason = ok ? null : succeeded ? "Ödenen tutar beklenenle eşleşmiyor." : "Kart reddedildi." };
    }

    public Task<IReadOnlyList<StatementFileLine>> ParseStatementAsync(string fileName, byte[] content, string codePrefix, CancellationToken ct)
    {
        try
        {
            IReadOnlyList<StatementFileLine> lines = StatementParser.Parse(fileName, content)
                .Select(l => new StatementFileLine(l.Index, l.Date, l.IsIncoming, l.AmountMinorUnits, l.Description, l.Counterparty, l.Iban, l.BalanceMinorUnits,
                    l.Reference, l.Key, PaymentCodes.Find($"{l.Description} {l.Reference}", codePrefix))).ToList();
            return Task.FromResult(lines);
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException or FormatException or DocumentFormat.OpenXml.Packaging.OpenXmlPackageException)
        {
            throw new FinanceRuleException("Statement.Format", "Ekstre dosyası okunamadı.");
        }
    }
}
