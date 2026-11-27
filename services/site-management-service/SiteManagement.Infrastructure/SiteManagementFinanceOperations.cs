using Microsoft.EntityFrameworkCore;
using SiteManagement.Application;
using SiteManagement.Domain;

namespace SiteManagement.Infrastructure;

public interface ISiteManagementFinanceOperations
{
    Task<AssessmentPreviewResult> PreviewAssessmentAsync(Guid propertyId, AssessmentPreviewRequest req, CancellationToken ct);
    Task<AssessmentPreviewResult> CommitAssessmentAsync(Guid propertyId, AssessmentPreviewRequest req, Guid actorUserId, CancellationToken ct);
    Task<Guid> RecordManualPaymentAsync(Guid propertyId, RecordManualPaymentRequest req, Guid actorUserId, CancellationToken ct);
    Task<Guid?> ReverseLedgerEntryAsync(Guid propertyId, Guid ledgerEntryId, string reason, Guid actorUserId, CancellationToken ct);
    Task<ExpenseListItemDto> RecordExpenseAsync(Guid propertyId, RecordExpenseRequest req, Guid actorUserId, CancellationToken ct);
    Task<IReadOnlyList<ExpenseListItemDto>> GetExpensesAsync(Guid propertyId, bool? hasDocument, string? category, DateOnly? from, DateOnly? to, CancellationToken ct);
    Task<bool> AttachExpenseDocumentFlagAsync(Guid propertyId, Guid expenseId, Guid actorUserId, CancellationToken ct);
    Task<ImportBankStatementResult> ImportBankStatementAsync(Guid propertyId, ImportBankStatementRequest req, Guid actorUserId, CancellationToken ct);
    Task<ApplyBankStatementResult> ApplyBankStatementAsync(Guid propertyId, Guid importId, ApplyBankStatementRequest req, Guid actorUserId, CancellationToken ct);
    Task<PropertyFinanceSummaryDto> GetFinanceSummaryAsync(Guid propertyId, CancellationToken ct);
}

public sealed class SiteManagementFinanceOperations(SiteManagementDbContext db, TimeProvider timeProvider) : ISiteManagementFinanceOperations
{
    public async Task<AssessmentPreviewResult> PreviewAssessmentAsync(Guid propertyId, AssessmentPreviewRequest req, CancellationToken ct)
    {
        var unitsQuery = db.Units.AsNoTracking().Where(u => u.PropertyId == propertyId && u.IsActive);
        if (req.BlockIds is { Count: > 0 })
            unitsQuery = unitsQuery.Where(u => req.BlockIds.Contains(u.BlockId));

        var units = await unitsQuery
            .Include(u => u.Block)
            .OrderBy(u => u.Block!.Name)
            .ThenBy(u => u.FloorNumber)
            .ThenBy(u => u.UnitNumber)
            .ToListAsync(ct);

        var unitIds = units.Select(u => u.Id).ToList();
        var activeOccs = await db.UnitOccupancies.AsNoTracking()
            .Where(o => o.PropertyId == propertyId && o.IsActive && unitIds.Contains(o.UnitId))
            .ToListAsync(ct);

        var occMap = activeOccs.GroupBy(o => o.UnitId).ToDictionary(g => g.Key, g => g.ToList());

        var inputs = units.Select(u =>
        {
            var uOccs = occMap.GetValueOrDefault(u.Id) ?? [];
            var owner = uOccs.FirstOrDefault(o => o.Role == OccupancyRole.Owner);
            var tenant = uOccs.FirstOrDefault(o => o.Role == OccupancyRole.Tenant);
            return new FinanceDistributionEngine.UnitWeightInput(
                u.Id, u.Block?.Name ?? "", u.UnitNumber, u.AreaSquareMeters, u.LandShareRatio,
                owner?.Id, owner?.FullName, tenant?.Id, tenant?.FullName);
        }).ToList();

        return FinanceDistributionEngine.CalculateDistribution(req.ChargeScope, req.Method, req.TotalOrPerUnitAmountMinorUnits, inputs);
    }

