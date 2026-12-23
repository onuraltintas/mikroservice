using Microsoft.EntityFrameworkCore;
using SiteManagement.Application;
using SiteManagement.Application.Charges;
using SiteManagement.Domain;

namespace SiteManagement.Infrastructure.Reports;

public sealed record AmountLine(string Key, string Label, long AmountMinorUnits, int Count);

public sealed record AccountMovementDto(Guid? AccountId, string Name, string? Iban, long OpeningMinorUnits, long InMinorUnits, long OutMinorUnits, long ClosingMinorUnits);

public sealed record IncomeExpenseReportDto(
    DateOnly From, DateOnly To,
    IReadOnlyList<AmountLine> Accrued, long TotalAccruedMinorUnits,
    IReadOnlyList<AmountLine> Collected, long TotalCollectedMinorUnits,
    IReadOnlyList<AmountLine> Expenses, long TotalExpenseMinorUnits,
    long NetCashMinorUnits,
    IReadOnlyList<AccountMovementDto> Accounts);

public sealed record TrialBalanceRowDto(Guid UnitId, string BlockName, string UnitNumber, string? Residents,
    long OpeningMinorUnits, long DebitMinorUnits, long CreditMinorUnits, long ClosingMinorUnits);

public sealed record TrialBalanceDto(DateOnly From, DateOnly To, IReadOnlyList<TrialBalanceRowDto> Rows,
    long OpeningMinorUnits, long DebitMinorUnits, long CreditMinorUnits, long ClosingMinorUnits);

public sealed record BudgetLineDto(BudgetLineKind Kind, string Category, long PlannedMinorUnits);

public sealed record BudgetDto(int Year, IReadOnlyList<BudgetLineDto> Lines);

public sealed record BudgetActualLineDto(BudgetLineKind Kind, string Category, string Label, long PlannedMinorUnits, long ActualMinorUnits,
    long VarianceMinorUnits, decimal? RealizedPercent);

public sealed record BudgetActualDto(int Year, DateOnly AsOf, IReadOnlyList<BudgetActualLineDto> Lines,
    long PlannedIncomeMinorUnits, long ActualIncomeMinorUnits, long PlannedExpenseMinorUnits, long ActualExpenseMinorUnits);

public sealed record ExpenseReportItemDto(Guid Id, DateOnly Date, string Category, string Title, string? Vendor, long AmountMinorUnits,
    bool HasDocument, string? NoDocumentReason, bool Reversed);

public sealed record ReversalItemDto(DateOnly Date, string Kind, string Description, long AmountMinorUnits, string? UnitLabel);

/// <summary>
/// Plan section 6: the reports a manager and the auditors (denetim kurulu) use. Everything is computed from the
/// immutable ledger and the charges, so a report for a closed period never changes.
/// </summary>
/// <summary>23.12.2026: a charge type's income: what was charged in the period and what was collected for it.</summary>
public sealed record IncomeTypeLine(string Key, string Label, long AccruedMinorUnits, long CollectedMinorUnits);

/// <summary>An expense category month by month; Months line up with <see cref="BoardReportDto.Months"/>.</summary>
public sealed record ExpenseMonthLine(string Category, IReadOnlyList<long> Months, long TotalMinorUnits);

/// <summary>
/// 23.12.2026: the income and expense report for the board and the general assembly. Collected money is split by the
/// charge type it paid (payments dated in the period); what is not yet tied to a charge (advance) is UnallocatedMinorUnits.
/// </summary>
public sealed record BoardReportDto(
    string SiteName, string? Address, DateOnly From, DateOnly To, IReadOnlyList<string> Months,
    IReadOnlyList<IncomeTypeLine> Income, long UnallocatedMinorUnits, long TotalAccruedMinorUnits, long TotalCollectedMinorUnits,
    IReadOnlyList<ExpenseMonthLine> Expenses, IReadOnlyList<long> ExpenseMonthTotals, long TotalExpenseMinorUnits,
    long NetCashMinorUnits, IReadOnlyList<AccountMovementDto> Accounts, DateTimeOffset CreatedAtUtc);

