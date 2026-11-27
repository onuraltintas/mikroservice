using EduPlatform.Shared.Contracts.Events;
using MassTransit;
using Microsoft.EntityFrameworkCore;
using SiteManagement.Application;
using SiteManagement.Domain;

namespace SiteManagement.Infrastructure;

public sealed class LicensedPosPaymentProvider(string providerKey, string checkoutBaseUrl) : IPaymentGatewayProvider
{
    public string ProviderKey => providerKey;
    public bool SupportsOnlineCheckout => true;

    public Task<PaymentInitiationResult> InitiateAsync(PaymentInitiationRequest request, CancellationToken cancellationToken)
    {
        var extRef = $"{providerKey.ToUpperInvariant()}-{Guid.NewGuid():N}"[..20];
        var checkoutUrl = $"{checkoutBaseUrl.TrimEnd('/')}/checkout/{extRef}";
        return Task.FromResult(new PaymentInitiationResult(true, ProviderKey, extRef, checkoutUrl, null));
    }
}

public sealed class Mt940BankFeedProvider : IBankFeedProvider
{
    public string ProviderKey => "mt940";
    public bool SupportsAutomaticSync => true;

    public async Task<IReadOnlyList<BankFeedLineDto>> ParseOrFetchAsync(Stream? statementStream, string? fileName, CancellationToken cancellationToken)
    {
        if (statementStream is null) return [];
        using var reader = new StreamReader(statementStream, leaveOpen: true);
        var content = await reader.ReadToEndAsync(cancellationToken);
        return Mt940Parser.Parse(content);
    }
}

public interface ISiteManagementPhase4Operations
{
    Task<OnlinePaymentInitiateResponse> InitiateOnlinePaymentAsync(Guid propertyId, OnlinePaymentInitiateRequest req, Guid actorUserId, CancellationToken ct);
    Task<(bool Accepted, bool AlreadyProcessed, string Message)> ProcessPaymentWebhookAsync(string providerKey, PaymentWebhookPayload payload, CancellationToken ct);
    Task<ImportBankStatementResult> ImportMt940StatementAsync(Guid propertyId, Guid financialAccountId, string fileName, string mt940Content, Guid actorUserId, CancellationToken ct);
    Task<DueReminderRunResult> RunDueRemindersAsync(Guid propertyId, DateOnly asOfDate, CancellationToken ct);
}

