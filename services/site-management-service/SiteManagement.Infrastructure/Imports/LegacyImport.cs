using System.Globalization;
using Microsoft.EntityFrameworkCore;
using SiteManagement.Application;
using SiteManagement.Domain;
using SiteManagement.Infrastructure.Charges;

namespace SiteManagement.Infrastructure.Imports;

/// <summary>
/// 14.12.2026: moves a site's history from the old desktop program into Site Takip once. Everything is written the way the
/// panel writes it (charges with their ledger debit, payments with their allocations, muaf rows as cancelled charges with a
/// reversal, expenses with their ledger entry), but no notification, SMS, late fee or receipt number comes of it. A dry run
/// does the same work in a transaction and rolls it back, so its report is exactly what the real run will write.
/// The site must have no residents and no financial records yet; the import therefore runs once.
/// </summary>
public sealed class LegacyImport(SiteManagementDbContext db, ChargeOperations charges, TimeProvider time)
{
    private const string Origin = "Eski programdan";
    private static readonly CultureInfo Tr = CultureInfo.GetCultureInfo("tr-TR");
    private static readonly string[] Months = ["OCAK", "ŞUBAT", "MART", "NİSAN", "MAYIS", "HAZİRAN", "TEMMUZ", "AĞUSTOS", "EYLÜL", "EKİM", "KASIM", "ARALIK"];

    private DateTimeOffset Now => time.GetUtcNow();

    public async Task<LegacyImportReport> RunAsync(Guid propertyId, LegacyImportRequest request, Guid actor, CancellationToken ct)
    {
        var package = request.Package ?? throw new LegacyImportException("Legacy.Package", "Aktarım dosyası boş.");
        var options = request.Options ?? throw new LegacyImportException("Legacy.Options", "Aktarım seçenekleri eksik.");
        await CheckPreconditionsAsync(propertyId, options, ct);

        await using var tx = db.Database.IsRelational() ? await db.Database.BeginTransactionAsync(ct) : null;
        var report = await ImportAsync(propertyId, package, options, actor, ct);
        if (tx is not null)
        {
            if (options.DryRun) await tx.RollbackAsync(ct);
            else await tx.CommitAsync(ct);
        }
        db.ChangeTracker.Clear();
        return report;
    }

    public async Task<LegacyImportTarget?> TargetAsync(Guid propertyId, CancellationToken ct)
    {
        if (!await db.Properties.AnyAsync(p => p.Id == propertyId, ct)) return null;
        var accounts = await db.FinancialAccounts.AsNoTracking().Where(a => a.PropertyId == propertyId && a.IsActive)
            .OrderByDescending(a => a.AccountType).ThenBy(a => a.Name).Select(a => new LegacyTargetAccount(a.Id, a.Name, a.AccountType)).ToListAsync(ct);
        var blocks = await db.Blocks.AsNoTracking().Where(b => b.PropertyId == propertyId).OrderBy(b => b.CreatedAtUtc).ToListAsync(ct);
        var units = await db.Units.AsNoTracking().Where(u => u.PropertyId == propertyId).Select(u => new { u.BlockId, u.UnitNumber }).ToListAsync(ct);
        return new LegacyImportTarget(accounts,
            blocks.Select(b => new LegacyTargetBlock(b.Name, units.Where(u => u.BlockId == b.Id).Select(u => u.UnitNumber).Order(NaturalComparer.Instance).ToList())).ToList(),
            await UsedAsync(propertyId, ct));
    }

    private async Task<List<string>> UsedAsync(Guid propertyId, CancellationToken ct)
    {
        var used = new List<string>();
        if (await db.UnitOccupancies.AnyAsync(o => o.PropertyId == propertyId, ct)) used.Add("sakin kaydı");
        if (await db.Charges.AnyAsync(c => c.PropertyId == propertyId, ct)) used.Add("borç");
        if (await db.LedgerEntries.AnyAsync(e => e.PropertyId == propertyId, ct)) used.Add("hesap hareketi");
        if (await db.ExpenseRecords.AnyAsync(e => e.PropertyId == propertyId, ct)) used.Add("gider");
        if (await db.PeriodLocks.AnyAsync(l => l.PropertyId == propertyId, ct)) used.Add("dönem kilidi");
        return used;
    }