public sealed class ReportOperations(SiteManagementDbContext db, ISiteManagementPhase3Operations phase3, TimeProvider timeProvider)
{
    public static readonly Dictionary<PaymentMethod, string> MethodNames = new()
    {
        [PaymentMethod.ManualCash] = "Nakit",
        [PaymentMethod.ManualBankTransfer] = "Havale/EFT",
        [PaymentMethod.BankStatementAuto] = "Banka ekstresi",
        [PaymentMethod.OnlineCard] = "Kredi kartı"
    };

    public static void Validate(DateOnly from, DateOnly to)
    {
        if (to < from) throw new FinanceRuleException("Report.Range", "Bitiş tarihi başlangıçtan önce olamaz.");
        if (to.DayNumber - from.DayNumber > 3 * 366) throw new FinanceRuleException("Report.Range", "Rapor aralığı en çok 3 yıl olabilir.");
    }

    private sealed record Flow(Guid Id, Guid? UnitId, Guid? AccountId, LedgerEntryType Type, LedgerEntryType? BaseType, PaymentMethod? Method,
        long Amount, DateOnly Date, string Description, Guid? ReversalOf);

    /// <summary>Every ledger entry up to <paramref name="to"/>, a reversal carrying the type of the entry it reverses.</summary>
    private async Task<List<Flow>> FlowsAsync(Guid propertyId, DateOnly to, CancellationToken ct)
    {
        var entries = await db.LedgerEntries.AsNoTracking().Where(e => e.PropertyId == propertyId && e.EntryDate <= to)
            .Select(e => new { e.Id, e.UnitId, e.FinancialAccountId, e.EntryType, e.PaymentMethod, e.AmountMinorUnits, e.EntryDate, e.Description, e.ReversalOfEntryId })
            .ToListAsync(ct);
        var types = entries.ToDictionary(e => e.Id, e => e.EntryType);
        var missing = entries.Where(e => e.ReversalOfEntryId is { } r && !types.ContainsKey(r)).Select(e => e.ReversalOfEntryId!.Value).ToList();
        if (missing.Count > 0)
            foreach (var m in await db.LedgerEntries.AsNoTracking().Where(e => missing.Contains(e.Id)).Select(e => new { e.Id, e.EntryType }).ToListAsync(ct))
                types[m.Id] = m.EntryType;
        return entries.Select(e => new Flow(e.Id, e.UnitId, e.FinancialAccountId, e.EntryType,
            e.EntryType == LedgerEntryType.Reversal && e.ReversalOfEntryId is { } r ? types.GetValueOrDefault(r) : e.EntryType,
            e.PaymentMethod, e.AmountMinorUnits, e.EntryDate, e.Description, e.ReversalOfEntryId)).ToList();
    }

    private static bool IsDebit(Flow f) => f.BaseType is LedgerEntryType.AssessmentDebit or LedgerEntryType.LateFeeDebit;
    private static bool IsPayment(Flow f) => f.BaseType == LedgerEntryType.PaymentCredit;
    private static bool IsExpense(Flow f) => f.BaseType == LedgerEntryType.ExpenseDebit;

    // ---------------- Income and expense ----------------

    public async Task<IncomeExpenseReportDto> IncomeExpenseAsync(Guid propertyId, DateOnly from, DateOnly to, CancellationToken ct)
    {
        Validate(from, to);
        var typeNames = await db.ChargeTypes.AsNoTracking().Where(t => t.PropertyId == propertyId).ToDictionaryAsync(t => t.Id, t => (t.Code, t.Name), ct);
        var accrued = (await db.Charges.AsNoTracking()
                .Where(c => c.PropertyId == propertyId && c.Status != ChargeStatus.Cancelled && c.EntryDate >= from && c.EntryDate <= to)
                .Where(c => db.ChargeBatches.Any(b => b.Id == c.BatchId && b.Status == ChargeBatchStatus.Published))
                .GroupBy(c => c.ChargeTypeId).Select(g => new { g.Key, Sum = g.Sum(c => c.AmountMinorUnits), Count = g.Count() }).ToListAsync(ct))
            .Select(g =>
            {
                var (code, name) = typeNames.GetValueOrDefault(g.Key, ("?", "Diğer"));
                return new AmountLine(code, name, g.Sum, g.Count);
            }).OrderByDescending(l => l.AmountMinorUnits).ToList();

        var flows = await FlowsAsync(propertyId, to, ct);
        var inRange = flows.Where(f => f.Date >= from).ToList();
        var collected = inRange.Where(IsPayment).GroupBy(f => f.Method ?? PaymentMethod.ManualCash)
            .Select(g => new AmountLine(g.Key.ToString(), MethodNames[g.Key], g.Sum(f => f.Amount), g.Count(f => f.Type == LedgerEntryType.PaymentCredit)))
            .OrderByDescending(l => l.AmountMinorUnits).ToList();

        var categories = await ExpenseCategoriesAsync(propertyId, ct);
        var expenses = inRange.Where(IsExpense).GroupBy(f => categories.GetValueOrDefault(f.ReversalOf ?? f.Id) ?? "Diğer")
            .Select(g => new AmountLine(g.Key, g.Key, g.Sum(f => f.Amount), g.Count(f => f.Type == LedgerEntryType.ExpenseDebit)))
            .OrderByDescending(l => l.AmountMinorUnits).ToList();

        var totalCollected = collected.Sum(l => l.AmountMinorUnits);
        var totalExpense = expenses.Sum(l => l.AmountMinorUnits);
        return new IncomeExpenseReportDto(from, to, accrued, accrued.Sum(l => l.AmountMinorUnits), collected, totalCollected, expenses, totalExpense,
            totalCollected - totalExpense, await AccountsAsync(propertyId, flows, from, ct));
    }