    public async Task<AssessmentPreviewResult> CommitAssessmentAsync(Guid propertyId, AssessmentPreviewRequest req, Guid actorUserId, CancellationToken ct)
    {
        var preview = await PreviewAssessmentAsync(propertyId, req, ct);
        if (preview.Items.Count == 0) return preview;

        var now = timeProvider.GetUtcNow();
        foreach (var item in preview.Items)
        {
            db.LedgerEntries.Add(new LedgerEntry
            {
                Id = Guid.NewGuid(),
                PropertyId = propertyId,
                UnitId = item.UnitId,
                UnitOccupancyId = item.TargetOccupancyId,
                EntryType = LedgerEntryType.AssessmentDebit,
                ChargeScope = req.ChargeScope,
                AmountMinorUnits = item.AmountMinorUnits,
                Currency = "TRY",
                EntryDate = req.EntryDate,
                DueDate = req.DueDate,
                Description = req.Description.Trim(),
                CreatedByUserId = actorUserId,
                CreatedAtUtc = now
            });
        }

        db.AuditLogEntries.Add(new AuditLogEntry
        {
            Id = Guid.NewGuid(),
            PropertyId = propertyId,
            ActorUserId = actorUserId,
            Action = "AssessmentBatchCommitted",
            EntityType = nameof(LedgerEntry),
            EntityId = $"{preview.UnitCount} units / {preview.TotalAmountMinorUnits} kurus",
            CreatedAtUtc = now
        });

        await db.SaveChangesAsync(ct);
        return preview;
    }

    public async Task<Guid> RecordManualPaymentAsync(Guid propertyId, RecordManualPaymentRequest req, Guid actorUserId, CancellationToken ct)
    {
        var now = timeProvider.GetUtcNow();
        var activeOcc = await db.UnitOccupancies.AsNoTracking()
            .Where(o => o.PropertyId == propertyId && o.UnitId == req.UnitId && o.IsActive)
            .OrderByDescending(o => o.Role == OccupancyRole.Tenant)
            .FirstOrDefaultAsync(ct);

        var entry = new LedgerEntry
        {
            Id = Guid.NewGuid(),
            PropertyId = propertyId,
            UnitId = req.UnitId,
            UnitOccupancyId = activeOcc?.Id,
            FinancialAccountId = req.FinancialAccountId,
            EntryType = LedgerEntryType.PaymentCredit,
            PaymentMethod = req.PaymentMethod,
            AmountMinorUnits = Math.Abs(req.AmountMinorUnits),
            Currency = "TRY",
            EntryDate = req.PaymentDate,
            Description = string.IsNullOrWhiteSpace(req.Description) ? "Elle Tahsilat" : req.Description.Trim(),
            CreatedByUserId = actorUserId,
            CreatedAtUtc = now
        };
        db.LedgerEntries.Add(entry);

        db.AuditLogEntries.Add(new AuditLogEntry
        {
            Id = Guid.NewGuid(),
            PropertyId = propertyId,
            ActorUserId = actorUserId,
            Action = "ManualPaymentRecorded",
            EntityType = nameof(LedgerEntry),
            EntityId = entry.Id.ToString(),
            CreatedAtUtc = now
        });

        await db.SaveChangesAsync(ct);
        return entry.Id;
    }

