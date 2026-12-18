using System.Globalization;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SiteManagement.Application;
using SiteManagement.Application.Charges;
using SiteManagement.Domain;
using SiteManagement.Infrastructure.Charges;
using SiteManagement.Infrastructure.Notifications;

namespace SiteManagement.Infrastructure.Payables;

/// <summary>
/// 16.12.2026: the site's own bills (Ödenecekler). Paying one writes the expense; an expense from the bank statement or typed by hand
/// closes a bill with the same payee and amount; managers are reminded 3 days before, on the day and when it is late.
/// </summary>
public sealed partial class PayableOperations(
    SiteManagementDbContext db,
    TimeProvider timeProvider,
    ISiteManagementFinanceOperations finance,
    ChargeOperations charges,
    NotificationOperations notifications,
    ISiteAttachmentScanner scanner,
    ISiteAttachmentService attachments,
    SiteManagement.Infrastructure.Payments.SiteFileStorageOptions storage,
    InvoiceReader reader,
    Microsoft.Extensions.Logging.ILogger<PayableOperations> logger)
{
    private static readonly TimeZoneInfo Istanbul = TimeZoneInfo.FindSystemTimeZoneById("Europe/Istanbul");
    private static readonly CultureInfo Tr = CultureInfo.GetCultureInfo("tr-TR");
    private static readonly string[] Months =
        ["Ocak", "Şubat", "Mart", "Nisan", "Mayıs", "Haziran", "Temmuz", "Ağustos", "Eylül", "Ekim", "Kasım", "Aralık"];
    private static readonly int[] OverdueDays = [1, 7, 14, 30];
    public const string Link = "/panel/yonetim/odenecekler";

    private DateTimeOffset Now => timeProvider.GetUtcNow();
    private DateOnly Today => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(Now, Istanbul).DateTime);

    // ---------------- Reading ----------------

    public async Task<IReadOnlyList<PayableDto>> GetAsync(Guid propertyId, string? status, CancellationToken ct, string? search = null, int skip = 0, int take = 1000)
    {
        var list = await db.Payables.AsNoTracking().Where(p => p.PropertyId == propertyId).ToListAsync(ct);
        var dtos = await ToDtosAsync(propertyId, list, ct);
        if (!string.IsNullOrWhiteSpace(status) && status != "all")
            dtos = status == "open"
                ? dtos.Where(d => d.Status is "open" or "partial").ToList()
                : dtos.Where(d => d.Status == status).ToList();
        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = Paging.Fold(search);
            dtos = dtos.Where(d => Paging.Fold($"{d.PayeeName} {d.Title} {d.Category} {d.InvoiceNumber} {d.Note}").Contains(term)).ToList();
        }
        // Unpaid bills first, the most urgent on top; then the rest, newest first.
        return dtos.OrderBy(d => d.Status is "open" or "partial" ? 0 : 1)
            .ThenBy(d => d.Status is "open" or "partial" ? d.DueDate.DayNumber : -d.DueDate.DayNumber)
            .ThenBy(d => d.PayeeName, StringComparer.Create(Tr, true))
            .Skip(skip).Take(take).ToList();
    }

    public async Task<PayableDto?> GetOneAsync(Guid propertyId, Guid id, CancellationToken ct)
    {
        var payable = await db.Payables.AsNoTracking().FirstOrDefaultAsync(p => p.Id == id && p.PropertyId == propertyId, ct);
        return payable is null ? null : (await ToDtosAsync(propertyId, [payable], ct))[0];
    }

    public async Task<PayablesSummaryDto> GetSummaryAsync(Guid propertyId, CancellationToken ct)
    {
        var open = (await GetAsync(propertyId, "open", ct)).ToList();
        var overdue = open.Where(d => d.IsOverdue).ToList();
        var week = open.Where(d => d.DaysToDue is >= 0 and <= 7).ToList();
        return new PayablesSummaryDto(open.Count, open.Sum(d => d.RemainingMinorUnits), overdue.Count, overdue.Sum(d => d.RemainingMinorUnits),
            week.Count, week.Sum(d => d.RemainingMinorUnits), open.Where(d => d.DaysToDue <= 7).Take(6).ToList());
    }

    private async Task<List<PayableDto>> ToDtosAsync(Guid propertyId, IReadOnlyList<Payable> payables, CancellationToken ct)
    {
        var ids = payables.Select(p => p.Id).ToList();
        var payments = await LivePayments(propertyId).Where(x => ids.Contains(x.PayableId)).ToListAsync(ct);
        var byPayable = payments.GroupBy(p => p.PayableId).ToDictionary(g => g.Key, g => g.OrderBy(p => p.PaidOn).ToList());
        var files = (await db.PayableFiles.AsNoTracking().Where(f => f.PayableId != null && ids.Contains(f.PayableId.Value)).OrderBy(f => f.UploadedAtUtc).ToListAsync(ct))
            .GroupBy(f => f.PayableId!.Value).ToDictionary(g => g.Key, g => g.Select(ToFileDto).ToList());
        var today = Today;
        return payables.Select(p =>
        {
            var paid = byPayable.GetValueOrDefault(p.Id) ?? [];
            var paidSum = paid.Sum(x => x.AmountMinorUnits);
            var remaining = Math.Max(0, p.AmountMinorUnits - paidSum);
            var status = p.IsCancelled ? "cancelled" : remaining == 0 ? "paid" : paidSum > 0 ? "partial" : "open";
            return new PayableDto(p.Id, p.PayeeName, p.Category, p.Title, p.InvoiceNumber, p.Note, p.AmountMinorUnits, paidSum, remaining,
                p.DueDate, status, status is "open" or "partial" && p.DueDate < today, p.DueDate.DayNumber - today.DayNumber,
                p.RecurringPayableId, p.Period, p.CreatedAtUtc,
                paid.Select(x => new PayablePaymentDto(x.Id, x.ExpenseRecordId, x.AmountMinorUnits, x.PaidOn, x.Title)).ToList(),
                files.GetValueOrDefault(p.Id) ?? []);
        }).ToList();
    }

    private sealed class LivePayment
    {
        public Guid Id { get; init; }
        public Guid PayableId { get; init; }
        public Guid ExpenseRecordId { get; init; }
        public long AmountMinorUnits { get; init; }
        public DateOnly PaidOn { get; init; }
        public string Title { get; init; } = string.Empty;
    }

    /// <summary>Payments whose expense has not been reversed; a reversed expense no longer pays the bill.</summary>
    private IQueryable<LivePayment> LivePayments(Guid propertyId) =>
        from pp in db.PayablePayments.AsNoTracking()
        join e in db.ExpenseRecords.AsNoTracking() on pp.ExpenseRecordId equals e.Id
        where pp.PropertyId == propertyId && !(e.LedgerEntryId != null && db.LedgerEntries.Any(r => r.ReversalOfEntryId == e.LedgerEntryId))
        select new LivePayment
        {
            Id = pp.Id, PayableId = pp.PayableId, ExpenseRecordId = pp.ExpenseRecordId, AmountMinorUnits = pp.AmountMinorUnits, PaidOn = pp.PaidOn, Title = e.Title
        };

    // ---------------- Writing ----------------

    public async Task<PayableDto> CreateAsync(Guid propertyId, UpsertPayableRequest req, Guid actor, CancellationToken ct)
    {
        var payable = new Payable { Id = Guid.NewGuid(), PropertyId = propertyId, CreatedByUserId = actor, CreatedAtUtc = Now };
        Apply(payable, req);
        db.Payables.Add(payable);
        await AttachFilesAsync(propertyId, payable, req.FileIds, ct);
        Audit(propertyId, actor, "PayableCreated", payable.Id, new { payable.PayeeName, payable.AmountMinorUnits, payable.DueDate });
        await db.SaveChangesAsync(ct);
        return (await GetOneAsync(propertyId, payable.Id, ct))!;
    }

    public async Task<PayableDto?> UpdateAsync(Guid propertyId, Guid id, UpsertPayableRequest req, Guid actor, CancellationToken ct)
    {
        var payable = await db.Payables.FirstOrDefaultAsync(p => p.Id == id && p.PropertyId == propertyId, ct);
        if (payable is null) return null;
        if (payable.IsCancelled) throw new FinanceRuleException("Payable.Cancelled", "İptal edilmiş ödeme düzenlenemez.");
        var paid = await LivePayments(propertyId).Where(x => x.PayableId == id).SumAsync(x => x.AmountMinorUnits, ct);
        if (req.AmountMinorUnits < paid)
            throw new FinanceRuleException("Payable.BelowPaid", $"Tutar ödenmiş kısımdan ({Money(paid)}) az olamaz.");
        Apply(payable, req);
        await AttachFilesAsync(propertyId, payable, req.FileIds, ct);
        Audit(propertyId, actor, "PayableUpdated", payable.Id, new { payable.PayeeName, payable.AmountMinorUnits, payable.DueDate });
        await db.SaveChangesAsync(ct);
        return await GetOneAsync(propertyId, id, ct);
    }

    public async Task<PayableDto?> CancelAsync(Guid propertyId, Guid id, string? reason, Guid actor, CancellationToken ct)
    {
        var payable = await db.Payables.FirstOrDefaultAsync(p => p.Id == id && p.PropertyId == propertyId, ct);
        if (payable is null) return null;
        if (await LivePayments(propertyId).AnyAsync(x => x.PayableId == id, ct))
            throw new FinanceRuleException("Payable.HasPayments", "Ödemesi olan kayıt iptal edilemez; kalanı için tutarı düzeltin.");
        payable.IsCancelled = true;
        payable.CancelReason = Clean(reason, 240);
        payable.CancelledAtUtc = Now;
        Audit(propertyId, actor, "PayableCancelled", payable.Id, new { reason });
        await db.SaveChangesAsync(ct);
        return await GetOneAsync(propertyId, id, ct);
    }

    /// <summary>Pays (part of) a bill: the expense is written with the bill's payee, category and title.</summary>
    public async Task<PayableDto?> PayAsync(Guid propertyId, Guid id, PayPayableRequest req, Guid actor, CancellationToken ct)
    {
        var current = await GetOneAsync(propertyId, id, ct);
        if (current is null) return null;
        if (current.Status == "cancelled") throw new FinanceRuleException("Payable.Cancelled", "İptal edilmiş ödeme ödenemez.");
        if (req.AmountMinorUnits <= 0) throw new FinanceRuleException("Payable.Amount", "Ödeme tutarı sıfırdan büyük olmalıdır.");
        if (req.AmountMinorUnits > current.RemainingMinorUnits)
            throw new FinanceRuleException("Payable.TooMuch", $"Ödeme kalan tutardan ({Money(current.RemainingMinorUnits)}) fazla olamaz.");
        await charges.EnsurePeriodOpenAsync(propertyId, req.PaidOn, ct);

        var expense = await finance.RecordExpenseAsync(propertyId, new RecordExpenseRequest(req.FinancialAccountId, current.Category,
            current.Title, current.PayeeName, req.AmountMinorUnits, req.PaidOn, req.HasDocument,
            req.HasDocument ? null : Clean(req.NoDocumentReason, 240) ?? "Ödenecekler listesinden ödendi."), actor, ct);
        db.PayablePayments.Add(new PayablePayment
        {
            Id = Guid.NewGuid(), PropertyId = propertyId, PayableId = id, ExpenseRecordId = expense.Id,
            AmountMinorUnits = req.AmountMinorUnits, PaidOn = req.PaidOn, CreatedAtUtc = Now
        });
        Audit(propertyId, actor, "PayablePaid", id, new { req.AmountMinorUnits, expenseId = expense.Id });
        await db.SaveChangesAsync(ct);
        await CopyFilesToExpenseAsync(propertyId, id, expense.Id, actor, ct);
        return await GetOneAsync(propertyId, id, ct);
    }

    /// <summary>Marks an expense that is already in the books (from the bank statement, say) as this bill's payment.</summary>
    public async Task<PayableDto?> LinkExpenseAsync(Guid propertyId, Guid id, Guid expenseId, Guid actor, CancellationToken ct)
    {
        var current = await GetOneAsync(propertyId, id, ct);
        if (current is null) return null;
        if (current.Status == "cancelled") throw new FinanceRuleException("Payable.Cancelled", "İptal edilmiş ödemeye gider bağlanamaz.");
        var expense = await db.ExpenseRecords.AsNoTracking().FirstOrDefaultAsync(e => e.Id == expenseId && e.PropertyId == propertyId, ct)
            ?? throw new FinanceRuleException("Payable.ExpenseNotFound", "Gider bulunamadı.");
        if (expense.LedgerEntryId is { } entry && await db.LedgerEntries.AnyAsync(r => r.ReversalOfEntryId == entry, ct))
            throw new FinanceRuleException("Payable.ExpenseReversed", "Ters kaydedilmiş gider bağlanamaz.");
        if (await LivePayments(propertyId).AnyAsync(x => x.ExpenseRecordId == expenseId, ct))
            throw new FinanceRuleException("Payable.ExpenseLinked", "Bu gider zaten bir ödemeye bağlı.");
        if (expense.AmountMinorUnits > current.RemainingMinorUnits)
            throw new FinanceRuleException("Payable.TooMuch", $"Gider tutarı kalan tutardan ({Money(current.RemainingMinorUnits)}) fazla.");
        db.PayablePayments.Add(new PayablePayment
        {
            Id = Guid.NewGuid(), PropertyId = propertyId, PayableId = id, ExpenseRecordId = expense.Id,
            AmountMinorUnits = expense.AmountMinorUnits, PaidOn = expense.ExpenseDate, CreatedAtUtc = Now
        });
        Audit(propertyId, actor, "PayableExpenseLinked", id, new { expenseId });
        await db.SaveChangesAsync(ct);
        await CopyFilesToExpenseAsync(propertyId, id, expenseId, actor, ct);
        return await GetOneAsync(propertyId, id, ct);
    }

    /// <summary>Recent expenses that are not tied to a bill and fit in what is left; the likely ones (same payee) first.</summary>
    public async Task<IReadOnlyList<PayableCandidateDto>?> GetCandidatesAsync(Guid propertyId, Guid id, CancellationToken ct)
    {
        var current = await GetOneAsync(propertyId, id, ct);
        if (current is null) return null;
        var from = current.DueDate.AddDays(-60);
        var to = current.DueDate.AddDays(60);
        var linked = db.PayablePayments.Where(x => x.PropertyId == propertyId).Select(x => x.ExpenseRecordId);
        var expenses = await db.ExpenseRecords.AsNoTracking()
            .Where(e => e.PropertyId == propertyId && e.ExpenseDate >= from && e.ExpenseDate <= to && e.AmountMinorUnits <= current.RemainingMinorUnits
                && !linked.Contains(e.Id) && !(e.LedgerEntryId != null && db.LedgerEntries.Any(r => r.ReversalOfEntryId == e.LedgerEntryId)))
            .OrderByDescending(e => e.ExpenseDate).Take(200).ToListAsync(ct);
        return expenses
            .Select(e => new PayableCandidateDto(e.Id, e.Title, e.VendorName, e.Category, e.AmountMinorUnits, e.ExpenseDate,
                SamePayee(current.PayeeName, $"{e.VendorName} {e.Title}") || e.Category == current.Category && e.AmountMinorUnits == current.RemainingMinorUnits))
            .OrderByDescending(c => c.Likely).ThenBy(c => Math.Abs(c.ExpenseDate.DayNumber - current.DueDate.DayNumber)).Take(30).ToList();
    }

    /// <summary>
    /// Expenses written since <paramref name="since"/> (from a bank statement or by hand) close an open bill when exactly one bill has
    /// the same payee and exactly what is left of it. Returns how many bills were closed.
    /// </summary>
    public async Task<int> AutoLinkAsync(Guid propertyId, DateTimeOffset since, CancellationToken ct)
    {
        var linked = db.PayablePayments.Where(x => x.PropertyId == propertyId).Select(x => x.ExpenseRecordId);
        var fresh = await db.ExpenseRecords.AsNoTracking()
            .Where(e => e.PropertyId == propertyId && e.CreatedAtUtc >= since && !linked.Contains(e.Id))
            .OrderBy(e => e.ExpenseDate).ToListAsync(ct);
        if (fresh.Count == 0) return 0;
        var open = (await GetAsync(propertyId, "open", ct)).ToList();
        var count = 0;
        var closed = new List<(Guid Bill, Guid Expense)>();
        foreach (var expense in fresh)
        {
            var text = $"{expense.VendorName} {expense.Title}";
            var matches = open.Where(p => p.RemainingMinorUnits == expense.AmountMinorUnits && SamePayee(p.PayeeName, text)
                && Math.Abs(p.DueDate.DayNumber - expense.ExpenseDate.DayNumber) <= 45).ToList();
            if (matches.Count != 1) continue;
            var bill = matches[0];
            db.PayablePayments.Add(new PayablePayment
            {
                Id = Guid.NewGuid(), PropertyId = propertyId, PayableId = bill.Id, ExpenseRecordId = expense.Id,
                AmountMinorUnits = expense.AmountMinorUnits, PaidOn = expense.ExpenseDate, CreatedAtUtc = Now
            });
            Audit(propertyId, Guid.Empty, "PayableExpenseAutoLinked", bill.Id, new { expenseId = expense.Id });
            closed.Add((bill.Id, expense.Id));
            open.Remove(bill);
            count++;
        }
        if (count > 0) await db.SaveChangesAsync(ct);
        foreach (var (bill, expense) in closed) await CopyFilesToExpenseAsync(propertyId, bill, expense, Guid.Empty, ct);
        return count;
    }

    // ---------------- Recurring bills ----------------

    public async Task<IReadOnlyList<RecurringPayableDto>> GetRecurringAsync(Guid propertyId, CancellationToken ct) =>
        (await db.RecurringPayables.AsNoTracking().Where(r => r.PropertyId == propertyId).ToListAsync(ct))
            .OrderByDescending(r => r.IsActive).ThenBy(r => r.PayeeName, StringComparer.Create(Tr, true)).Select(ToDto).ToList();

    public async Task<RecurringPayableDto?> UpsertRecurringAsync(Guid propertyId, Guid? id, UpsertRecurringPayableRequest req, Guid actor, CancellationToken ct)
    {
        RecurringPayable? plan;
        if (id is { } existing)
        {
            plan = await db.RecurringPayables.FirstOrDefaultAsync(r => r.Id == existing && r.PropertyId == propertyId, ct);
            if (plan is null) return null;
        }
        else
        {
            plan = new RecurringPayable { Id = Guid.NewGuid(), PropertyId = propertyId, CreatedByUserId = actor, CreatedAtUtc = Now };
            db.RecurringPayables.Add(plan);
        }
        plan.PayeeName = Required(req.PayeeName, 120, "Kime ödeneceği");
        plan.Category = Required(req.Category, 80, "Gider türü");
        plan.Title = Required(req.Title, 180, "Başlık");
        if (req.AmountMinorUnits <= 0) throw new FinanceRuleException("Payable.Amount", "Tutar sıfırdan büyük olmalıdır.");
        if (req.DayOfMonth is < 1 or > 28) throw new FinanceRuleException("Payable.Day", "Ödeme günü 1 ile 28 arasında olmalıdır.");
        plan.AmountMinorUnits = req.AmountMinorUnits;
        plan.DayOfMonth = req.DayOfMonth;
        plan.StartPeriod = PeriodKey(ParsePeriod(req.StartPeriod));
        plan.IsActive = req.IsActive;
        Audit(propertyId, actor, id is null ? "RecurringPayableCreated" : "RecurringPayableUpdated", plan.Id, new { plan.PayeeName, plan.AmountMinorUnits, plan.DayOfMonth });
        await db.SaveChangesAsync(ct);
        // This month's bill opens at once, so a new plan is visible without waiting for the night run.
        await RunRecurringAsync(propertyId, Today, ct);
        return ToDto(plan);
    }

    /// <summary>Opens each active plan's bill for every month from its start (at most a year back) up to this month, once.</summary>
    public async Task<int> RunRecurringAsync(Guid? propertyId, DateOnly today, CancellationToken ct)
    {
        var plans = await db.RecurringPayables.Where(r => r.IsActive && (propertyId == null || r.PropertyId == propertyId)).ToListAsync(ct);
        var thisMonth = new DateOnly(today.Year, today.Month, 1);
        var created = 0;
        foreach (var plan in plans)
        {
            var start = ParsePeriod(plan.StartPeriod);
            if (plan.LastPeriod is { } last) start = Max(start, ParsePeriod(last).AddMonths(1));
            start = Max(start, thisMonth.AddMonths(-12));
            for (var month = start; month <= thisMonth; month = month.AddMonths(1))
            {
                var key = PeriodKey(month);
                if (!await db.Payables.AnyAsync(p => p.RecurringPayableId == plan.Id && p.Period == key, ct))
                {
                    db.Payables.Add(new Payable
                    {
                        Id = Guid.NewGuid(), PropertyId = plan.PropertyId, PayeeName = plan.PayeeName, Category = plan.Category,
                        Title = Cut($"{plan.Title} ({Months[month.Month - 1]} {month.Year})", 180), AmountMinorUnits = plan.AmountMinorUnits,
                        DueDate = new DateOnly(month.Year, month.Month, plan.DayOfMonth), RecurringPayableId = plan.Id, Period = key,
                        CreatedByUserId = plan.CreatedByUserId, CreatedAtUtc = Now
                    });
                    created++;
                }
                plan.LastPeriod = key;
            }
        }
        await db.SaveChangesAsync(ct);
        return created;
    }

    // ---------------- Reminders to managers ----------------

    /// <summary>3 days before, on the day and 1, 7, 14 and 30 days late; each bill and kind once, one message per stage.</summary>
    public async Task<int> RunRemindersAsync(Guid propertyId, DateOnly today, CancellationToken ct)
    {
        var open = await GetAsync(propertyId, "open", ct);
        var ids = open.Select(p => p.Id).ToList();
        var sent = (await db.ReminderDispatchLogs.AsNoTracking().Where(r => ids.Contains(r.LedgerEntryId))
            .Select(r => new { r.LedgerEntryId, r.ReminderKind }).ToListAsync(ct)).Select(r => (r.LedgerEntryId, r.ReminderKind)).ToHashSet();
        var due = new List<(PayableDto Bill, string Stage)>();
        foreach (var bill in open)
        {
            var days = today.DayNumber - bill.DueDate.DayNumber;
            (string Kind, string Stage)? hit = days switch
            {
                -3 => ("PayBefore3", "before"),
                0 => ("PayDue", "due"),
                _ when OverdueDays.Contains(days) => ($"PayOverdue{days}", "overdue"),
                _ => null
            };
            if (hit is not { } h || sent.Contains((bill.Id, h.Kind))) continue;
            db.ReminderDispatchLogs.Add(new ReminderDispatchLog { Id = Guid.NewGuid(), PropertyId = propertyId, LedgerEntryId = bill.Id, ReminderKind = h.Kind, DispatchedAtUtc = Now });
            due.Add((bill, h.Stage));
        }
        if (due.Count == 0) return 0;
        var managers = await notifications.ManagersAsync(propertyId, ct);
        var count = 0;
        foreach (var group in due.GroupBy(d => d.Stage))
        {
            var items = group.Select(g => g.Bill).OrderBy(b => b.DueDate).ToList();
            var total = Money(items.Sum(b => b.RemainingMinorUnits));
            var title = group.Key switch
            {
                "before" => items.Count == 1 ? $"3 gün sonra ödenecek: {items[0].PayeeName}" : $"3 gün sonra {items.Count} ödeme var",
                "due" => items.Count == 1 ? $"Bugün ödenecek: {items[0].PayeeName}" : $"Bugün {items.Count} ödeme var",
                _ => items.Count == 1 ? $"Geciken ödeme: {items[0].PayeeName}" : $"{items.Count} ödeme gecikti"
            };
            var body = new StringBuilder();
            foreach (var b in items)
                body.Append($"{b.PayeeName} · {b.Title}: {Money(b.RemainingMinorUnits)} (son gün {b.DueDate:dd.MM.yyyy})\n");
            if (items.Count > 1) body.Append($"Toplam {total}.");
            await notifications.NotifyAsync(new NotificationRequest(propertyId, managers, NotificationCategories.Reminder, title, body.ToString().TrimEnd(),
                Link, Push: true, Email: true, Mandatory: false, ActionText: "Ödenecekler"), ct);
            count++;
        }
        await db.SaveChangesAsync(ct);
        return count;
    }

    // ---------------- Helpers ----------------

    private static void Apply(Payable payable, UpsertPayableRequest req)
    {
        payable.PayeeName = Required(req.PayeeName, 120, "Kime ödeneceği");
        payable.Category = Required(req.Category, 80, "Gider türü");
        payable.Title = Clean(req.Title, 180) ?? payable.Category;
        if (req.AmountMinorUnits <= 0) throw new FinanceRuleException("Payable.Amount", "Tutar sıfırdan büyük olmalıdır.");
        if (req.DueDate == default) throw new FinanceRuleException("Payable.DueDate", "Son ödeme tarihi zorunludur.");
        payable.AmountMinorUnits = req.AmountMinorUnits;
        payable.DueDate = req.DueDate;
        payable.InvoiceNumber = Clean(req.InvoiceNumber, 60);
        payable.Note = Clean(req.Note, 400);
    }

    private static string Required(string? value, int max, string label) =>
        Clean(value, max) ?? throw new FinanceRuleException("Payable.Invalid", $"{label} zorunludur.");

    private static string? Clean(string? value, int max)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var text = value.Trim();
        return text.Length <= max ? text : text[..max];
    }

    private static string Cut(string value, int max) => value.Length <= max ? value : value[..max];

    private static DateOnly ParsePeriod(string? period) =>
        !string.IsNullOrWhiteSpace(period) && DateOnly.TryParseExact(period.Trim() + "-01", "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)
            ? d : throw new FinanceRuleException("Period.Invalid", "Dönem YYYY-AA biçiminde olmalıdır.");

    private static string PeriodKey(DateOnly d) => $"{d.Year:D4}-{d.Month:D2}";
    private static DateOnly Max(DateOnly a, DateOnly b) => a > b ? a : b;
    private static string Money(long minor) => NotificationOperations.Money(minor);

    private static RecurringPayableDto ToDto(RecurringPayable r) =>
        new(r.Id, r.PayeeName, r.Category, r.Title, r.AmountMinorUnits, r.DayOfMonth, r.StartPeriod, r.LastPeriod, r.IsActive);

    /// <summary>Every word of the payee (3+ letters) appears in the expense's payee or title, ignoring case and Turkish letters.</summary>
    public static bool SamePayee(string payee, string text)
    {
        var words = Fold(payee).Split(' ', StringSplitOptions.RemoveEmptyEntries).Where(w => w.Length >= 3).ToList();
        if (words.Count == 0) return false;
        var hay = " " + Fold(text) + " ";
        return words.All(w => hay.Contains(w, StringComparison.Ordinal));
    }

    private static string Fold(string? value)
    {
        var sb = new StringBuilder();
        foreach (var ch in (value ?? "").ToLower(Tr))
        {
            var c = ch switch { 'ı' => 'i', 'İ' => 'i', 'ş' => 's', 'ğ' => 'g', 'ü' => 'u', 'ö' => 'o', 'ç' => 'c', 'â' => 'a', 'î' => 'i', 'û' => 'u', _ => ch };
            sb.Append(char.IsLetterOrDigit(c) ? c : ' ');
        }
        return string.Join(' ', sb.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries));
    }

    private void Audit(Guid propertyId, Guid actor, string action, Guid id, object? details) =>
        db.AuditLogEntries.Add(new AuditLogEntry
        {
            Id = Guid.NewGuid(), PropertyId = propertyId, ActorUserId = actor, Action = action, EntityType = nameof(Payable), EntityId = id.ToString(),
            DetailsJson = details is null ? null : JsonSerializer.Serialize(details), CreatedAtUtc = Now
        });
}