    public async Task<BoardReportDto> BoardReportAsync(Guid propertyId, DateOnly from, DateOnly to, CancellationToken ct)
    {
        Validate(from, to);
        var ie = await IncomeExpenseAsync(propertyId, from, to, ct);
        var property = await db.Properties.AsNoTracking().FirstAsync(p => p.Id == propertyId, ct);
        var address = string.Join(", ", new[] { property.Address, property.District, property.City }.Where(s => !string.IsNullOrWhiteSpace(s)));

        // Collected per charge type: live allocations of the period's payments (a reversed payment's allocations are released).
        var typeNames = await db.ChargeTypes.AsNoTracking().Where(t => t.PropertyId == propertyId).ToDictionaryAsync(t => t.Id, t => (t.Code, t.Name), ct);
        var (start, end) = (from, to); // "from" is a query keyword below
        var paid = await (from a in db.PaymentAllocations.AsNoTracking()
                          join e in db.LedgerEntries.AsNoTracking() on a.PaymentLedgerEntryId equals e.Id
                          join c in db.Charges.AsNoTracking() on a.ChargeId equals c.Id
                          where a.PropertyId == propertyId && !a.IsReleased && e.EntryDate >= start && e.EntryDate <= end
                          group a by c.ChargeTypeId into g
                          select new { g.Key, Sum = g.Sum(x => x.AmountMinorUnits) }).ToListAsync(ct);
        var byKey = ie.Accrued.ToDictionary(l => l.Key, l => (l.Label, Accrued: l.AmountMinorUnits, Collected: 0L));
        foreach (var p in paid)
        {
            var (code, name) = typeNames.GetValueOrDefault(p.Key, ("?", "Diğer"));
            var cur = byKey.TryGetValue(code, out var known) ? known : (Label: name, Accrued: 0L, Collected: 0L);
            byKey[code] = (cur.Label, cur.Accrued, cur.Collected + p.Sum);
        }
        var income = byKey.Select(kv => new IncomeTypeLine(kv.Key, kv.Value.Label, kv.Value.Accrued, kv.Value.Collected))
            .OrderByDescending(l => l.AccruedMinorUnits).ThenByDescending(l => l.CollectedMinorUnits).ToList();
        var unallocated = Math.Max(0, ie.TotalCollectedMinorUnits - income.Sum(l => l.CollectedMinorUnits));

        var months = new List<string>();
        for (var m = new DateOnly(from.Year, from.Month, 1); m <= to; m = m.AddMonths(1)) months.Add($"{m:yyyy-MM}");
        var categories = await ExpenseCategoriesAsync(propertyId, ct);
        var flows = (await FlowsAsync(propertyId, to, ct)).Where(f => f.Date >= from && IsExpense(f)).ToList();
        var expenses = flows.GroupBy(f => categories.GetValueOrDefault(f.ReversalOf ?? f.Id) ?? "Diğer")
            .Select(g =>
            {
                var perMonth = months.Select(m => g.Where(f => $"{f.Date:yyyy-MM}" == m).Sum(f => f.Amount)).ToList();
                return new ExpenseMonthLine(g.Key, perMonth, perMonth.Sum());
            }).OrderByDescending(l => l.TotalMinorUnits).ToList();
        var monthTotals = months.Select((_, i) => expenses.Sum(e => e.Months[i])).ToList();

        return new BoardReportDto(property.Name, address.Length == 0 ? null : address, from, to, months, income, unallocated,
            ie.TotalAccruedMinorUnits, ie.TotalCollectedMinorUnits, expenses, monthTotals, ie.TotalExpenseMinorUnits, ie.NetCashMinorUnits,
            ie.Accounts, timeProvider.GetUtcNow());
    }