    public async Task<Guid?> ReverseLedgerEntryAsync(Guid propertyId, Guid ledgerEntryId, string reason, Guid actorUserId, CancellationToken ct)
    {
        var original = await db.LedgerEntries.FirstOrDefaultAsync(x => x.Id == ledgerEntryId && x.PropertyId == propertyId, ct);
        if (original is null) return null;

        var alreadyReversed = await db.LedgerEntries.AnyAsync(x => x.ReversalOfEntryId == ledgerEntryId && x.PropertyId == propertyId, ct);
        if (alreadyReversed) return null;

        var now = timeProvider.GetUtcNow();
        var reversal = new LedgerEntry
        {
            Id = Guid.NewGuid(),
            PropertyId = propertyId,
            UnitId = original.UnitId,
            UnitOccupancyId = original.UnitOccupancyId,
            FinancialAccountId = original.FinancialAccountId,
            EntryType = LedgerEntryType.Reversal,
            ChargeScope = original.ChargeScope,
            PaymentMethod = original.PaymentMethod,
            AmountMinorUnits = -original.AmountMinorUnits,
            Currency = original.Currency,
            EntryDate = DateOnly.FromDateTime(now.UtcDateTime),
            Description = $"Ters Kayıt ({reason.Trim()}): {original.Description}",
            ReversalOfEntryId = original.Id,
            CreatedByUserId = actorUserId,
            CreatedAtUtc = now
        };
        db.LedgerEntries.Add(reversal);

        db.AuditLogEntries.Add(new AuditLogEntry
        {
            Id = Guid.NewGuid(),
            PropertyId = propertyId,
            ActorUserId = actorUserId,
            Action = "LedgerEntryReversed",
            EntityType = nameof(LedgerEntry),
            EntityId = original.Id.ToString(),
            CreatedAtUtc = now
        });

        await db.SaveChangesAsync(ct);
        return reversal.Id;
    }

    public async Task<ExpenseListItemDto> RecordExpenseAsync(Guid propertyId, RecordExpenseRequest req, Guid actorUserId, CancellationToken ct)
    {
        var now = timeProvider.GetUtcNow();
        var ledger = new LedgerEntry
        {
            Id = Guid.NewGuid(),
            PropertyId = propertyId,
            FinancialAccountId = req.FinancialAccountId,
            EntryType = LedgerEntryType.ExpenseDebit,
            AmountMinorUnits = Math.Abs(req.AmountMinorUnits),
            Currency = "TRY",
            EntryDate = req.ExpenseDate,
            Description = $"{req.Category.Trim()} — {req.Title.Trim()}",
            CreatedByUserId = actorUserId,
            CreatedAtUtc = now
        };
        db.LedgerEntries.Add(ledger);

        var expense = new ExpenseRecord
        {
            Id = Guid.NewGuid(),
            PropertyId = propertyId,
            FinancialAccountId = req.FinancialAccountId,
            LedgerEntryId = ledger.Id,
            Category = req.Category.Trim(),
            Title = req.Title.Trim(),
            VendorName = req.VendorName?.Trim(),
            AmountMinorUnits = Math.Abs(req.AmountMinorUnits),
            ExpenseDate = req.ExpenseDate,
            HasDocument = req.HasDocument,
            NoDocumentReason = req.HasDocument ? null : req.NoDocumentReason?.Trim(),
            CreatedByUserId = actorUserId,
            CreatedAtUtc = now
        };
        db.ExpenseRecords.Add(expense);

        db.AuditLogEntries.Add(new AuditLogEntry
        {
            Id = Guid.NewGuid(),
            PropertyId = propertyId,
            ActorUserId = actorUserId,
            Action = req.HasDocument ? "DocumentedExpenseRecorded" : "UndocumentedExpenseRecorded",
            EntityType = nameof(ExpenseRecord),
            EntityId = expense.Id.ToString(),
            CreatedAtUtc = now
        });

        await db.SaveChangesAsync(ct);
        return new ExpenseListItemDto(
            expense.Id, expense.FinancialAccountId, expense.Category, expense.Title, expense.VendorName,
            expense.AmountMinorUnits, expense.ExpenseDate, expense.HasDocument, expense.NoDocumentReason, expense.CreatedAtUtc);
    }

