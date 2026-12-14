using System.Text.Json;
using EduPlatform.Shared.Contracts.Events;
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

/// <summary>
/// Plan 2.6a: card payments on the site's own iyzico/PayTR account, through the shared payment service (28.11.2026).
/// The provider keys live there; Site Takip keeps the commission rule, the minimum, the settlement account and the debts.
/// The amount is always computed here; the verified result arrives as <see cref="PaymentCheckoutCompletedV1"/>.
/// </summary>
public sealed class CardPaymentOperations(
    SiteManagementDbContext db,
    ChargeOperations charges,
    IPaymentService payments,
    TimeProvider timeProvider)
{
    private DateTimeOffset Now => timeProvider.GetUtcNow();

    public async Task<CardSettingsDto> GetSettingsAsync(Guid propertyId, CancellationToken ct)
    {
        var s = await db.PropertyCardSettings.AsNoTracking().FirstOrDefaultAsync(x => x.PropertyId == propertyId, ct);
        var account = await payments.GetAccountAsync(propertyId, ct);
        return new CardSettingsDto(account.Provider, s?.IsEnabled == true && account.Enabled, account.TestMode, account.MerchantIdOrApiKey, account.HasSecret,
            account.HasSalt, s?.CommissionPercent ?? 0, s?.PassCommissionToResident ?? false, s?.MinAmountMinorUnits ?? 100, s?.SettlementAccountId, s?.UpdatedAtUtc);
    }

    public async Task<CardSettingsDto> UpdateSettingsAsync(Guid propertyId, UpdateCardSettingsRequest req, Guid actor, CancellationToken ct)
    {
        var provider = req.ProviderKey?.Trim().ToLowerInvariant();
        if (provider is not ("iyzico" or "paytr")) throw new FinanceRuleException("Card.Provider", "Sağlayıcı iyzico ya da PayTR olmalıdır.");
        if (req.CommissionPercent is < 0 or >= 20) throw new FinanceRuleException("Card.Commission", "Komisyon oranı %0 ile %20 arasında olmalıdır.");
        if (req.MinAmountMinorUnits < 100) throw new FinanceRuleException("Card.Min", "En düşük tutar 1 TL'den az olamaz.");
        if (req.SettlementAccountId is { } accountId && !await db.FinancialAccounts.AnyAsync(a => a.Id == accountId && a.PropertyId == propertyId && a.AccountType == AccountType.Bank, ct))
            throw new FinanceRuleException("Card.Account", "Tahsilatın düşeceği hesap sitenin banka hesabı olmalıdır.");
        if (req.IsEnabled && req.SettlementAccountId is null)
            throw new FinanceRuleException("Card.Incomplete", "Kartla ödemeyi açmak için sağlayıcı bilgileri ve tahsilat hesabı eksiksiz olmalıdır.");

        // The keys go to the payment service (encrypted there); it refuses to switch on an incomplete account.
        try
        {
            await payments.SaveAccountAsync(propertyId, new PaymentAccountUpdate(provider, req.IsEnabled, req.TestMode, req.MerchantIdOrApiKey, req.Secret, req.Salt), ct);
        }
        catch (FinanceRuleException ex) when (ex.Code == "Payment.Incomplete")
        {
            throw new FinanceRuleException("Card.Incomplete", "Kartla ödemeyi açmak için sağlayıcı bilgileri ve tahsilat hesabı eksiksiz olmalıdır.");
        }

        var s = await db.PropertyCardSettings.FirstOrDefaultAsync(x => x.PropertyId == propertyId, ct);
        if (s is null) { s = new PropertyCardSettings { Id = Guid.NewGuid(), PropertyId = propertyId }; db.PropertyCardSettings.Add(s); }
        s.CommissionPercent = req.CommissionPercent;
        s.PassCommissionToResident = req.PassCommissionToResident;
        s.MinAmountMinorUnits = req.MinAmountMinorUnits;
        s.SettlementAccountId = req.SettlementAccountId;
        s.IsEnabled = req.IsEnabled;
        s.UpdatedByUserId = actor;
        s.UpdatedAtUtc = Now;
        db.AuditLogEntries.Add(new AuditLogEntry
        {
            Id = Guid.NewGuid(), PropertyId = propertyId, ActorUserId = actor, Action = "CardSettingsUpdated", EntityType = nameof(PropertyCardSettings),
            EntityId = s.Id.ToString(), CreatedAtUtc = Now,
            DetailsJson = JsonSerializer.Serialize(new { provider, s.IsEnabled, req.TestMode, s.CommissionPercent, s.PassCommissionToResident, secretChanged = !string.IsNullOrWhiteSpace(req.Secret) })
        });
        await db.SaveChangesAsync(ct);
        return await GetSettingsAsync(propertyId, ct);
    }

    /// <summary>The local switch only; starting a payment also needs the payment service's account to be on.</summary>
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

    public async Task<CardPaymentStartDto> StartAsync(Guid propertyId, Guid userId, StartCardPaymentRequest req, CardBuyer buyer, string webBase, CancellationToken ct)
    {
        var mine = await db.UnitOccupancies.AsNoTracking().Where(o => o.PropertyId == propertyId && o.UnitId == req.UnitId && o.IdentityUserId == userId)
            .Select(o => o.Id).ToListAsync(ct);
        return await StartForAsync(propertyId, req.UnitId, mine, req.ChargeIds, userId, buyer,
            id => $"{webBase.TrimEnd('/')}/panel/odeme-sonuc?odeme={id}", ct);
    }

    /// <summary>
    /// The open card-payable charges of <paramref name="occupancyIds"/> in one unit, paid in one checkout. 14.12.2026: also
    /// started from a resident's personal payment link, with no signed-in payer.
    /// </summary>
    public async Task<CardPaymentStartDto> StartForAsync(Guid propertyId, Guid unitId, IReadOnlyCollection<Guid> occupancyIds, IReadOnlyList<Guid>? chargeIds,
        Guid? payerUserId, CardBuyer buyer, Func<Guid, string> returnUrl, CancellationToken ct)
    {
        var s = await db.PropertyCardSettings.AsNoTracking().FirstOrDefaultAsync(x => x.PropertyId == propertyId && x.IsEnabled, ct)
            ?? throw new FinanceRuleException("Card.Disabled", "Bu sitede kartla ödeme açık değil.");
        var mine = occupancyIds.ToList();
        var req = new StartCardPaymentRequest(unitId, chargeIds);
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
            Id = Guid.NewGuid(), PropertyId = propertyId, UnitId = req.UnitId, ProviderKey = "pending", AmountMinorUnits = principal,
            CommissionMinorUnits = commission, TotalMinorUnits = total, ChargeIdsJson = JsonSerializer.Serialize(payable.Select(c => c.Id)),
            PayerUserId = payerUserId, Currency = "TRY", Status = PaymentIntentStatus.Pending, CreatedAtUtc = Now
        };
        db.PaymentIntents.Add(intent);
        await db.SaveChangesAsync(ct);

        var property = await db.Properties.AsNoTracking().FirstAsync(p => p.Id == propertyId, ct);
        PaymentCheckout checkout;
        try
        {
            checkout = await payments.StartAsync(propertyId, intent.Id, total, $"{property.Name} aidat ödemesi",
                new PaymentBuyer(buyer.Name, buyer.Surname, buyer.Email, buyer.Phone, buyer.Ip, property.City, property.Address ?? property.Name),
                returnUrl(intent.Id), ct);
        }
        catch (FinanceRuleException ex)
        {
            intent.Status = PaymentIntentStatus.Failed;
            intent.FailureReason = ex.Message;
            intent.CompletedAtUtc = Now;
            await db.SaveChangesAsync(ct);
            throw new FinanceRuleException(ex.Code == "Payment.Disabled" ? "Card.Disabled" : "Card.StartFailed", ex.Message);
        }
        intent.ProviderKey = checkout.Provider;
        intent.ProviderToken = checkout.Id.ToString();
        await db.SaveChangesAsync(ct);
        return new CardPaymentStartDto(intent.Id, checkout.Provider, principal, commission, total, checkout.CheckoutUrl!);
    }

    /// <summary>
    /// The payment service's verified result. Applied once even when the event comes twice or the result page asks at the
    /// same time; the paid amount must be the intent's total.
    /// </summary>
    public async Task<PaymentIntentStatus?> ApplyResultAsync(PaymentCheckoutCompletedV1 result, CancellationToken ct)
    {
        if (result.App != PaymentServiceClient.App || !Guid.TryParse(result.Reference, out var intentId) || !Guid.TryParse(result.OwnerId, out var propertyId)) return null;
        var intent = await db.PaymentIntents.FirstOrDefaultAsync(i => i.Id == intentId && i.PropertyId == propertyId, ct);
        if (intent is null) return null;
        if (intent.Status != PaymentIntentStatus.Pending) return intent.Status;
        var s = await db.PropertyCardSettings.AsNoTracking().FirstOrDefaultAsync(x => x.PropertyId == intent.PropertyId, ct);

        db.PaymentWebhookLogs.Add(new PaymentWebhookLog
        {
            Id = Guid.NewGuid(), ProviderKey = result.Provider, ExternalEventId = intent.Id.ToString("N"), PaymentIntentId = intent.Id,
            Status = result.Succeeded ? "Succeeded" : "Failed", ProcessedAtUtc = Now
        });
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateException) { return PaymentIntentStatus.Succeeded; } // applied by a parallel delivery

        if (!result.Succeeded || result.PaidMinorUnits != intent.TotalMinorUnits || s?.SettlementAccountId is null)
        {
            intent.Status = PaymentIntentStatus.Failed;
            intent.FailureReason = !result.Succeeded ? result.FailureReason ?? "Ödeme başarısız."
                : s?.SettlementAccountId is null ? "Tahsilat hesabı tanımlı değil." : "Ödenen tutar beklenenle eşleşmiyor.";
            intent.CompletedAtUtc = Now;
            await db.SaveChangesAsync(ct);
            return intent.Status;
        }

        var payerOccupancies = await db.UnitOccupancies.AsNoTracking()
            .Where(o => o.UnitId == intent.UnitId && o.IdentityUserId == intent.PayerUserId).Select(o => o.Id).ToListAsync(ct);
        var payment = await charges.RecordPaymentAsync(intent.PropertyId, new RecordPaymentRequest(intent.UnitId, s.SettlementAccountId.Value,
                PaymentMethod.OnlineCard, intent.AmountMinorUnits, DateOnly.FromDateTime(Now.UtcDateTime),
                $"Kartla ödeme ({result.Provider}, {result.ExternalReference})", JsonSerializer.Deserialize<List<Guid>>(intent.ChargeIdsJson)),
            intent.PayerUserId ?? Guid.Empty, ct, payerOccupancies);

        if (!s.PassCommissionToResident && intent.CommissionMinorUnits > 0)
        {
            var entry = new LedgerEntry
            {
                Id = Guid.NewGuid(), PropertyId = intent.PropertyId, FinancialAccountId = s.SettlementAccountId, EntryType = LedgerEntryType.ExpenseDebit,
                AmountMinorUnits = intent.CommissionMinorUnits, Currency = "TRY", EntryDate = DateOnly.FromDateTime(Now.UtcDateTime),
                Description = $"Kart komisyonu ({result.Provider})", CreatedByUserId = Guid.Empty, CreatedAtUtc = Now
            };
            db.LedgerEntries.Add(entry);
            db.ExpenseRecords.Add(new ExpenseRecord
            {
                Id = Guid.NewGuid(), PropertyId = intent.PropertyId, FinancialAccountId = s.SettlementAccountId.Value, LedgerEntryId = entry.Id,
                Category = "Banka ve POS masrafı", Title = $"Kart komisyonu — makbuz {payment.ReceiptNumber}", VendorName = result.Provider,
                AmountMinorUnits = intent.CommissionMinorUnits, ExpenseDate = entry.EntryDate, HasDocument = false,
                NoDocumentReason = "Sağlayıcı komisyonu (otomatik).", CreatedByUserId = Guid.Empty, CreatedAtUtc = Now
            });
        }

        intent.Status = PaymentIntentStatus.Succeeded;
        intent.PaymentLedgerEntryId = payment.LedgerEntryId;
        intent.ExternalReference = result.ExternalReference;
        intent.CompletedAtUtc = Now;
        await db.SaveChangesAsync(ct);
        return intent.Status;
    }

    /// <summary>The result page asks; a payment still pending here is looked up at the payment service in case its event is late.</summary>
    public async Task<CardPaymentStatusDto?> GetStatusAsync(Guid propertyId, Guid intentId, Guid userId, bool seesAll, CancellationToken ct)
    {
        var pending = await db.PaymentIntents.AsNoTracking()
            .Where(i => i.Id == intentId && i.PropertyId == propertyId && (seesAll || i.PayerUserId == userId) && i.Status == PaymentIntentStatus.Pending)
            .Select(i => i.ProviderToken).FirstOrDefaultAsync(ct);
        if (Guid.TryParse(pending, out var checkoutId))
        {
            try
            {
                if (await payments.GetCheckoutAsync(checkoutId, ct) is { Status: 2 or 3 } done)
                    await ApplyResultAsync(new PaymentCheckoutCompletedV1(done.Id, PaymentServiceClient.App, propertyId.ToString(), done.Reference, done.Status == 2,
                        done.AmountMinorUnits, done.PaidMinorUnits, done.Provider, done.ExternalReference, done.FailureReason, Now), ct);
            }
            catch (FinanceRuleException) { /* the service is unreachable: the stored status is shown */ }
            db.ChangeTracker.Clear();
        }
        return await db.PaymentIntents.AsNoTracking().Where(i => i.Id == intentId && i.PropertyId == propertyId && (seesAll || i.PayerUserId == userId))
            .Select(i => new CardPaymentStatusDto(i.Id, i.Status, i.TotalMinorUnits,
                db.LedgerEntries.Where(e => e.Id == i.PaymentLedgerEntryId).Select(e => e.ReceiptNumber).FirstOrDefault(), i.FailureReason))
            .FirstOrDefaultAsync(ct);
    }
}
