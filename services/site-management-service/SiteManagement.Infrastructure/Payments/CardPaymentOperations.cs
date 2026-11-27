using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using SiteManagement.Application.Charges;
using SiteManagement.Domain;
using SiteManagement.Infrastructure.Charges;

namespace SiteManagement.Infrastructure.Payments;

public sealed record CardSettingsDto(
    string ProviderKey, bool IsEnabled, bool TestMode, string? MerchantIdOrApiKey, bool HasSecret, bool HasSalt, decimal CommissionPercent,
    bool PassCommissionToResident, long MinAmountMinorUnits, Guid? SettlementAccountId, DateTimeOffset? UpdatedAtUtc);

public sealed record UpdateCardSettingsRequest(
    string ProviderKey, bool IsEnabled, bool TestMode, string? MerchantIdOrApiKey, string? Secret, string? Salt, decimal CommissionPercent,
    bool PassCommissionToResident, long MinAmountMinorUnits, Guid? SettlementAccountId);

public sealed record StartCardPaymentRequest(Guid UnitId, IReadOnlyList<Guid>? ChargeIds);

public sealed record CardPaymentStartDto(Guid IntentId, string ProviderKey, long PrincipalMinorUnits, long CommissionMinorUnits, long TotalMinorUnits, string CheckoutUrl);

public sealed record CardPaymentStatusDto(Guid IntentId, PaymentIntentStatus Status, long TotalMinorUnits, string? ReceiptNumber, string? FailureReason);

public sealed record CardBuyer(string Name, string Surname, string Email, string Phone, string Ip);