    public async Task<IReadOnlyList<ExpenseListItemDto>> GetExpensesAsync(
        Guid propertyId, bool? hasDocument, string? category, DateOnly? from, DateOnly? to, CancellationToken ct)
    {
        var query = db.ExpenseRecords.AsNoTracking().Where(x => x.PropertyId == propertyId);
        if (hasDocument.HasValue) query = query.Where(x => x.HasDocument == hasDocument.Value);
        if (!string.IsNullOrWhiteSpace(category)) query = query.Where(x => x.Category == category.Trim());
        if (from.HasValue) query = query.Where(x => x.ExpenseDate >= from.Value);
        if (to.HasValue) query = query.Where(x => x.ExpenseDate <= to.Value);

        return await query
            .OrderByDescending(x => x.ExpenseDate)
            .ThenByDescending(x => x.CreatedAtUtc)
            .Select(x => new ExpenseListItemDto(
                x.Id, x.FinancialAccountId, x.Category, x.Title, x.VendorName,
                x.AmountMinorUnits, x.ExpenseDate, x.HasDocument, x.NoDocumentReason, x.CreatedAtUtc))
            .ToListAsync(ct);
    }

    public async Task<bool> AttachExpenseDocumentFlagAsync(Guid propertyId, Guid expenseId, Guid actorUserId, CancellationToken ct)
    {
        var expense = await db.ExpenseRecords.FirstOrDefaultAsync(x => x.Id == expenseId && x.PropertyId == propertyId, ct);
        if (expense is null) return false;
        expense.HasDocument = true;
        expense.NoDocumentReason = null;

        db.AuditLogEntries.Add(new AuditLogEntry
        {
            Id = Guid.NewGuid(),
            PropertyId = propertyId,
            ActorUserId = actorUserId,
            Action = "ExpenseDocumentAttached",
            EntityType = nameof(ExpenseRecord),
            EntityId = expense.Id.ToString(),
            CreatedAtUtc = timeProvider.GetUtcNow()
        });
        await db.SaveChangesAsync(ct);
        return true;
    }

