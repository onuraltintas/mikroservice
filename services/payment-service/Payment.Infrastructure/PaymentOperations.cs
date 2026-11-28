using EduPlatform.Shared.Contracts.Events;
using MassTransit;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Payment.Domain;

namespace Payment.Infrastructure;

public sealed class PaymentRuleException(string code, string message) : Exception(message)
{
    public string Code { get; } = code;
}

public sealed record AccountView(string App, string OwnerId, string Provider, bool Enabled, bool TestMode, string? MerchantIdOrApiKey,
    bool HasSecret, bool HasSalt, DateTime? UpdatedAtUtc);

/// <summary>Secret/Salt null or empty keeps the stored value; a provider change forgets both.</summary>
public sealed record AccountUpdate(string Provider, bool Enabled, bool TestMode, string? MerchantIdOrApiKey, string? Secret, string? Salt);

public sealed record CheckoutBuyer(string Name, string Surname, string Email, string Phone, string Ip, string? City, string? Address);

public sealed record StartCheckout(string App, string OwnerId, string Reference, long AmountMinorUnits, string Description, CheckoutBuyer Buyer,
    string ReturnUrl, string? Category = null);

public sealed record CheckoutView(Guid Id, string App, string OwnerId, string Reference, string Provider, CheckoutStatus Status, long AmountMinorUnits,
    long PaidMinorUnits, string? CheckoutUrl, string? ExternalReference, string? FailureReason, DateTime CreatedAtUtc, DateTime? CompletedAtUtc);