    private async Task CheckPreconditionsAsync(Guid propertyId, LegacyImportOptions options, CancellationToken ct)
    {
        if (!await db.Properties.AnyAsync(p => p.Id == propertyId, ct))
            throw new LegacyImportException("Legacy.Property", "Site bulunamadı.");
        if (!await db.FinancialAccounts.AnyAsync(a => a.Id == options.FinancialAccountId && a.PropertyId == propertyId && a.IsActive, ct))
            throw new LegacyImportException("Legacy.Account", "Seçilen hesap bu sitede yok ya da kapalı.");
        if (options.PaymentMethod is not (PaymentMethod.ManualCash or PaymentMethod.ManualBankTransfer))
            throw new LegacyImportException("Legacy.Method", "Ödeme yöntemi elden ya da havale olmalıdır.");
        var used = await UsedAsync(propertyId, ct);
        if (used.Count > 0)
            throw new LegacyImportException("Legacy.NotEmpty",
                $"Aktarım yalnız boş bir siteye yapılır; bu sitede {string.Join(", ", used)} var.");
    }

    private async Task<LegacyImportReport> ImportAsync(Guid propertyId, LegacyPackage package, LegacyImportOptions options, Guid actor, CancellationToken ct)
    {
        var warnings = new List<string>();
        var errors = new List<string>();

        // ---- Units: "H" + 5 → the site's "H Blok" / "H-5"; units the site lacks are created only when listed.
        var blocks = await db.Blocks.Where(b => b.PropertyId == propertyId).ToListAsync(ct);
        var siteUnits = await db.Units.Where(u => u.PropertyId == propertyId).ToListAsync(ct);
        var unitMap = new Dictionary<int, Unit>();
        int matched = 0, created = 0;
        foreach (var old in package.Units)
        {
            var blockName = options.BlockNames.TryGetValue(old.Block, out var mapped) ? mapped : old.Block;
            var block = blocks.FirstOrDefault(b => string.Equals(b.Name, blockName, StringComparison.OrdinalIgnoreCase));
            if (block is null) { errors.Add($"{old.Block} bloğu sitede yok (\"{blockName}\")."); continue; }
            var number = $"{old.Block}-{old.Number}";
            var unit = siteUnits.FirstOrDefault(u => u.BlockId == block.Id && string.Equals(u.UnitNumber, number, StringComparison.OrdinalIgnoreCase));
            if (unit is not null) { unitMap[old.Id] = unit; matched++; continue; }
            var extra = options.NewUnits?.FirstOrDefault(n => n.Block == old.Block && n.Number == old.Number);
            if (extra is null) { errors.Add($"{number} sitede yok ve eklenecekler listesinde de yok."); continue; }
            unit = new Unit
            {
                Id = Guid.NewGuid(), PropertyId = propertyId, BlockId = block.Id, UnitNumber = number, FloorNumber = old.Floor,
                UnitType = extra.UnitType, IsActive = true, CreatedAtUtc = Now
            };
            db.Units.Add(unit);
            siteUnits.Add(unit);
            unitMap[old.Id] = unit;
            created++;
        }

        // ---- Charge types: Aidat → AIDAT, Yakıt → ISINMA; any other name gets its own type.
        await charges.EnsureDefaultTypesAsync(propertyId, ct);
        var types = await db.ChargeTypes.Where(t => t.PropertyId == propertyId).ToListAsync(ct);
        var typeMap = new Dictionary<int, ChargeType>();
        var typesCreated = 0;
        foreach (var old in package.IncomeTypes)
        {
            var key = Fold(old.Name);
            var type = key switch
            {
                "aidat" => types.FirstOrDefault(t => t.Code == "AIDAT"),
                "yakit" or "isinma" or "dogalgaz" => types.FirstOrDefault(t => t.Code == "ISINMA"),
                _ => null
            } ?? types.FirstOrDefault(t => Fold(t.Name) == key);
            if (type is null)
            {
                type = new ChargeType
                {
                    Id = Guid.NewGuid(), PropertyId = propertyId, Code = CodeFor(old.Name, types), Name = Clip(old.Name.Trim(), 80),
                    Color = "#64748B", Assignment = ChargeAssignment.TenantFirst, LateFeeApplies = false, CardPayable = true,
                    IsActive = true, SortOrder = 10 + typesCreated, CreatedAtUtc = Now
                };
                db.ChargeTypes.Add(type);
                types.Add(type);
                typesCreated++;
            }
            typeMap[old.Id] = type;
        }

        // ---- People: one resident record each; a tenant's owner (when the sheet names one) is added beside.
        var incomesByPerson = package.Incomes.GroupBy(i => i.PersonId).ToDictionary(g => g.Key, g => g.ToList());
        // 14.12.2026: a person may carry their own start and end dates (a unit that changed hands); rows the old program never
        // had come with negative ids. Owners named on tenant rows are created once per unit and name.
        var personMap = new Dictionary<int, UnitOccupancy>();
        var byUnit = new Dictionary<Guid, List<UnitOccupancy>>();
        var occupancies = 0;
        var today = DateOnly.FromDateTime(Now.UtcDateTime);
        void Track(UnitOccupancy o)
        {
            db.UnitOccupancies.Add(o);
            if (!byUnit.TryGetValue(o.UnitId, out var list)) byUnit[o.UnitId] = list = [];
            list.Add(o);
            occupancies++;
        }
        var ownerRows = new List<(Unit Unit, LegacyPerson Person, DateOnly Since)>();
        foreach (var person in package.People.OrderBy(p => p.Id < 0 ? 1 : 0).ThenBy(p => Math.Abs(p.Id)))
        {
            if (!unitMap.TryGetValue(person.UnitId, out var unit)) { errors.Add($"Kişi {person.Id}: dairesi bulunamadı."); continue; }
            if (string.IsNullOrWhiteSpace(person.FullName)) { errors.Add($"Kişi {person.Id}: adı boş."); continue; }
            var rows = incomesByPerson.GetValueOrDefault(person.Id) ?? [];
            var first = rows.Count > 0 ? DateOnly.FromDateTime(rows.Min(r => r.DebtDate)) : (DateOnly?)null;
            var since = person.StartDate ?? new[] { person.CreatedAt is { Year: >= 2000 } c ? DateOnly.FromDateTime(c) : (DateOnly?)null, first }.Where(d => d is not null).Min()
                ?? DateOnly.FromDateTime(package.ExportedAtUtc.UtcDateTime);
            if (person.EndDate is { } endAt && endAt < since) { errors.Add($"Kişi {person.Id}: bitiş tarihi başlangıçtan önce."); continue; }
            var moved = Fold(person.Status ?? "") is "tasindi" or "ayrildi" or "cikti";
            var role = Fold(person.Role ?? "") is "kiraci" ? OccupancyRole.Tenant : OccupancyRole.Owner;
            var occupancy = new UnitOccupancy
            {
                Id = Guid.NewGuid(), PropertyId = propertyId, UnitId = unit.Id, Role = role, FullName = Clip(person.FullName.Trim(), 160),
                PhoneNumber = Phone(person.Phone) ?? Phone(person.Phone2), Email = Clip(person.Email?.Trim(), 160), StartDate = since,
                IsActive = true, CreatedAtUtc = Now
            };
            if (person.EndDate is { } end)
            {
                occupancy.EndDate = end;
                occupancy.IsActive = end >= today;
            }
            else if (moved)
            {
                var last = rows.Count > 0 ? DateOnly.FromDateTime(rows.Max(r => r.DebtDate)) : since;
                occupancy.EndDate = last < since ? since : last;
                occupancy.IsActive = false;
            }
            Track(occupancy);
            personMap[person.Id] = occupancy;
            if (role == OccupancyRole.Tenant && !string.IsNullOrWhiteSpace(person.OwnerName)) ownerRows.Add((unit, person, since));
        }
        foreach (var (unit, person, since) in ownerRows)
        {
            var name = Clip(person.OwnerName!.Trim(), 160);
            var existing = (byUnit.GetValueOrDefault(unit.Id) ?? []).FirstOrDefault(o => o.Role == OccupancyRole.Owner && Fold(o.FullName) == Fold(name));
            if (existing is not null)
            {
                if (since < existing.StartDate) existing.StartDate = since;
                existing.PhoneNumber ??= Phone(person.OwnerPhone);
                continue;
            }
            Track(new UnitOccupancy
            {
                Id = Guid.NewGuid(), PropertyId = propertyId, UnitId = unit.Id, Role = OccupancyRole.Owner,
                FullName = name, PhoneNumber = Phone(person.OwnerPhone), StartDate = since, IsActive = true, CreatedAtUtc = Now
            });
        }

        // A charge for a period after its person's end date goes to whoever was in the unit then: tenant first, else owner.
        UnitOccupancy Debtor(UnitOccupancy original, string period)
        {
            var start = DateOnly.ParseExact(period + "-01", "yyyy-MM-dd", CultureInfo.InvariantCulture);
            if (original.EndDate is not { } end || start <= end) return original;
            var next = (byUnit.GetValueOrDefault(original.UnitId) ?? [])
                .Where(o => o.StartDate <= start && (o.EndDate is null || o.EndDate >= start))
                .OrderBy(o => o.Role == OccupancyRole.Tenant ? 0 : 1).ThenBy(o => o.StartDate).FirstOrDefault();
            return next ?? original;
        }

        if (errors.Count > 0)
            throw new LegacyImportException("Legacy.Mapping", "Aktarım dosyası siteyle eşleşmedi; hiçbir şey yazılmadı.", errors);
        await db.SaveChangesAsync(ct);

        // ---- Charges and payments. One published batch per charge type and period, as a charge run would make.
        var batches = new Dictionary<(Guid Type, string Period), ChargeBatch>();
        int reassigned = 0, chargeCount = 0, exemptCount = 0, paymentCount = 0, noPayDate = 0, badPeriod = 0, zeroDebt = 0;
        long charged = 0, exempt = 0, paid = 0;
        foreach (var row in package.Incomes.OrderBy(r => r.DebtDate).ThenBy(r => r.Id))
        {
            if (!personMap.TryGetValue(row.PersonId, out var owner0)) throw new LegacyImportException("Legacy.Person", $"Gelir {row.Id}: kişisi yok.");
            if (!typeMap.TryGetValue(row.TypeId, out var type)) throw new LegacyImportException("Legacy.Type", $"Gelir {row.Id}: türü yok.");
            var debt = Minor(row.Debt);
            var amountPaid = Math.Max(0, Minor(row.Paid));
            var isExempt = Fold(row.Status ?? "") == "muaf";
            var entryDate = DateOnly.FromDateTime(row.DebtDate);
            var period = Period(row.Year, row.Month) ?? $"{entryDate.Year:D4}-{entryDate.Month:D2}";
            if (Period(row.Year, row.Month) is null) badPeriod++;
            var periodLabel = PeriodLabel(period);
            var occupancy = Debtor(owner0, period);
            if (occupancy != owner0) reassigned++;

            Charge? charge = null;
            if (debt > 0)
            {
                if (!batches.TryGetValue((type.Id, period), out var batch))
                {
                    var start = DateOnly.ParseExact(period + "-01", "yyyy-MM-dd", CultureInfo.InvariantCulture);
                    batch = new ChargeBatch
                    {
                        Id = Guid.NewGuid(), PropertyId = propertyId, Kind = ChargeBatchKind.Bulk, Status = ChargeBatchStatus.Published,
                        ChargeTypeId = type.Id, Period = period, Description = Clip($"{Origin}: {type.Name} {periodLabel}", 320),
                        Method = DistributionMethod.FixedPerUnit, EntryDate = start, DueDate = DateOnly.FromDateTime(row.DueDate),
                        CreatedByUserId = actor, CreatedAtUtc = Now, PublishedAtUtc = Now
                    };
                    db.ChargeBatches.Add(batch);
                    batches[(type.Id, period)] = batch;
                }
                var due = DateOnly.FromDateTime(row.DueDate);
                if (due > batch.DueDate) batch.DueDate = due;
                batch.TotalMinorUnits += debt;
                batch.LineCount++;

                var description = Clip($"{type.Name} {periodLabel}", 320);
                var debit = new LedgerEntry
                {
                    Id = Guid.NewGuid(), PropertyId = propertyId, UnitId = occupancy.UnitId, UnitOccupancyId = occupancy.Id,
                    EntryType = LedgerEntryType.AssessmentDebit, ChargeScope = ChargeScope.Operating, AmountMinorUnits = debt, Currency = "TRY",
                    EntryDate = entryDate, DueDate = due, Description = description, CreatedByUserId = actor, CreatedAtUtc = Now
                };
                db.LedgerEntries.Add(debit);
                charge = new Charge
                {
                    Id = Guid.NewGuid(), PropertyId = propertyId, BatchId = batch.Id, UnitId = occupancy.UnitId, UnitOccupancyId = occupancy.Id,
                    DebtorRole = occupancy.Role, DebtorName = occupancy.FullName, ChargeTypeId = type.Id, Period = period, Description = description,
                    AmountMinorUnits = debt, EntryDate = entryDate, DueDate = due, Status = ChargeStatus.Open, LedgerEntryId = debit.Id,
                    CreatedByUserId = actor, CreatedAtUtc = Now
                };
                db.Charges.Add(charge);
                chargeCount++;

                if (isExempt)
                {
                    // Muaf in the old program: kept in the history as a cancelled charge, never owed.
                    db.LedgerEntries.Add(new LedgerEntry
                    {
                        Id = Guid.NewGuid(), PropertyId = propertyId, UnitId = charge.UnitId, UnitOccupancyId = charge.UnitOccupancyId,
                        EntryType = LedgerEntryType.Reversal, ChargeScope = ChargeScope.Operating, AmountMinorUnits = -debt, Currency = "TRY",
                        EntryDate = entryDate, Description = Clip($"İptal (eski programda muaf): {description}", 320), ReversalOfEntryId = debit.Id,
                        CreatedByUserId = actor, CreatedAtUtc = Now
                    });
                    charge.Status = ChargeStatus.Cancelled;
                    charge.CancelledAtUtc = Now;
                    exemptCount++;
                    exempt += debt;
                }
                else charged += debt;
            }
            else if (amountPaid > 0) zeroDebt++;

            if (amountPaid > 0)
            {
                var payDate = row.PaidDate is { Year: > 1900 } p ? DateOnly.FromDateTime(p) : entryDate;
                if (row.PaidDate is not { Year: > 1900 }) noPayDate++;
                var payment = new LedgerEntry
                {
                    Id = Guid.NewGuid(), PropertyId = propertyId, UnitId = occupancy.UnitId, UnitOccupancyId = occupancy.Id,
                    FinancialAccountId = options.FinancialAccountId, EntryType = LedgerEntryType.PaymentCredit, PaymentMethod = options.PaymentMethod,
                    AmountMinorUnits = amountPaid, Currency = "TRY", EntryDate = payDate,
                    Description = Clip($"{Origin}: {type.Name} {periodLabel}", 320), CreatedByUserId = actor, CreatedAtUtc = Now
                };
                db.LedgerEntries.Add(payment);
                paymentCount++;
                paid += amountPaid;
                if (charge is { Status: not ChargeStatus.Cancelled })
                {
                    var used = Math.Min(amountPaid, debt);
                    charge.PaidMinorUnits = used;
                    charge.Status = used >= debt ? ChargeStatus.Paid : ChargeStatus.PartiallyPaid;
                    db.PaymentAllocations.Add(new PaymentAllocation
                    {
                        Id = Guid.NewGuid(), PropertyId = propertyId, PaymentLedgerEntryId = payment.Id, ChargeId = charge.Id,
                        AmountMinorUnits = used, AllocatedOn = payDate, CreatedAtUtc = Now
                    });
                }
            }
        }
        await db.SaveChangesAsync(ct);

        // An overpayment is the unit's credit (avans); like after any charge run it closes the unit's open charges, oldest first.
        foreach (var unitId in unitMap.Values.Select(u => u.Id).Distinct())
            await charges.ApplyCreditAsync(propertyId, unitId, actor, ct);

        // ---- Expenses: what was paid, on the day it was paid, from the chosen account.
        var expenseTypes = package.ExpenseTypes.ToDictionary(t => t.Id);
        int expenseCount = 0, expenseDiffers = 0;
        long expenses = 0;
        foreach (var row in package.Expenses.OrderBy(e => e.DebtDate).ThenBy(e => e.Id))
        {
            if (!expenseTypes.TryGetValue(row.TypeId, out var type)) throw new LegacyImportException("Legacy.ExpenseType", $"Gider {row.Id}: türü yok.");
            var amount = Minor(row.Paid > 0 ? row.Paid : row.Amount);
            if (amount <= 0) { warnings.Add($"Gider {row.Id}: tutarı sıfır, aktarılmadı."); continue; }
            if (Minor(row.Paid) != Minor(row.Amount)) expenseDiffers++;
            var date = DateOnly.FromDateTime(row.PaidDate is { Year: > 1900 } p ? p : row.DebtDate);
            var category = Clip(type.Name.Trim(), 80);
            var title = Clip(string.IsNullOrWhiteSpace(row.Title) ? type.Name.Trim() : row.Title.Trim(), 180);
            var ledger = new LedgerEntry
            {
                Id = Guid.NewGuid(), PropertyId = propertyId, FinancialAccountId = options.FinancialAccountId, EntryType = LedgerEntryType.ExpenseDebit,
                AmountMinorUnits = amount, Currency = "TRY", EntryDate = date, Description = Clip($"{category} — {title}", 320),
                CreatedByUserId = actor, CreatedAtUtc = Now
            };
            db.LedgerEntries.Add(ledger);
            db.ExpenseRecords.Add(new ExpenseRecord
            {
                Id = Guid.NewGuid(), PropertyId = propertyId, FinancialAccountId = options.FinancialAccountId, LedgerEntryId = ledger.Id,
                Category = category, Title = title, VendorName = Clip(type.Vendor?.Trim(), 160), AmountMinorUnits = amount, ExpenseDate = date,
                HasDocument = false, NoDocumentReason = $"{Origin} aktarıldı", CreatedByUserId = actor, CreatedAtUtc = Now
            });
            expenseCount++;
            expenses += amount;
        }

        if (reassigned > 0) warnings.Add($"{reassigned} borç kaydı, kişinin bitiş tarihinden sonraki döneme ait olduğu için o tarihte dairede oturan kişiye yazıldı.");
        if (noPayDate > 0) warnings.Add($"{noPayDate} ödemenin tarihi eski programda boştu; borç tarihi kullanıldı.");
        if (badPeriod > 0) warnings.Add($"{badPeriod} kaydın dönemi okunamadı; borç tarihinin ayı kullanıldı.");
        if (zeroDebt > 0) warnings.Add($"{zeroDebt} kayıtta borç sıfırdı ama ödeme vardı; ödemeler dairenin avansına geçti.");
        if (expenseDiffers > 0) warnings.Add($"{expenseDiffers} giderde tutar ile ödenen farklıydı; ödenen tutar aktarıldı.");

        db.AuditLogEntries.Add(new AuditLogEntry
        {
            Id = Guid.NewGuid(), PropertyId = propertyId, ActorUserId = actor, Action = "LegacyImported", EntityType = "Property",
            EntityId = propertyId.ToString(), CreatedAtUtc = Now,
            DetailsJson = System.Text.Json.JsonSerializer.Serialize(new
            {
                package.Source, package.ExportedAtUtc, Units = package.Units.Count, People = package.People.Count, Incomes = package.Incomes.Count,
                Expenses = package.Expenses.Count, created, chargeCount, exemptCount, paymentCount, expenseCount
            })
        });
        await db.SaveChangesAsync(ct);

        // ---- The report, read back from what was written.
        var balances = new List<LegacyUnitBalance>();
        foreach (var unit in unitMap.Values.DistinctBy(u => u.Id).OrderBy(u => u.UnitNumber, NaturalComparer.Instance))
        {
            var rows = await db.Charges.AsNoTracking().Where(c => c.UnitId == unit.Id && c.Status != ChargeStatus.Cancelled).ToListAsync(ct);
            var credit = await charges.CreditOfUnitAsync(propertyId, unit.Id, ct);
            balances.Add(new LegacyUnitBalance(unit.UnitNumber, rows.Count, rows.Sum(c => c.AmountMinorUnits), rows.Sum(c => c.PaidMinorUnits),
                rows.Sum(c => c.AmountMinorUnits - c.PaidMinorUnits), credit));
        }

        return new LegacyImportReport(options.DryRun, matched, created, occupancies, typesCreated, chargeCount, charged, exemptCount, exempt,
            paymentCount, paid, balances.Sum(b => b.PaidMinorUnits), balances.Sum(b => b.CreditMinorUnits), balances.Sum(b => b.OpenMinorUnits),
            expenseCount, expenses, balances, warnings);
    }