    public async Task<ImportBankStatementResult> ImportBankStatementAsync(
        Guid propertyId, ImportBankStatementRequest req, Guid actorUserId, CancellationToken ct)
    {
        var parsed = BankStatementCsvParser.Parse(req.CsvContent);
        var existingHashes = (await db.BankStatementLines.AsNoTracking()
            .Where(x => x.PropertyId == propertyId)
            .Select(x => x.ExternalTransactionHash)
            .ToListAsync(ct))
            .ToHashSet(StringComparer.Ordinal);

        var rules = await db.BankMatchRules.AsNoTracking().Where(x => x.PropertyId == propertyId).ToListAsync(ct);
        var units = await db.Units.AsNoTracking().Where(x => x.PropertyId == propertyId && x.IsActive)
            .Include(x => x.Block).ToListAsync(ct);
        var occupancies = await db.UnitOccupancies.AsNoTracking().Where(x => x.PropertyId == propertyId && x.IsActive).ToListAsync(ct);

        var now = timeProvider.GetUtcNow();
        var import = new BankStatementImport
        {
            Id = Guid.NewGuid(),
            PropertyId = propertyId,
            FinancialAccountId = req.FinancialAccountId,
            SourceFileName = string.IsNullOrWhiteSpace(req.SourceFileName) ? "ekstre.csv" : req.SourceFileName.Trim(),
            ProviderKey = "statement-file",
            UploadedByUserId = actorUserId,
            UploadedAtUtc = now
        };
        db.BankStatementImports.Add(import);

        var skipped = 0;
        var previewLines = new List<BankStatementLinePreviewDto>();

        foreach (var line in parsed)
        {
            if (!existingHashes.Add(line.ExternalTransactionHash))
            {
                skipped++;
                continue;
            }

            var direction = line.IsIncoming ? BankLineDirection.IncomingCredit : BankLineDirection.OutgoingDebit;
            var haystack = $"{line.CounterpartyIban} {line.CounterpartyName} {line.Description}".ToUpperInvariant();

            Guid? suggestedUnitId = null;
            string? suggestedUnitLabel = null;
            string? suggestedCategory = null;
            var matchStatus = BankLineMatchStatus.Unmatched;

            var matchedRule = rules.FirstOrDefault(r =>
                r.Direction == direction && haystack.Contains(r.MatchPattern.ToUpperInvariant()));

            if (matchedRule is not null)
            {
                suggestedUnitId = matchedRule.TargetUnitId;
                suggestedCategory = matchedRule.TargetExpenseCategory;
                matchStatus = BankLineMatchStatus.Suggested;
            }
            else if (direction == BankLineDirection.IncomingCredit)
            {
                // Sakin adı veya daire no eşleştirme
                var occMatch = occupancies.FirstOrDefault(o =>
                    !string.IsNullOrWhiteSpace(o.FullName) && haystack.Contains(o.FullName.ToUpperInvariant()));
                if (occMatch is not null)
                {
                    suggestedUnitId = occMatch.UnitId;
                    matchStatus = BankLineMatchStatus.Suggested;
                }
                else
                {
                    var unitMatch = units.FirstOrDefault(u =>
                        haystack.Contains($"DAİRE {u.UnitNumber.ToUpperInvariant()}")
                        || haystack.Contains($"DAIRE {u.UnitNumber.ToUpperInvariant()}")
                        || haystack.Contains($"D:{u.UnitNumber.ToUpperInvariant()}"));
                    if (unitMatch is not null)
                    {
                        suggestedUnitId = unitMatch.Id;
                        matchStatus = BankLineMatchStatus.Suggested;
                    }
                }
            }
            else
            {
                suggestedCategory = BankStatementCsvParser.SuggestExpenseCategory(line.Description, line.CounterpartyName);
                matchStatus = BankLineMatchStatus.Suggested;
            }

            if (suggestedUnitId.HasValue)
            {
                var u = units.FirstOrDefault(x => x.Id == suggestedUnitId.Value);
                if (u is not null) suggestedUnitLabel = $"{u.Block?.Name}-{u.UnitNumber}";
            }

            var entity = new BankStatementLine
            {
                Id = Guid.NewGuid(),
                ImportId = import.Id,
                PropertyId = propertyId,
                TransactionDate = line.TransactionDate,
                Direction = direction,
                AmountMinorUnits = line.AmountMinorUnits,
                Description = line.Description,
                CounterpartyName = line.CounterpartyName,
                CounterpartyIban = line.CounterpartyIban,
                ExternalTransactionHash = line.ExternalTransactionHash,
                MatchStatus = matchStatus,
                MatchedUnitId = suggestedUnitId,
                MatchedExpenseCategory = suggestedCategory
            };
            db.BankStatementLines.Add(entity);

            previewLines.Add(new BankStatementLinePreviewDto(
                entity.Id, entity.TransactionDate, entity.Direction, entity.AmountMinorUnits,
                entity.Description, entity.CounterpartyName, entity.CounterpartyIban,
                entity.MatchStatus, suggestedUnitId, suggestedUnitLabel, suggestedCategory));
        }

        import.TotalLineCount = previewLines.Count;
        await db.SaveChangesAsync(ct);

        return new ImportBankStatementResult(import.Id, previewLines.Count, skipped, previewLines);
    }