/// <summary>
/// 28.11.2026: card payments for every product on the owner's own iyzico/PayTR account. The product has already checked
/// its user and computed the amount; it calls this through the internal key. The provider's result is verified here
/// (iyzico by a server-side retrieve, PayTR by its hash) and published once as <see cref="PaymentCheckoutCompletedV1"/>.
/// </summary>
public sealed class PaymentOperations(
    PaymentDbContext db,
    IEnumerable<ICardGateway> gateways,
    IDataProtectionProvider protection,
    IPublishEndpoint publish,
    IConfiguration configuration,
    TimeProvider clock)
{
    private readonly IDataProtector _protector = protection.CreateProtector("EduPlatform.Payment.MerchantKeys.v1");
    private DateTime Now => clock.GetUtcNow().UtcDateTime;

    public const long MinAmountMinorUnits = 100;
    public const long MaxAmountMinorUnits = 100_000_000; // 1.000.000 TL

    // ---------------- Accounts ----------------

    public async Task<AccountView> GetAccountAsync(string app, string ownerId, CancellationToken ct)
    {
        Check(app, ownerId);
        var a = await db.MerchantAccounts.AsNoTracking().FirstOrDefaultAsync(x => x.App == app && x.OwnerId == ownerId, ct);
        return a is null ? new AccountView(app, ownerId, "iyzico", false, true, null, false, false, null) : View(a);
    }

    public async Task<AccountView> SaveAccountAsync(string app, string ownerId, AccountUpdate update, CancellationToken ct)
    {
        Check(app, ownerId);
        var provider = update.Provider?.Trim().ToLowerInvariant();
        if (provider is null || !PaymentKeys.Providers.Contains(provider)) throw new PaymentRuleException("Payment.Provider", "Sağlayıcı iyzico ya da PayTR olmalıdır.");
        var a = await db.MerchantAccounts.FirstOrDefaultAsync(x => x.App == app && x.OwnerId == ownerId, ct);
        var isNew = a is null;
        a ??= new MerchantAccount { Id = Guid.NewGuid(), App = app, OwnerId = ownerId, CreatedAtUtc = Now };
        if (a.Provider != provider) { a.ProtectedSecret = null; a.ProtectedSalt = null; }
        a.Provider = provider;
        a.TestMode = update.TestMode;
        if (!string.IsNullOrWhiteSpace(update.MerchantIdOrApiKey)) a.MerchantIdOrApiKey = update.MerchantIdOrApiKey.Trim();
        if (!string.IsNullOrWhiteSpace(update.Secret)) a.ProtectedSecret = _protector.Protect(update.Secret.Trim());
        if (!string.IsNullOrWhiteSpace(update.Salt)) a.ProtectedSalt = _protector.Protect(update.Salt.Trim());
        a.Enabled = update.Enabled;
        if (a.Enabled && !a.IsComplete)
            throw new PaymentRuleException("Payment.Incomplete", "Kartla ödemeyi açmak için sağlayıcı bilgileri eksiksiz olmalıdır.");
        a.UpdatedAtUtc = Now;
        if (isNew) db.MerchantAccounts.Add(a); // only after every check, so a rejected save leaves nothing tracked
        await db.SaveChangesAsync(ct);
        return View(a);
    }

    public async Task<bool> IsEnabledAsync(string app, string ownerId, CancellationToken ct) =>
        await db.MerchantAccounts.AnyAsync(x => x.App == app && x.OwnerId == ownerId && x.Enabled, ct);

    // ---------------- Checkouts ----------------

    public async Task<CheckoutView> StartAsync(StartCheckout request, CancellationToken ct)
    {
        Check(request.App, request.OwnerId);
        if (string.IsNullOrWhiteSpace(request.Reference) || request.Reference.Length > 80) throw new PaymentRuleException("Payment.Reference", "Ödeme kimliği gerekli.");
        if (request.AmountMinorUnits is < MinAmountMinorUnits or > MaxAmountMinorUnits) throw new PaymentRuleException("Payment.Amount", "Tutar 1 TL ile 1.000.000 TL arasında olmalıdır.");
        if (!Uri.TryCreate(request.ReturnUrl, UriKind.Absolute, out var back) || back.Scheme is not ("https" or "http"))
            throw new PaymentRuleException("Payment.ReturnUrl", "Dönüş adresi geçersiz.");

        var existing = await db.Checkouts.AsNoTracking().FirstOrDefaultAsync(x => x.App == request.App && x.Reference == request.Reference, ct);
        if (existing is not null)
        {
            if (existing.OwnerId != request.OwnerId || existing.AmountMinorUnits != request.AmountMinorUnits)
                throw new PaymentRuleException("Payment.Reference", "Bu ödeme kimliği başka bir ödemede kullanılmış.");
            return View(existing);
        }

        var account = await db.MerchantAccounts.AsNoTracking().FirstOrDefaultAsync(x => x.App == request.App && x.OwnerId == request.OwnerId && x.Enabled, ct)
            ?? throw new PaymentRuleException("Payment.Disabled", "Kartla ödeme açık değil.");
        var gateway = gateways.LastOrDefault(g => g.Key == account.Provider) ?? throw new PaymentRuleException("Payment.Provider", "Sağlayıcı kullanılamıyor.");

        var checkout = new Checkout
        {
            Id = Guid.NewGuid(), App = request.App, OwnerId = request.OwnerId, Reference = request.Reference, Provider = account.Provider,
            AmountMinorUnits = request.AmountMinorUnits, Description = Cut(request.Description, 200), ReturnUrl = request.ReturnUrl, CreatedAtUtc = Now
        };
        db.Checkouts.Add(checkout);
        await db.SaveChangesAsync(ct);

        var b = request.Buyer;
        var callbackBase = PublicBase(request.App);
        var result = await gateway.StartAsync(Credentials(account), new CardCheckoutRequest(checkout.Id, checkout.AmountMinorUnits, checkout.Description,
            Guid.NewGuid(), Cut(b.Name, 60), Cut(b.Surname, 60), b.Email, b.Phone, b.Ip, b.City ?? "Türkiye", b.Address ?? "Türkiye",
            $"{callbackBase}/api/payments/callbacks/{account.Provider}/{checkout.Id}", AppendCheckout(checkout.ReturnUrl, checkout.Id),
            AppendCheckout(checkout.ReturnUrl, checkout.Id), request.Category ?? "Hizmet"), ct);
        if (!result.Ok)
        {
            checkout.Status = CheckoutStatus.Failed;
            checkout.FailureReason = Cut(result.Error ?? "Ödeme oturumu açılamadı.", 500);
            checkout.CompletedAtUtc = Now;
            await db.SaveChangesAsync(ct);
            throw new PaymentRuleException("Payment.StartFailed", checkout.FailureReason);
        }
        checkout.ProviderToken = result.Token;
        checkout.CheckoutUrl = result.CheckoutUrl;
        await db.SaveChangesAsync(ct);
        return View(checkout);
    }

    public async Task<CheckoutView?> GetAsync(string app, Guid id, CancellationToken ct) =>
        await db.Checkouts.AsNoTracking().Where(x => x.App == app && x.Id == id).Select(x => View(x)).FirstOrDefaultAsync(ct);

    /// <summary>
    /// The provider's notification. Null when it is not authentic (unknown payment, wrong provider, bad hash or a failed
    /// retrieve). A payment is completed once even when two notifications arrive together; the paid amount must be the asked one.
    /// </summary>
    public async Task<Checkout?> CompleteAsync(string provider, Guid checkoutId, IReadOnlyDictionary<string, string> form, CancellationToken ct)
    {
        var checkout = await db.Checkouts.FirstOrDefaultAsync(x => x.Id == checkoutId && x.Provider == provider, ct);
        if (checkout is null) return null;
        var account = await db.MerchantAccounts.AsNoTracking().FirstOrDefaultAsync(x => x.App == checkout.App && x.OwnerId == checkout.OwnerId, ct);
        var gateway = gateways.LastOrDefault(g => g.Key == provider);
        if (account is null || gateway is null || account.Provider != provider || !account.IsComplete) return null;

        var verification = await gateway.VerifyAsync(Credentials(account), checkoutId, form, ct);
        if (!verification.Valid) return null;
        if (checkout.Status != CheckoutStatus.Pending) return checkout;

        var paid = verification.Paid && verification.PaidMinorUnits == checkout.AmountMinorUnits;
        checkout.Status = paid ? CheckoutStatus.Succeeded : CheckoutStatus.Failed;
        checkout.PaidMinorUnits = verification.Paid ? verification.PaidMinorUnits : 0;
        checkout.ExternalReference = verification.ExternalReference;
        checkout.FailureReason = paid ? null : Cut(verification.Paid ? "Ödenen tutar beklenenle eşleşmiyor." : verification.Error ?? "Ödeme başarısız.", 500);
        checkout.CompletedAtUtc = Now;
        await publish.Publish(new PaymentCheckoutCompletedV1(checkout.Id, checkout.App, checkout.OwnerId, checkout.Reference, paid, checkout.AmountMinorUnits,
            checkout.PaidMinorUnits, provider, checkout.ExternalReference, checkout.FailureReason, new DateTimeOffset(checkout.CompletedAtUtc.Value, TimeSpan.Zero)), ct);
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateConcurrencyException)
        {
            // A parallel notification completed it (and published) first.
            db.ChangeTracker.Clear();
            return await db.Checkouts.AsNoTracking().FirstAsync(x => x.Id == checkoutId, ct);
        }
        return checkout;
    }

    // ---------------- Helpers ----------------

    public string PublicBase(string app) =>
        (configuration[$"Payments:PublicBaseUrls:{app}"] ?? configuration["Payments:PublicBaseUrl"] ?? "https://onalsitetakip.com").TrimEnd('/');

    private static string AppendCheckout(string url, Guid id) => url + (url.Contains('?') ? "&" : "?") + "checkout=" + id.ToString("D");

    private static void Check(string app, string ownerId)
    {
        if (!PaymentKeys.IsValidApp(app)) throw new PaymentRuleException("Payment.App", "Geçerli bir uygulama anahtarı gerekli.");
        if (!PaymentKeys.IsValidOwner(ownerId)) throw new PaymentRuleException("Payment.Owner", "Geçerli bir hesap sahibi gerekli.");
    }

    private CardCredentials Credentials(MerchantAccount a) => new(a.MerchantIdOrApiKey ?? "",
        a.ProtectedSecret is null ? "" : _protector.Unprotect(a.ProtectedSecret), a.ProtectedSalt is null ? null : _protector.Unprotect(a.ProtectedSalt), a.TestMode);

    private static AccountView View(MerchantAccount a) => new(a.App, a.OwnerId, a.Provider, a.Enabled, a.TestMode, a.MerchantIdOrApiKey,
        a.ProtectedSecret is not null, a.ProtectedSalt is not null, a.UpdatedAtUtc);

    private static CheckoutView View(Checkout x) => new(x.Id, x.App, x.OwnerId, x.Reference, x.Provider, x.Status, x.AmountMinorUnits, x.PaidMinorUnits,
        x.CheckoutUrl, x.ExternalReference, x.FailureReason, x.CreatedAtUtc, x.CompletedAtUtc);

    private static string Cut(string value, int max) => value.Length <= max ? value : value[..max];
}