/// <summary>Plan 2.6a: card payments on the site's own iyzico/PayTR account; the amount is always computed on the server.</summary>
public sealed class CardPaymentOperations(
    SiteManagementDbContext db,
    ChargeOperations charges,
    IEnumerable<ICardGateway> gateways,
    IDataProtectionProvider protection,
    TimeProvider timeProvider)
{
    private readonly IDataProtector _protector = protection.CreateProtector("SiteManagement.CardSettings.v1");
    private DateTimeOffset Now => timeProvider.GetUtcNow();

    public async Task<CardSettingsDto> GetSettingsAsync(Guid propertyId, CancellationToken ct)
    {
        var s = await db.PropertyCardSettings.AsNoTracking().FirstOrDefaultAsync(x => x.PropertyId == propertyId, ct);
        return s is null
            ? new CardSettingsDto("iyzico", false, true, null, false, false, 0, false, 100, null, null)
            : new CardSettingsDto(s.ProviderKey, s.IsEnabled, s.TestMode, s.MerchantIdOrApiKey, s.ProtectedSecret != null, s.ProtectedSalt != null,
                s.CommissionPercent, s.PassCommissionToResident, s.MinAmountMinorUnits, s.SettlementAccountId, s.UpdatedAtUtc);
    }

    public async Task<CardSettingsDto> UpdateSettingsAsync(Guid propertyId, UpdateCardSettingsRequest req, Guid actor, CancellationToken ct)
    {
        var provider = req.ProviderKey?.Trim().ToLowerInvariant();
        if (provider is not ("iyzico" or "paytr")) throw new FinanceRuleException("Card.Provider", "Sağlayıcı iyzico ya da PayTR olmalıdır.");
        if (req.CommissionPercent is < 0 or >= 20) throw new FinanceRuleException("Card.Commission", "Komisyon oranı %0 ile %20 arasında olmalıdır.");
        if (req.MinAmountMinorUnits < 100) throw new FinanceRuleException("Card.Min", "En düşük tutar 1 TL'den az olamaz.");
        if (req.SettlementAccountId is { } accountId && !await db.FinancialAccounts.AnyAsync(a => a.Id == accountId && a.PropertyId == propertyId && a.AccountType == AccountType.Bank, ct))
            throw new FinanceRuleException("Card.Account", "Tahsilatın düşeceği hesap sitenin banka hesabı olmalıdır.");

        var s = await db.PropertyCardSettings.FirstOrDefaultAsync(x => x.PropertyId == propertyId, ct);
        if (s is null) { s = new PropertyCardSettings { Id = Guid.NewGuid(), PropertyId = propertyId }; db.PropertyCardSettings.Add(s); }
        if (s.ProviderKey != provider) { s.ProtectedSecret = null; s.ProtectedSalt = null; }
        s.ProviderKey = provider;
        s.TestMode = req.TestMode;
        s.MerchantIdOrApiKey = string.IsNullOrWhiteSpace(req.MerchantIdOrApiKey) ? s.MerchantIdOrApiKey : req.MerchantIdOrApiKey.Trim();
        if (!string.IsNullOrWhiteSpace(req.Secret)) s.ProtectedSecret = _protector.Protect(req.Secret.Trim());
        if (!string.IsNullOrWhiteSpace(req.Salt)) s.ProtectedSalt = _protector.Protect(req.Salt.Trim());
        s.CommissionPercent = req.CommissionPercent;
        s.PassCommissionToResident = req.PassCommissionToResident;
        s.MinAmountMinorUnits = req.MinAmountMinorUnits;
        s.SettlementAccountId = req.SettlementAccountId;
        s.IsEnabled = req.IsEnabled;
        if (s.IsEnabled && (string.IsNullOrWhiteSpace(s.MerchantIdOrApiKey) || s.ProtectedSecret is null || s.SettlementAccountId is null
                || (provider == "paytr" && s.ProtectedSalt is null)))
            throw new FinanceRuleException("Card.Incomplete", "Kartla ödemeyi açmak için sağlayıcı bilgileri ve tahsilat hesabı eksiksiz olmalıdır.");
        s.UpdatedByUserId = actor;
        s.UpdatedAtUtc = Now;
        db.AuditLogEntries.Add(new AuditLogEntry
        {
            Id = Guid.NewGuid(), PropertyId = propertyId, ActorUserId = actor, Action = "CardSettingsUpdated", EntityType = nameof(PropertyCardSettings),
            EntityId = s.Id.ToString(), CreatedAtUtc = Now,
            DetailsJson = JsonSerializer.Serialize(new { provider, s.IsEnabled, s.TestMode, s.CommissionPercent, s.PassCommissionToResident, secretChanged = !string.IsNullOrWhiteSpace(req.Secret) })
        });
        await db.SaveChangesAsync(ct);
        return await GetSettingsAsync(propertyId, ct);
    }

    public async Task<bool> IsEnabledAsync(Guid propertyId, CancellationToken ct) =>
        await db.PropertyCardSettings.AnyAsync(s => s.PropertyId == propertyId && s.IsEnabled, ct);

    /// <summary>Plan 2.4 example: 1.500 TL at %2,49 passed on → 1.500 / (1 − 0,0249) = 1.538,31 TL charged.</summary>
    public static (long Commission, long Total) Price(long principal, decimal percent, bool passToResident)
    {
        if (percent <= 0) return (0, principal);
        if (!passToResident) return ((long)Math.Round(principal * percent / 100m, MidpointRounding.AwayFromZero), principal);
        var total = (long)Math.Ceiling(principal / (1m - percent / 100m));
        return (total - principal, total);
    }

    public async Task<CardPaymentStartDto> StartAsync(Guid propertyId, Guid userId, StartCardPaymentRequest req, CardBuyer buyer, string callbackBase, string webBase, CancellationToken ct)
    {
        var s = await db.PropertyCardSettings.AsNoTracking().FirstOrDefaultAsync(x => x.PropertyId == propertyId && x.IsEnabled, ct)
            ?? throw new FinanceRuleException("Card.Disabled", "Bu sitede kartla ödeme açık değil.");
        var gateway = gateways.LastOrDefault(g => g.Key == s.ProviderKey) ?? throw new FinanceRuleException("Card.Provider", "Sağlayıcı kullanılamıyor.");

        var mine = await db.UnitOccupancies.AsNoTracking().Where(o => o.PropertyId == propertyId && o.UnitId == req.UnitId && o.IdentityUserId == userId)
            .Select(o => o.Id).ToListAsync(ct);
        var payable = await db.Charges.AsNoTracking()
            .Where(c => c.PropertyId == propertyId && c.UnitId == req.UnitId && c.UnitOccupancyId != null && mine.Contains(c.UnitOccupancyId.Value)
                && (c.Status == ChargeStatus.Open || c.Status == ChargeStatus.PartiallyPaid))
            .Where(c => db.ChargeTypes.Any(t => t.Id == c.ChargeTypeId && t.CardPayable))
            .Where(c => db.ChargeBatches.Any(b => b.Id == c.BatchId && b.Status == ChargeBatchStatus.Published))
            .ToListAsync(ct);
        if (req.ChargeIds is { Count: > 0 } selected) payable = payable.Where(c => selected.Contains(c.Id)).ToList();
        var principal = payable.Sum(c => c.AmountMinorUnits - c.PaidMinorUnits);
        if (principal <= 0) throw new FinanceRuleException("Card.Nothing", "Kartla ödenecek borcunuz yok.");
        if (principal < s.MinAmountMinorUnits) throw new FinanceRuleException("Card.Min", "Tutar kartla ödeme alt sınırının altında.");

        var (commission, total) = Price(principal, s.CommissionPercent, s.PassCommissionToResident);
        var intent = new PaymentIntent
        {
            Id = Guid.NewGuid(), PropertyId = propertyId, UnitId = req.UnitId, ProviderKey = s.ProviderKey, AmountMinorUnits = principal,
            CommissionMinorUnits = commission, TotalMinorUnits = total, ChargeIdsJson = JsonSerializer.Serialize(payable.Select(c => c.Id)),
            PayerUserId = userId, Currency = "TRY", Status = PaymentIntentStatus.Pending, CreatedAtUtc = Now
        };
        db.PaymentIntents.Add(intent);
        await db.SaveChangesAsync(ct);

        var property = await db.Properties.AsNoTracking().FirstAsync(p => p.Id == propertyId, ct);
        var result = await gateway.StartAsync(Credentials(s), new CardCheckoutRequest(intent.Id, total, $"{property.Name} aidat ödemesi", userId,
            buyer.Name, buyer.Surname, buyer.Email, buyer.Phone, buyer.Ip, property.City ?? "Türkiye", property.Address ?? property.Name,
            $"{callbackBase.TrimEnd('/')}/api/site-management/v1/webhooks/card/{s.ProviderKey}/{intent.Id}",
            $"{webBase.TrimEnd('/')}/panel/odeme-sonuc?odeme={intent.Id}", $"{webBase.TrimEnd('/')}/panel/odeme-sonuc?odeme={intent.Id}"), ct);
        if (!result.Ok)
        {
            intent.Status = PaymentIntentStatus.Failed;
            intent.FailureReason = result.Error;
            await db.SaveChangesAsync(ct);
            throw new FinanceRuleException("Card.StartFailed", result.Error ?? "Ödeme oturumu açılamadı.");
        }
        intent.ProviderToken = result.Token;
        intent.ExternalReference = result.Token;
        await db.SaveChangesAsync(ct);
        return new CardPaymentStartDto(intent.Id, s.ProviderKey, principal, commission, total, result.CheckoutUrl!);
    }

    /// <summary>
    /// The provider's notification: verified (iyzico by a server-side retrieve, PayTR by its hash), the paid amount must be the
    /// intent's total, and a notification is processed once even when it arrives twice at the same time.
    /// Returns null when the notification is not authentic.
    /// </summary>
    public async Task<PaymentIntentStatus?> CompleteAsync(string providerKey, Guid intentId, IReadOnlyDictionary<string, string> form, CancellationToken ct)
    {
        var intent = await db.PaymentIntents.FirstOrDefaultAsync(i => i.Id == intentId && i.ProviderKey == providerKey, ct);
        if (intent is null) return null;
        var s = await db.PropertyCardSettings.AsNoTracking().FirstOrDefaultAsync(x => x.PropertyId == intent.PropertyId, ct);
        var gateway = gateways.LastOrDefault(g => g.Key == providerKey);
        if (s is null || gateway is null || s.ProviderKey != providerKey) return null;

        var verification = await gateway.VerifyAsync(Credentials(s), intentId, form, ct);
        if (!verification.Valid) return null;
        if (intent.Status != PaymentIntentStatus.Pending) return intent.Status;

        db.PaymentWebhookLogs.Add(new PaymentWebhookLog
        {
            Id = Guid.NewGuid(), ProviderKey = providerKey, ExternalEventId = intent.Id.ToString("N"), PaymentIntentId = intent.Id,
            Status = verification.Paid ? "Succeeded" : "Failed", ProcessedAtUtc = Now
        });
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateException) { return PaymentIntentStatus.Succeeded; } // processed by a parallel notification

        if (!verification.Paid || verification.PaidMinorUnits != intent.TotalMinorUnits)
        {
            intent.Status = PaymentIntentStatus.Failed;
            intent.FailureReason = verification.Paid ? "Ödenen tutar beklenenle eşleşmiyor." : verification.Error;
            intent.CompletedAtUtc = Now;
            await db.SaveChangesAsync(ct);
            return intent.Status;
        }

        var payerOccupancies = await db.UnitOccupancies.AsNoTracking()
            .Where(o => o.UnitId == intent.UnitId && o.IdentityUserId == intent.PayerUserId).Select(o => o.Id).ToListAsync(ct);
        var payment = await charges.RecordPaymentAsync(intent.PropertyId, new RecordPaymentRequest(intent.UnitId, s.SettlementAccountId!.Value,
                PaymentMethod.OnlineCard, intent.AmountMinorUnits, DateOnly.FromDateTime(Now.UtcDateTime),
                $"Kartla ödeme ({providerKey}, {verification.ExternalReference})", JsonSerializer.Deserialize<List<Guid>>(intent.ChargeIdsJson)),
            intent.PayerUserId ?? Guid.Empty, ct, payerOccupancies);

        if (!s.PassCommissionToResident && intent.CommissionMinorUnits > 0)
        {
            var entry = new LedgerEntry
            {
                Id = Guid.NewGuid(), PropertyId = intent.PropertyId, FinancialAccountId = s.SettlementAccountId, EntryType = LedgerEntryType.ExpenseDebit,
                AmountMinorUnits = intent.CommissionMinorUnits, Currency = "TRY", EntryDate = DateOnly.FromDateTime(Now.UtcDateTime),
                Description = $"Kart komisyonu ({providerKey})", CreatedByUserId = Guid.Empty, CreatedAtUtc = Now
            };
            db.LedgerEntries.Add(entry);
            db.ExpenseRecords.Add(new ExpenseRecord
            {
                Id = Guid.NewGuid(), PropertyId = intent.PropertyId, FinancialAccountId = s.SettlementAccountId.Value, LedgerEntryId = entry.Id,
                Category = "Banka ve POS masrafı", Title = $"Kart komisyonu — makbuz {payment.ReceiptNumber}", VendorName = providerKey,
                AmountMinorUnits = intent.CommissionMinorUnits, ExpenseDate = entry.EntryDate, HasDocument = false,
                NoDocumentReason = "Sağlayıcı komisyonu (otomatik).", CreatedByUserId = Guid.Empty, CreatedAtUtc = Now
            });
        }

        intent.Status = PaymentIntentStatus.Succeeded;
        intent.PaymentLedgerEntryId = payment.LedgerEntryId;
        intent.ExternalReference = verification.ExternalReference;
        intent.CompletedAtUtc = Now;
        await db.SaveChangesAsync(ct);
        return intent.Status;
    }

    public async Task<CardPaymentStatusDto?> GetStatusAsync(Guid propertyId, Guid intentId, Guid userId, bool seesAll, CancellationToken ct) =>
        await db.PaymentIntents.AsNoTracking().Where(i => i.Id == intentId && i.PropertyId == propertyId && (seesAll || i.PayerUserId == userId))
            .Select(i => new CardPaymentStatusDto(i.Id, i.Status, i.TotalMinorUnits,
                db.LedgerEntries.Where(e => e.Id == i.PaymentLedgerEntryId).Select(e => e.ReceiptNumber).FirstOrDefault(), i.FailureReason))
            .FirstOrDefaultAsync(ct);

    public async Task<Guid?> PropertyOfIntentAsync(Guid intentId, CancellationToken ct) =>
        await db.PaymentIntents.AsNoTracking().Where(i => i.Id == intentId).Select(i => (Guid?)i.PropertyId).FirstOrDefaultAsync(ct);

    private CardCredentials Credentials(PropertyCardSettings s) => new(s.MerchantIdOrApiKey ?? "",
        s.ProtectedSecret is null ? "" : _protector.Unprotect(s.ProtectedSecret), s.ProtectedSalt is null ? null : _protector.Unprotect(s.ProtectedSalt), s.TestMode);
}