public sealed class SiteManagementPhase4Operations(
    SiteManagementDbContext db,
    IEnumerable<IPaymentGatewayProvider> paymentProviders,
    IPublishEndpoint publishEndpoint,
    TimeProvider timeProvider) : ISiteManagementPhase4Operations
{
    public async Task<OnlinePaymentInitiateResponse> InitiateOnlinePaymentAsync(
        Guid propertyId, OnlinePaymentInitiateRequest req, Guid actorUserId, CancellationToken ct)
    {
        var provider = paymentProviders.FirstOrDefault(p =>
            p.ProviderKey.Equals(req.ProviderKey, StringComparison.OrdinalIgnoreCase))
            ?? paymentProviders.First(p => p.ProviderKey == "manual");

        var commission = PaymentSecurityHelper.CalculateCommissionMinorUnits(
            req.PrincipalMinorUnits, req.CommissionPercent, req.PassCommissionToResident);
        var total = req.PrincipalMinorUnits + commission;

        var init = await provider.InitiateAsync(new PaymentInitiationRequest(
            propertyId, req.UnitId, null, total, "TRY", req.Description), ct);

        var now = timeProvider.GetUtcNow();
        var intent = new PaymentIntent
        {
            Id = Guid.NewGuid(),
            PropertyId = propertyId,
            UnitId = req.UnitId,
            ProviderKey = provider.ProviderKey,
            ExternalReference = init.ExternalReference,
            AmountMinorUnits = req.PrincipalMinorUnits,
            Currency = "TRY",
            Status = PaymentIntentStatus.Pending,
            CreatedAtUtc = now
        };
        db.PaymentIntents.Add(intent);

        db.AuditLogEntries.Add(new AuditLogEntry
        {
            Id = Guid.NewGuid(),
            PropertyId = propertyId,
            ActorUserId = actorUserId,
            Action = $"OnlinePaymentInitiated:{provider.ProviderKey}",
            EntityType = nameof(PaymentIntent),
            EntityId = intent.Id.ToString(),
            CreatedAtUtc = now
        });

        await db.SaveChangesAsync(ct);

        return new OnlinePaymentInitiateResponse(
            intent.Id, provider.ProviderKey, req.PrincipalMinorUnits, commission, total,
            init.RedirectUrl, init.ExternalReference ?? "");
    }

    public async Task<(bool Accepted, bool AlreadyProcessed, string Message)> ProcessPaymentWebhookAsync(
        string providerKey, PaymentWebhookPayload payload, CancellationToken ct)
    {
        var already = await db.PaymentWebhookLogs.AnyAsync(
            x => x.ProviderKey == providerKey && x.ExternalEventId == payload.ExternalEventId, ct);
        if (already)
            return (true, true, "Webhook daha önce işlendi (idempotent).");

        var intent = await db.PaymentIntents.FirstOrDefaultAsync(x => x.Id == payload.PaymentIntentId, ct);
        if (intent is null)
            return (false, false, "PaymentIntent bulunamadı.");

        var now = timeProvider.GetUtcNow();
        db.PaymentWebhookLogs.Add(new PaymentWebhookLog
        {
            Id = Guid.NewGuid(),
            ProviderKey = providerKey,
            ExternalEventId = payload.ExternalEventId,
            PaymentIntentId = intent.Id,
            Status = payload.Status,
            ProcessedAtUtc = now
        });

        if (payload.Status.Equals("Succeeded", StringComparison.OrdinalIgnoreCase) && intent.Status != PaymentIntentStatus.Succeeded)
        {
            intent.Status = PaymentIntentStatus.Succeeded;
            intent.CompletedAtUtc = now;

            var defaultBank = await db.FinancialAccounts
                .Where(a => a.PropertyId == intent.PropertyId && a.IsActive)
                .OrderByDescending(a => a.AccountType == AccountType.Bank)
                .FirstOrDefaultAsync(ct);

            db.LedgerEntries.Add(new LedgerEntry
            {
                Id = Guid.NewGuid(),
                PropertyId = intent.PropertyId,
                UnitId = intent.UnitId,
                UnitOccupancyId = intent.UnitOccupancyId,
                FinancialAccountId = defaultBank?.Id,
                EntryType = LedgerEntryType.PaymentCredit,
                PaymentMethod = PaymentMethod.OnlineCard,
                AmountMinorUnits = intent.AmountMinorUnits,
                Currency = intent.Currency,
                EntryDate = DateOnly.FromDateTime(now.UtcDateTime),
                Description = $"Online Kart Tahsilatı ({providerKey.ToUpperInvariant()} · Ref: {intent.ExternalReference})",
                CreatedByUserId = Guid.Empty,
                CreatedAtUtc = now
            });

            db.AuditLogEntries.Add(new AuditLogEntry
            {
                Id = Guid.NewGuid(),
                PropertyId = intent.PropertyId,
                ActorUserId = Guid.Empty,
                Action = $"OnlinePaymentSettled:{providerKey}",
                EntityType = nameof(PaymentIntent),
                EntityId = intent.Id.ToString(),
                CreatedAtUtc = now
            });

            await publishEndpoint.Publish(new SiteManagementOnlinePaymentSucceededEvent(
                intent.PropertyId, intent.UnitId, intent.Id, intent.AmountMinorUnits, providerKey, now), ct);
        }
        else if (payload.Status.Equals("Failed", StringComparison.OrdinalIgnoreCase))
        {
            intent.Status = PaymentIntentStatus.Failed;
        }

        await db.SaveChangesAsync(ct);
        return (true, false, "Webhook başarıyla işlendi.");
    }

    public async Task<ImportBankStatementResult> ImportMt940StatementAsync(
        Guid propertyId, Guid financialAccountId, string fileName, string mt940Content, Guid actorUserId, CancellationToken ct)
    {
        var parsed = Mt940Parser.Parse(mt940Content);
        var existingHashes = (await db.BankStatementLines.AsNoTracking()
            .Where(x => x.PropertyId == propertyId)
            .Select(x => x.ExternalTransactionHash)
            .ToListAsync(ct))
            .ToHashSet(StringComparer.Ordinal);

        var now = timeProvider.GetUtcNow();
        var import = new BankStatementImport
        {
            Id = Guid.NewGuid(),
            PropertyId = propertyId,
            FinancialAccountId = financialAccountId,
            SourceFileName = string.IsNullOrWhiteSpace(fileName) ? "ekstre.sta" : fileName.Trim(),
            ProviderKey = "mt940",
            UploadedByUserId = actorUserId,
            UploadedAtUtc = now
        };
        db.BankStatementImports.Add(import);

        var skipped = 0;
        var preview = new List<BankStatementLinePreviewDto>();

        foreach (var line in parsed)
        {
            if (!existingHashes.Add(line.ExternalTransactionHash))
            {
                skipped++;
                continue;
            }

            var direction = line.IsIncoming ? BankLineDirection.IncomingCredit : BankLineDirection.OutgoingDebit;
            var suggestedCategory = direction == BankLineDirection.OutgoingDebit
                ? BankStatementCsvParser.SuggestExpenseCategory(line.Description, null)
                : null;

            var entity = new BankStatementLine
            {
                Id = Guid.NewGuid(),
                ImportId = import.Id,
                PropertyId = propertyId,
                TransactionDate = line.TransactionDate,
                Direction = direction,
                AmountMinorUnits = line.AmountMinorUnits,
                Description = line.Description,
                ExternalTransactionHash = line.ExternalTransactionHash,
                MatchStatus = suggestedCategory is not null ? BankLineMatchStatus.Suggested : BankLineMatchStatus.Unmatched,
                MatchedExpenseCategory = suggestedCategory
            };
            db.BankStatementLines.Add(entity);

            preview.Add(new BankStatementLinePreviewDto(
                entity.Id, entity.TransactionDate, entity.Direction, entity.AmountMinorUnits,
                entity.Description, null, null, entity.MatchStatus, null, null, suggestedCategory));
        }

        import.TotalLineCount = preview.Count;
        await db.SaveChangesAsync(ct);
        return new ImportBankStatementResult(import.Id, preview.Count, skipped, preview);
    }

    public async Task<DueReminderRunResult> RunDueRemindersAsync(Guid propertyId, DateOnly asOfDate, CancellationToken ct)
    {
        var windowEnd = asOfDate.AddDays(3);
        var debits = await db.LedgerEntries.AsNoTracking()
            .Where(x => x.PropertyId == propertyId
                && x.EntryType == LedgerEntryType.AssessmentDebit
                && x.DueDate.HasValue
                && x.DueDate.Value <= windowEnd)
            .ToListAsync(ct);

        var debitIds = debits.Select(d => d.Id).ToList();
        var alreadySent = (await db.ReminderDispatchLogs.AsNoTracking()
            .Where(r => r.PropertyId == propertyId && debitIds.Contains(r.LedgerEntryId))
            .Select(r => new { r.LedgerEntryId, r.ReminderKind })
            .ToListAsync(ct))
            .Select(x => (x.LedgerEntryId, x.ReminderKind))
            .ToHashSet();

        var now = timeProvider.GetUtcNow();
        var dispatched = 0;
        var skipped = 0;

        foreach (var d in debits)
        {
            var due = d.DueDate!.Value;
            var kind = due < asOfDate ? "Overdue" : (due == asOfDate ? "OnDueDate" : "BeforeDue3Days");
            if (alreadySent.Contains((d.Id, kind)))
            {
                skipped++;
                continue;
            }

            db.ReminderDispatchLogs.Add(new ReminderDispatchLog
            {
                Id = Guid.NewGuid(),
                PropertyId = propertyId,
                LedgerEntryId = d.Id,
                ReminderKind = kind,
                DispatchedAtUtc = now
            });

            // KVKK uyumlu: bildirim olayında tutar veya komşu bilgisi taşınmaz
            await publishEndpoint.Publish(new SiteManagementDueReminderEvent(
                propertyId, d.UnitId, d.Id, kind, due, now), ct);
            dispatched++;
        }

        await db.SaveChangesAsync(ct);
        return new DueReminderRunResult(debits.Count, dispatched, skipped);
    }
}