    public async Task<ApplyBankStatementResult> ApplyBankStatementAsync(
        Guid propertyId, Guid importId, ApplyBankStatementRequest req, Guid actorUserId, CancellationToken ct)
    {
        var import = await db.BankStatementImports.FirstOrDefaultAsync(x => x.Id == importId && x.PropertyId == propertyId, ct);
        if (import is null) return new ApplyBankStatementResult(0, 0, 0, 0);

        var lineIds = req.Selections.Select(s => s.LineId).ToList();
        var lines = await db.BankStatementLines
            .Where(x => x.ImportId == importId && x.PropertyId == propertyId && lineIds.Contains(x.Id))
            .ToDictionaryAsync(x => x.Id, ct);

        var now = timeProvider.GetUtcNow();
        var payments = 0;
        var expenses = 0;
        var savedRules = 0;
        var ignored = 0;

        foreach (var sel in req.Selections)
        {
            if (!lines.TryGetValue(sel.LineId, out var line)) continue;
            if (line.MatchStatus == BankLineMatchStatus.Applied) continue;

            if (sel.Ignore)
            {
                line.MatchStatus = BankLineMatchStatus.Ignored;
                ignored++;
                continue;
            }

            if (line.Direction == BankLineDirection.IncomingCredit && sel.TargetUnitId.HasValue)
            {
                var ledger = new LedgerEntry
                {
                    Id = Guid.NewGuid(),
                    PropertyId = propertyId,
                    UnitId = sel.TargetUnitId.Value,
                    FinancialAccountId = import.FinancialAccountId,
                    EntryType = LedgerEntryType.PaymentCredit,
                    PaymentMethod = PaymentMethod.BankStatementAuto,
                    AmountMinorUnits = line.AmountMinorUnits,
                    Currency = "TRY",
                    EntryDate = line.TransactionDate,
                    Description = $"Ekstre Tahsilat: {line.Description}",
                    CreatedByUserId = actorUserId,
                    CreatedAtUtc = now
                };
                db.LedgerEntries.Add(ledger);
                line.MatchedUnitId = sel.TargetUnitId.Value;
                line.AppliedLedgerEntryId = ledger.Id;
                line.MatchStatus = BankLineMatchStatus.Applied;
                payments++;

                if (sel.SaveAsRule)
                {
                    var pattern = !string.IsNullOrWhiteSpace(line.CounterpartyIban)
                        ? line.CounterpartyIban
                        : (line.CounterpartyName ?? line.Description);
                    if (!string.IsNullOrWhiteSpace(pattern))
                    {
                        db.BankMatchRules.Add(new BankMatchRule
                        {
                            Id = Guid.NewGuid(),
                            PropertyId = propertyId,
                            Direction = BankLineDirection.IncomingCredit,
                            MatchPattern = pattern.Trim(),
                            TargetUnitId = sel.TargetUnitId.Value,
                            CreatedAtUtc = now
                        });
                        savedRules++;
                    }
                }
            }
            else if (line.Direction == BankLineDirection.OutgoingDebit)
            {
                var category = string.IsNullOrWhiteSpace(sel.ExpenseCategory)
                    ? (line.MatchedExpenseCategory ?? "Genel Gider")
                    : sel.ExpenseCategory.Trim();

                var ledger = new LedgerEntry
                {
                    Id = Guid.NewGuid(),
                    PropertyId = propertyId,
                    FinancialAccountId = import.FinancialAccountId,
                    EntryType = LedgerEntryType.ExpenseDebit,
                    AmountMinorUnits = line.AmountMinorUnits,
                    Currency = "TRY",
                    EntryDate = line.TransactionDate,
                    Description = $"Ekstre Harcama ({category}): {line.Description}",
                    CreatedByUserId = actorUserId,
                    CreatedAtUtc = now
                };
                db.LedgerEntries.Add(ledger);

                db.ExpenseRecords.Add(new ExpenseRecord
                {
                    Id = Guid.NewGuid(),
                    PropertyId = propertyId,
                    FinancialAccountId = import.FinancialAccountId,
                    LedgerEntryId = ledger.Id,
                    Category = category,
                    Title = line.Description.Length > 180 ? line.Description[..180] : line.Description,
                    VendorName = line.CounterpartyName,
                    AmountMinorUnits = line.AmountMinorUnits,
                    ExpenseDate = line.TransactionDate,
                    HasDocument = false,
                    NoDocumentReason = "Banka ekstresinden otomatik aktarıldı (fiş/fatura sonradan eklenebilir).",
                    CreatedByUserId = actorUserId,
                    CreatedAtUtc = now
                });

                line.MatchedExpenseCategory = category;
                line.AppliedLedgerEntryId = ledger.Id;
                line.MatchStatus = BankLineMatchStatus.Applied;
                expenses++;

                if (sel.SaveAsRule)
                {
                    var pattern = !string.IsNullOrWhiteSpace(line.CounterpartyName)
                        ? line.CounterpartyName
                        : line.Description;
                    if (!string.IsNullOrWhiteSpace(pattern))
                    {
                        db.BankMatchRules.Add(new BankMatchRule
                        {
                            Id = Guid.NewGuid(),
                            PropertyId = propertyId,
                            Direction = BankLineDirection.OutgoingDebit,
                            MatchPattern = pattern.Trim(),
                            TargetExpenseCategory = category,
                            CreatedAtUtc = now
                        });
                        savedRules++;
                    }
                }
            }
        }

        import.AppliedLineCount += payments + expenses;
        db.AuditLogEntries.Add(new AuditLogEntry
        {
            Id = Guid.NewGuid(),
            PropertyId = propertyId,
            ActorUserId = actorUserId,
            Action = "BankStatementApplied",
            EntityType = nameof(BankStatementImport),
            EntityId = import.Id.ToString(),
            CreatedAtUtc = now
        });

        await db.SaveChangesAsync(ct);
        return new ApplyBankStatementResult(payments, expenses, savedRules, ignored);
    }