    private async Task<Dictionary<Guid, string>> ExpenseCategoriesAsync(Guid propertyId, CancellationToken ct) =>
        (await db.ExpenseRecords.AsNoTracking().Where(x => x.PropertyId == propertyId && x.LedgerEntryId != null)
            .Select(x => new { x.LedgerEntryId, x.Category }).ToListAsync(ct))
        .GroupBy(x => x.LedgerEntryId!.Value).ToDictionary(g => g.Key, g => g.First().Category);

    private async Task<List<AccountMovementDto>> AccountsAsync(Guid propertyId, List<Flow> flows, DateOnly from, CancellationToken ct)
    {
        var accounts = await db.FinancialAccounts.AsNoTracking().Where(a => a.PropertyId == propertyId).OrderBy(a => a.Name).ToListAsync(ct);
        static long Signed(Flow f) => IsPayment(f) ? f.Amount : IsExpense(f) ? -f.Amount : 0;
        var result = new List<AccountMovementDto>();
        foreach (var account in accounts)
        {
            var mine = flows.Where(f => f.AccountId == account.Id).ToList();
            var opening = account.OpeningBalanceMinorUnits + mine.Where(f => f.Date < from).Sum(Signed);
            var period = mine.Where(f => f.Date >= from).ToList();
            var inflow = period.Where(IsPayment).Sum(f => f.Amount);
            var outflow = period.Where(IsExpense).Sum(f => f.Amount);
            result.Add(new AccountMovementDto(account.Id, account.Name, account.Iban, opening, inflow, outflow, opening + inflow - outflow));
        }
        var loose = flows.Where(f => f.AccountId is null && (IsPayment(f) || IsExpense(f))).ToList();
        if (loose.Count > 0)
        {
            var opening = loose.Where(f => f.Date < from).Sum(Signed);
            var period = loose.Where(f => f.Date >= from).ToList();
            var inflow = period.Where(IsPayment).Sum(f => f.Amount);
            var outflow = period.Where(IsExpense).Sum(f => f.Amount);
            result.Add(new AccountMovementDto(null, "Hesabı belirtilmemiş", null, opening, inflow, outflow, opening + inflow - outflow));
        }
        return result;
    }

    // ---------------- Trial balance (mizan) ----------------

    public async Task<TrialBalanceDto> TrialBalanceAsync(Guid propertyId, DateOnly from, DateOnly to, CancellationToken ct)
    {
        Validate(from, to);
        var flows = (await FlowsAsync(propertyId, to, ct)).Where(f => f.UnitId != null && (IsDebit(f) || IsPayment(f))).ToList();
        var units = await db.Units.AsNoTracking().Where(u => u.PropertyId == propertyId)
            .Select(u => new { u.Id, Block = u.Block!.Name, u.UnitNumber, u.FloorNumber }).ToListAsync(ct);
        var residents = (await db.UnitOccupancies.AsNoTracking().Where(o => o.PropertyId == propertyId && o.IsActive)
                .Select(o => new { o.UnitId, o.FullName, o.Role }).ToListAsync(ct))
            .GroupBy(o => o.UnitId).ToDictionary(g => g.Key, g => string.Join(", ", g.OrderBy(o => o.Role).Select(o => o.FullName)));
        var byUnit = flows.GroupBy(f => f.UnitId!.Value).ToDictionary(g => g.Key, g => g.ToList());

        var rows = units.OrderBy(u => u.Block, NaturalComparer.Instance).ThenBy(u => u.FloorNumber).ThenBy(u => u.UnitNumber, NaturalComparer.Instance).Select(u =>
        {
            var list = byUnit.GetValueOrDefault(u.Id) ?? [];
            var opening = list.Where(f => f.Date < from).Sum(f => IsDebit(f) ? f.Amount : -f.Amount);
            var debit = list.Where(f => f.Date >= from && IsDebit(f)).Sum(f => f.Amount);
            var credit = list.Where(f => f.Date >= from && IsPayment(f)).Sum(f => f.Amount);
            return new TrialBalanceRowDto(u.Id, u.Block, u.UnitNumber, residents.GetValueOrDefault(u.Id), opening, debit, credit, opening + debit - credit);
        }).ToList();
        return new TrialBalanceDto(from, to, rows, rows.Sum(r => r.OpeningMinorUnits), rows.Sum(r => r.DebitMinorUnits),
            rows.Sum(r => r.CreditMinorUnits), rows.Sum(r => r.ClosingMinorUnits));
    }