    private static long Minor(decimal tl) => (long)Math.Round(tl * 100m, MidpointRounding.AwayFromZero);

    [return: System.Diagnostics.CodeAnalysis.NotNullIfNotNull(nameof(value))]
    private static string? Clip(string? value, int max) => string.IsNullOrEmpty(value) ? value : value.Length <= max ? value : value[..max];

    private static string? Phone(string? value)
    {
        var text = value?.Trim();
        return string.IsNullOrEmpty(text) ? null : Clip(text, 32);
    }

    /// <summary>Lower case, Turkish letters folded to ASCII: "Yakıt" → "yakit", "ŞUBAT" → "subat".</summary>
    internal static string Fold(string value)
    {
        var lower = value.Trim().ToLower(Tr);
        var chars = lower.Select(c => c switch { 'ı' => 'i', 'ğ' => 'g', 'ü' => 'u', 'ş' => 's', 'ö' => 'o', 'ç' => 'c', 'â' => 'a', 'î' => 'i', 'û' => 'u', _ => c });
        return new string(chars.ToArray()).Replace("̇", "");
    }

    /// <summary>"2024" + "MART" → "2024-03"; null when either cannot be read.</summary>
    internal static string? Period(string? year, string? month)
    {
        if (!int.TryParse(year?.Trim(), out var y) || y is < 2000 or > 2100) return null;
        var key = Fold(month ?? "");
        var index = Array.FindIndex(Months, m => Fold(m) == key);
        if (index < 0 && int.TryParse(key, out var number) && number is >= 1 and <= 12) index = number - 1;
        return index < 0 ? null : $"{y:D4}-{index + 1:D2}";
    }

    private static string PeriodLabel(string period)
    {
        var month = int.Parse(period[5..], CultureInfo.InvariantCulture);
        var name = Months[month - 1];
        return $"{name[0]}{name[1..].ToLower(Tr)} {period[..4]}";
    }

    private static string CodeFor(string name, IReadOnlyCollection<ChargeType> existing)
    {
        var baseCode = new string(Fold(name).ToUpperInvariant().Where(char.IsAsciiLetterOrDigit).ToArray());
        if (baseCode.Length == 0) baseCode = "ESKI";
        baseCode = baseCode.Length > 14 ? baseCode[..14] : baseCode;
        var code = baseCode;
        for (var i = 2; existing.Any(t => t.Code == code); i++) code = $"{baseCode[..Math.Min(baseCode.Length, 13)]}{i}";
        return code;
    }
}