    /// <summary>Plan 2.8: totals from charges and the books; reversals count against what they reverse.</summary>
    public async Task<PropertyFinanceSummaryDto> GetFinanceSummaryAsync(Guid propertyId, CancellationToken ct)
    {
        var opening = await db.FinancialAccounts.AsNoTracking()
            .Where(x => x.PropertyId == propertyId && x.IsActive)
            .SumAsync(x => (long?)x.OpeningBalanceMinorUnits, ct) ?? 0;

        var today = DateOnly.FromDateTime(timeProvider.GetUtcNow().UtcDateTime);
        var charges = db.Charges.AsNoTracking().Where(c => c.PropertyId == propertyId && c.Status != ChargeStatus.Cancelled)
            .Where(c => db.ChargeBatches.Any(b => b.Id == c.BatchId && b.Status == ChargeBatchStatus.Published));
        var assessed = await charges.SumAsync(c => (long?)c.AmountMinorUnits, ct) ?? 0;
        var paidOnCharges = await charges.SumAsync(c => (long?)c.PaidMinorUnits, ct) ?? 0;
        var overdue = await charges.Where(c => c.DueDate < today).SumAsync(c => (long?)(c.AmountMinorUnits - c.PaidMinorUnits), ct) ?? 0;

        var entries = db.LedgerEntries.AsNoTracking().Where(x => x.PropertyId == propertyId);
        var collected = await entries.Where(e => e.EntryType == LedgerEntryType.PaymentCredit
                || (e.EntryType == LedgerEntryType.Reversal && entries.Any(o => o.Id == e.ReversalOfEntryId && o.EntryType == LedgerEntryType.PaymentCredit)))
            .SumAsync(e => (long?)e.AmountMinorUnits, ct) ?? 0;
        var expenses = await entries.Where(e => e.EntryType == LedgerEntryType.ExpenseDebit
                || (e.EntryType == LedgerEntryType.Reversal && entries.Any(o => o.Id == e.ReversalOfEntryId && o.EntryType == LedgerEntryType.ExpenseDebit)))
            .SumAsync(e => (long?)e.AmountMinorUnits, ct) ?? 0;

        var cashAndBank = opening + collected - expenses;
        var rate = assessed > 0 ? Math.Round((decimal)paidOnCharges / assessed * 100m, 1) : 0m;

        var docCount = await db.ExpenseRecords.CountAsync(x => x.PropertyId == propertyId && x.HasDocument, ct);
        var undocCount = await db.ExpenseRecords.CountAsync(x => x.PropertyId == propertyId && !x.HasDocument, ct);

        return new PropertyFinanceSummaryDto(cashAndBank, assessed, collected, expenses, Math.Max(0, overdue), docCount, undocCount, rate);
    }
}