    // ---------------- Budget ----------------

    public async Task<BudgetDto> GetBudgetAsync(Guid propertyId, int year, CancellationToken ct) =>
        new(year, await db.BudgetLines.AsNoTracking().Where(b => b.PropertyId == propertyId && b.Year == year)
            .OrderBy(b => b.Kind).ThenBy(b => b.Category).Select(b => new BudgetLineDto(b.Kind, b.Category, b.PlannedMinorUnits)).ToListAsync(ct));

    public async Task<BudgetDto> SetBudgetAsync(Guid propertyId, int year, IReadOnlyList<BudgetLineDto> lines, Guid actor, DateTimeOffset now, CancellationToken ct)
    {
        if (year is < 2000 or > 2100) throw new FinanceRuleException("Budget.Year", "Geçersiz yıl.");
        var clean = lines.Select(l => l with { Category = (l.Category ?? "").Trim() }).ToList();
        if (clean.Any(l => l.Category.Length is 0 or > 80 || l.PlannedMinorUnits < 0 || !Enum.IsDefined(l.Kind)))
            throw new FinanceRuleException("Budget.Line", "Her satırda tür, kategori (en çok 80 karakter) ve sıfır ya da daha büyük tutar olmalıdır.");
        if (clean.GroupBy(l => (l.Kind, l.Category.ToUpperInvariant())).Any(g => g.Count() > 1))
            throw new FinanceRuleException("Budget.Duplicate", "Aynı kategori bir kez yazılabilir.");
        if (clean.Count > 200) throw new FinanceRuleException("Budget.TooMany", "Bütçe en çok 200 satır olabilir.");

        db.BudgetLines.RemoveRange(await db.BudgetLines.Where(b => b.PropertyId == propertyId && b.Year == year).ToListAsync(ct));
        foreach (var l in clean)
            db.BudgetLines.Add(new BudgetLine { Id = Guid.NewGuid(), PropertyId = propertyId, Year = year, Kind = l.Kind, Category = l.Category, PlannedMinorUnits = l.PlannedMinorUnits, UpdatedAtUtc = now });
        db.AuditLogEntries.Add(new AuditLogEntry
        {
            Id = Guid.NewGuid(), PropertyId = propertyId, ActorUserId = actor, Action = "BudgetSet", EntityType = nameof(BudgetLine), EntityId = year.ToString(),
            CreatedAtUtc = now
        });
        await db.SaveChangesAsync(ct);
        return await GetBudgetAsync(propertyId, year, ct);
    }

    /// <summary>Income is compared on accrual (charges of the year by type code), expense on the ledger (by category).</summary>
    public async Task<BudgetActualDto> BudgetActualAsync(Guid propertyId, int year, DateOnly asOf, CancellationToken ct)
    {
        var from = new DateOnly(year, 1, 1);
        var to = new DateOnly(year, 12, 31) < asOf ? new DateOnly(year, 12, 31) : asOf;
        if (to < from) to = from;
        var report = await IncomeExpenseAsync(propertyId, from, to, ct);
        var budget = (await GetBudgetAsync(propertyId, year, ct)).Lines;
        var lines = new List<BudgetActualLineDto>();

        void Add(BudgetLineKind kind, IReadOnlyList<AmountLine> actuals)
        {
            var planned = budget.Where(b => b.Kind == kind).ToDictionary(b => b.Category.ToUpperInvariant());
            var actual = actuals.ToDictionary(a => a.Key.ToUpperInvariant());
            foreach (var key in planned.Keys.Union(actual.Keys).OrderBy(k => k))
            {
                var p = planned.GetValueOrDefault(key)?.PlannedMinorUnits ?? 0;
                var a = actual.GetValueOrDefault(key)?.AmountMinorUnits ?? 0;
                var label = actual.GetValueOrDefault(key)?.Label ?? planned[key].Category;
                lines.Add(new BudgetActualLineDto(kind, planned.GetValueOrDefault(key)?.Category ?? actual[key].Key, label, p, a, a - p,
                    p > 0 ? Math.Round(a * 100m / p, 1) : null));
            }
        }
        Add(BudgetLineKind.Income, report.Accrued);
        Add(BudgetLineKind.Expense, report.Expenses);
        return new BudgetActualDto(year, to, lines,
            lines.Where(l => l.Kind == BudgetLineKind.Income).Sum(l => l.PlannedMinorUnits), lines.Where(l => l.Kind == BudgetLineKind.Income).Sum(l => l.ActualMinorUnits),
            lines.Where(l => l.Kind == BudgetLineKind.Expense).Sum(l => l.PlannedMinorUnits), lines.Where(l => l.Kind == BudgetLineKind.Expense).Sum(l => l.ActualMinorUnits));
    }

    // ---------------- Audit report ----------------

    public async Task<AuditPack> AuditPackAsync(Guid propertyId, DateOnly from, DateOnly to, CancellationToken ct)
    {
        Validate(from, to);
        var property = await db.Properties.AsNoTracking().FirstAsync(p => p.Id == propertyId, ct);
        var address = string.Join(", ", new[] { property.Address, property.District, property.City }.Where(s => !string.IsNullOrWhiteSpace(s)));
        var hasBudget = await db.BudgetLines.AnyAsync(b => b.PropertyId == propertyId && b.Year == to.Year, ct);
        var budget = hasBudget ? await BudgetActualAsync(propertyId, to.Year, to, ct) : null;
        // Paid amounts on charges are today's, so aging is shown as of today rather than the end of the range.
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(timeProvider.GetUtcNow(), TimeZoneInfo.FindSystemTimeZoneById("Europe/Istanbul")).DateTime);
        var fromPeriod = $"{from:yyyy-MM}";
        var toPeriod = $"{to:yyyy-MM}";
        var locks = await db.PeriodLocks.AsNoTracking().Where(l => l.PropertyId == propertyId && string.Compare(l.Period, fromPeriod) >= 0 && string.Compare(l.Period, toPeriod) <= 0)
            .OrderBy(l => l.Period).Select(l => l.Period).ToListAsync(ct);
        return new AuditPack(property.Name, address.Length == 0 ? null : address, from, to, timeProvider.GetUtcNow(),
            await IncomeExpenseAsync(propertyId, from, to, ct), await TrialBalanceAsync(propertyId, from, to, ct),
            budget, await phase3.GetUnitBalancesWithAgingAsync(propertyId, today, ct),
            await ExpensesAsync(propertyId, from, to, false, ct), await ReversalsAsync(propertyId, from, to, ct), locks);
    }

    // ---------------- Excel ----------------

    public async Task<(byte[] Bytes, string FileName)> ExcelAsync(Guid propertyId, string kind, DateOnly from, DateOnly to, CancellationToken ct)
    {
        Validate(from, to);
        var span = $"{from:dd.MM.yyyy} – {to:dd.MM.yyyy}";
        var site = await db.Properties.AsNoTracking().Where(p => p.Id == propertyId).Select(p => p.Name).FirstAsync(ct);
        List<XlsxSheet> sheets;
        switch (kind)
        {
            case "gelir-gider":
            {
                var r = await IncomeExpenseAsync(propertyId, from, to, ct);
                sheets =
                [
                    new("Tahakkuk", $"{site} — Tahakkuk ({span})", ["Borç türü", "Adet", "Tutar"],
                        r.Accrued.Select(l => (IReadOnlyList<object?>)[l.Label, l.Count, l.AmountMinorUnits]).ToList(), ["Toplam", null, r.TotalAccruedMinorUnits]),
                    new("Tahsilat", $"{site} — Tahsilat ({span})", ["Yöntem", "Adet", "Tutar"],
                        r.Collected.Select(l => (IReadOnlyList<object?>)[l.Label, l.Count, l.AmountMinorUnits]).ToList(), ["Toplam", null, r.TotalCollectedMinorUnits]),
                    new("Gider", $"{site} — Gider ({span})", ["Kategori", "Adet", "Tutar"],
                        r.Expenses.Select(l => (IReadOnlyList<object?>)[l.Label, l.Count, l.AmountMinorUnits]).ToList(), ["Toplam", null, r.TotalExpenseMinorUnits]),
                    new("Hesaplar", $"{site} — Kasa ve banka ({span})", ["Hesap", "IBAN", "Dönem başı", "Giriş", "Çıkış", "Dönem sonu"],
                        r.Accounts.Select(a => (IReadOnlyList<object?>)[a.Name, a.Iban, a.OpeningMinorUnits, a.InMinorUnits, a.OutMinorUnits, a.ClosingMinorUnits]).ToList())
                ];
                break;
            }
            case "mizan":
            {
                var r = await TrialBalanceAsync(propertyId, from, to, ct);
                sheets = [new("Mizan", $"{site} — Daire mizanı ({span})", ["Blok", "Daire", "Sakin", "Devreden", "Borç", "Alacak", "Bakiye"],
                    r.Rows.Select(x => (IReadOnlyList<object?>)[x.BlockName, x.UnitNumber, x.Residents, x.OpeningMinorUnits, x.DebitMinorUnits, x.CreditMinorUnits, x.ClosingMinorUnits]).ToList(),
                    ["Toplam", null, null, r.OpeningMinorUnits, r.DebitMinorUnits, r.CreditMinorUnits, r.ClosingMinorUnits])];
                break;
            }
            case "butce":
            {
                var r = await BudgetActualAsync(propertyId, to.Year, to, ct);
                sheets = [new("Bütçe", $"{site} — {r.Year} bütçe ve gerçekleşen ({r.AsOf:dd.MM.yyyy})", ["Kalem", "Tür", "Bütçe", "Gerçekleşen", "Fark", "Gerçekleşme %"],
                    r.Lines.Select(x => (IReadOnlyList<object?>)[x.Label, x.Kind == BudgetLineKind.Income ? "Gelir" : "Gider", x.PlannedMinorUnits, x.ActualMinorUnits, x.VarianceMinorUnits, x.RealizedPercent]).ToList())];
                break;
            }
            case "yaslandirma":
            {
                var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(timeProvider.GetUtcNow(), TimeZoneInfo.FindSystemTimeZoneById("Europe/Istanbul")).DateTime);
                var r = await phase3.GetUnitBalancesWithAgingAsync(propertyId, today, ct);
                sheets = [new("Yaşlandırma", $"{site} — Borç yaşlandırma ({today:dd.MM.yyyy})", ["Blok", "Daire", "Sakin", "Tahakkuk", "Ödenen", "Bakiye", "Gecikme (gün)", "Grup"],
                    r.Select(x => (IReadOnlyList<object?>)[x.BlockName, x.UnitNumber, x.PrimaryResidentName, x.TotalAssessedMinorUnits, x.TotalPaidMinorUnits, x.BalanceMinorUnits, x.MaxOverdueDays, x.AgingBucket]).ToList(),
                    ["Toplam", null, null, r.Sum(x => x.TotalAssessedMinorUnits), r.Sum(x => x.TotalPaidMinorUnits), r.Sum(x => x.BalanceMinorUnits), null, null])];
                break;
            }
            case "kurul":
            {
                var r = await BoardReportAsync(propertyId, from, to, ct);
                var monthNames = r.Months.Select(BoardReportPdf.MonthLabel).ToList();
                sheets =
                [
                    new("Gelir", $"{site} — Gelir, borç türüne göre ({span})", ["Borç türü", "Tahakkuk", "Tahsil edilen"],
                        [.. r.Income.Select(l => (IReadOnlyList<object?>)[l.Label, l.AccruedMinorUnits, l.CollectedMinorUnits]),
                         .. r.UnallocatedMinorUnits > 0 ? [(IReadOnlyList<object?>)["Avans (henüz borca dağıtılmamış)", null, r.UnallocatedMinorUnits]] : Array.Empty<IReadOnlyList<object?>>()],
                        ["Toplam", r.TotalAccruedMinorUnits, r.TotalCollectedMinorUnits]),
                    new("Gider (aylık)", $"{site} — Gider, kategoriye ve aya göre ({span})", ["Kategori", .. monthNames, "Toplam"],
                        r.Expenses.Select(l => (IReadOnlyList<object?>)[l.Category, .. l.Months.Cast<object?>(), l.TotalMinorUnits]).ToList(),
                        ["Toplam", .. r.ExpenseMonthTotals.Cast<object?>(), r.TotalExpenseMinorUnits]),
                    new("Hesaplar", $"{site} — Kasa ve banka ({span})", ["Hesap", "IBAN", "Dönem başı", "Giriş", "Çıkış", "Dönem sonu"],
                        r.Accounts.Select(a => (IReadOnlyList<object?>)[a.Name, a.Iban, a.OpeningMinorUnits, a.InMinorUnits, a.OutMinorUnits, a.ClosingMinorUnits]).ToList(),
                        ["Toplam", null, r.Accounts.Sum(a => a.OpeningMinorUnits), r.Accounts.Sum(a => a.InMinorUnits), r.Accounts.Sum(a => a.OutMinorUnits), r.Accounts.Sum(a => a.ClosingMinorUnits)])
                ];
                break;
            }
            case "giderler":
            {
                var r = await ExpensesAsync(propertyId, from, to, null, ct);
                sheets = [new("Giderler", $"{site} — Giderler ({span})", ["Tarih", "Kategori", "Açıklama", "Tedarikçi", "Belge", "Gerekçe", "İptal", "Tutar"],
                    r.Select(x => (IReadOnlyList<object?>)[x.Date, x.Category, x.Title, x.Vendor, x.HasDocument ? "Var" : "Yok", x.NoDocumentReason, x.Reversed ? "Evet" : "", x.AmountMinorUnits]).ToList())];
                break;
            }
            default:
                throw new FinanceRuleException("Report.Kind", "Bilinmeyen rapor.");
        }
        return (XlsxWriter.Write(sheets), $"{kind}-{from:yyyyMMdd}-{to:yyyyMMdd}.xlsx");
    }

    // ---------------- Audit lists ----------------

    public async Task<IReadOnlyList<ExpenseReportItemDto>> ExpensesAsync(Guid propertyId, DateOnly from, DateOnly to, bool? hasDocument, CancellationToken ct)
    {
        Validate(from, to);
        var reversed = await db.LedgerEntries.AsNoTracking().Where(e => e.PropertyId == propertyId && e.ReversalOfEntryId != null)
            .Select(e => e.ReversalOfEntryId!.Value).ToListAsync(ct);
        var query = db.ExpenseRecords.AsNoTracking().Where(x => x.PropertyId == propertyId && x.ExpenseDate >= from && x.ExpenseDate <= to);
        if (hasDocument is { } has) query = query.Where(x => x.HasDocument == has);
        var items = await query.OrderBy(x => x.ExpenseDate).ToListAsync(ct);
        var set = reversed.ToHashSet();
        return items.Select(x => new ExpenseReportItemDto(x.Id, x.ExpenseDate, x.Category, x.Title, x.VendorName, x.AmountMinorUnits, x.HasDocument,
            x.NoDocumentReason, x.LedgerEntryId is { } l && set.Contains(l))).ToList();
    }

    public async Task<IReadOnlyList<ReversalItemDto>> ReversalsAsync(Guid propertyId, DateOnly from, DateOnly to, CancellationToken ct)
    {
        var flows = (await FlowsAsync(propertyId, to, ct)).Where(f => f.Type == LedgerEntryType.Reversal && f.Date >= from).ToList();
        var unitIds = flows.Where(f => f.UnitId != null).Select(f => f.UnitId!.Value).Distinct().ToList();
        var units = await db.Units.AsNoTracking().Where(u => unitIds.Contains(u.Id)).Select(u => new { u.Id, Label = u.Block!.Name + " / " + u.UnitNumber }).ToDictionaryAsync(u => u.Id, u => u.Label, ct);
        return flows.OrderBy(f => f.Date).Select(f => new ReversalItemDto(f.Date,
            f.BaseType switch { LedgerEntryType.PaymentCredit => "Tahsilat iptali", LedgerEntryType.ExpenseDebit => "Gider iptali", _ => "Borç iptali" },
            f.Description, -f.Amount, f.UnitId is { } u ? units.GetValueOrDefault(u) : null)).ToList();
    }
}
