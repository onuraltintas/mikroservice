using System.Data;
using Coaching.Application.Authorization;
using Coaching.Application.Finance;
using Coaching.Domain.Entities;
using Coaching.Infrastructure.Data;
using EduPlatform.Shared.Kernel.Exceptions;
using EduPlatform.Shared.Security.Interfaces;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Coaching.Infrastructure.Finance;

/// <summary>Expenses and net income of the signed-in coach, or of the institution its managers run. Nobody else reads them.</summary>
public sealed class CoachingExpenseService(CoachingDbContext db, ICurrentUserService actor, ICoachingAdminScopeAuthorization institutions, TimeProvider clock)
{
    private const int NetMonths = 12;
    private static readonly TimeZoneInfo Istanbul = TimeZoneInfo.FindSystemTimeZoneById("Europe/Istanbul");
    private DateOnly Today => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(clock.GetUtcNow(), Istanbul).DateTime);
    private DateTime Now => clock.GetUtcNow().UtcDateTime;

    public async Task<IReadOnlyList<CoachingExpenseView>> CreateAsync(CoachingExpenseCreate request, CancellationToken ct = default)
    {
        var owner = await OwnerAsync(ct); var today = Today;
        if (request.SpentOn < today.AddYears(-5) || request.SpentOn > today.AddYears(1)
            || request.SpentOn.AddMonths(request.Months - 1) > today.AddYears(1)) throw new ArgumentException("Choose dates between five years ago and one year ahead.");
        return await WriteAsync(owner, async () => {
            var rows = CoachingExpense.CreateSeries(request.RequestId, owner.InstitutionId, owner.CoachId, actor.UserId!.Value,
                request.Category, request.Description, request.Amount, request.SpentOn, request.Months, Now);
            var saved = await db.CoachingExpenses.AsNoTracking().Where(x => x.SeriesId == request.RequestId).OrderBy(x => x.Sequence).ToListAsync(ct);
            if (saved.Count > 0) {
                // The same request again: an unanswered save is not entered twice.
                CoachingExpense was = saved[0], now = rows[0];
                if (was.InstitutionId != now.InstitutionId || was.CoachId != now.CoachId || was.CreatedByUserId != now.CreatedByUserId || was.Category != now.Category
                    || was.Description != now.Description || was.Amount != now.Amount || was.SpentOn != now.SpentOn || saved.Count != rows.Count) throw Conflict();
                return saved.Select(x => View(x, saved.Count)).ToArray();
            }
            db.CoachingExpenses.AddRange(rows); await db.SaveChangesAsync(ct);
            return rows.Select(x => View(x, rows.Count)).ToArray();
        }, ct);
    }

    /// <summary>Returns how many records were cancelled.</summary>
    public async Task<int> CancelAsync(Guid id, CoachingExpenseCancel request, CancellationToken ct = default)
    {
        var owner = await OwnerAsync(ct);
        return await WriteAsync(owner, async () => {
            var expense = await Expenses(owner).SingleOrDefaultAsync(x => x.Id == id, ct) ?? throw NotFound();
            if (expense.Version != request.ExpectedVersion || expense.IsCancelled) throw Conflict();
            var rows = request.AndLater ? await Expenses(owner).Where(x => x.SeriesId == expense.SeriesId && x.Sequence >= expense.Sequence && !x.IsCancelled).ToListAsync(ct) : [expense];
            foreach (var row in rows) row.Cancel(actor.UserId!.Value, request.Reason, Now);
            await db.SaveChangesAsync(ct); return rows.Count;
        }, ct);
    }

    public async Task<CoachingExpenseList> GetAsync(DateOnly fromDate, DateOnly toDate, CoachingExpenseCategory? category = null,
        int pageNumber = 1, int pageSize = 25, CancellationToken ct = default)
    {
        if (fromDate == default || toDate < fromDate || toDate.DayNumber - fromDate.DayNumber > 366 || category.HasValue && !Enum.IsDefined(category.Value)
            || pageNumber is < 1 or > 10000 || pageSize is < 1 or > 100) throw new ArgumentException("Choose a valid range, category and page.");
        var owner = await OwnerAsync(ct);
        return await ReadAsync(async () => {
            var query = Expenses(owner).AsNoTracking().Where(x => x.SpentOn >= fromDate && x.SpentOn <= toDate);
            if (category.HasValue) query = query.Where(x => x.Category == category);
            var categories = await query.Where(x => !x.IsCancelled).GroupBy(x => x.Category).Select(x => new { x.Key, Amount = x.Sum(e => e.Amount) }).ToListAsync(ct);
            var count = await query.CountAsync(ct);
            var items = await query.OrderByDescending(x => x.SpentOn).ThenByDescending(x => x.CreatedAt).ThenBy(x => x.Id).Skip((pageNumber - 1) * pageSize).Take(pageSize)
                .Select(x => new { Row = x, Count = db.CoachingExpenses.Count(s => s.SeriesId == x.SeriesId) }).ToListAsync(ct);
            return new CoachingExpenseList(categories.Sum(x => x.Amount), categories.OrderByDescending(x => x.Amount).ThenBy(x => x.Key)
                .Select(x => new CoachingExpenseCategoryTotal(x.Key, x.Amount)).ToArray(), items.Select(x => View(x.Row, x.Count)).ToArray(), count, pageNumber, pageSize);
        }, ct);
    }

    public async Task<CoachingNetIncome> GetNetAsync(CancellationToken ct = default)
    {
        var owner = await OwnerAsync(ct);
        return await ReadAsync(async () => {
            var today = Today; var first = new DateOnly(today.Year, today.Month, 1).AddMonths(1 - NetMonths);
            var fees = db.CoachingFeeAgreements.Where(x => owner.InstitutionId.HasValue ? x.InstitutionId == owner.InstitutionId : x.CoachId == owner.CoachId);
            var receipts = await db.CoachingFeePayments.AsNoTracking().Where(x => x.ReceivedOn >= first && x.ReceivedOn <= today && fees.Any(fee => fee.Id == x.AgreementId))
                .GroupBy(x => new { x.ReceivedOn.Year, x.ReceivedOn.Month }).Select(x => new { x.Key.Year, x.Key.Month, Amount = x.Sum(p => p.Amount) }).ToListAsync(ct);
            var valid = Expenses(owner).AsNoTracking().Where(x => !x.IsCancelled);
            var spent = await valid.Where(x => x.SpentOn >= first && x.SpentOn <= today)
                .GroupBy(x => new { x.SpentOn.Year, x.SpentOn.Month }).Select(x => new { x.Key.Year, x.Key.Month, Amount = x.Sum(e => e.Amount) }).ToListAsync(ct);
            var planned = await valid.Where(x => x.SpentOn > today).GroupBy(_ => 1).Select(x => new { Amount = x.Sum(e => e.Amount), Count = x.Count() }).SingleOrDefaultAsync(ct);
            var months = Enumerable.Range(0, NetMonths).Select(first.AddMonths).Select(x => {
                var income = receipts.SingleOrDefault(r => r.Year == x.Year && r.Month == x.Month)?.Amount ?? 0m;
                var expense = spent.SingleOrDefault(r => r.Year == x.Year && r.Month == x.Month)?.Amount ?? 0m;
                return new CoachingNetMonth(x.Year, x.Month, income, expense, income - expense);
            }).ToArray();
            return new CoachingNetIncome(months, months.Sum(x => x.Collected), months.Sum(x => x.Spent), months.Sum(x => x.Net), planned?.Amount ?? 0m, planned?.Count ?? 0);
        }, ct);
    }

    /// <summary>Same roles as the fee ledger: a manager acts for the institution, a coach for herself.</summary>
    private async Task<Owner> OwnerAsync(CancellationToken ct)
    {
        if (!actor.IsAuthenticated || actor.UserId is not { } user || user == Guid.Empty) throw Forbidden();
        bool Role(string role) => actor.Roles.Contains(role, StringComparer.OrdinalIgnoreCase);
        if (Role("SystemAdmin")) throw Forbidden();
        if (Role("InstitutionAdmin") || Role("InstitutionOwner")) {
            var scope = await institutions.RequireReadScopeAsync(ct);
            return !scope.IsGlobal && scope.InstitutionId is { } institution && institution != Guid.Empty ? new(institution, null) : throw Forbidden();
        }
        return Role("Teacher") ? new(null, user) : throw Forbidden();
    }
    private IQueryable<CoachingExpense> Expenses(Owner owner) => owner.InstitutionId.HasValue
        ? db.CoachingExpenses.Where(x => x.InstitutionId == owner.InstitutionId) : db.CoachingExpenses.Where(x => x.CoachId == owner.CoachId);
    private static CoachingExpenseView View(CoachingExpense x, int seriesCount) => new(x.Id, x.Version, x.Category, x.Description, x.Amount, x.SpentOn,
        x.Sequence, seriesCount, x.IsCancelled, x.CancellationReason, x.CancelledAt, x.CreatedAt);

    private Task<T> WriteAsync<T>(Owner owner, Func<Task<T>> action, CancellationToken ct) => db.Database.CreateExecutionStrategy().ExecuteAsync(async () => {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        try {
            // For a coach this is the lock the account erasure takes too.
            var key = "coaching-finance:" + (owner.CoachId ?? owner.InstitutionId);
            await db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock(hashtextextended({key}, 0))", ct);
            var result = await action(); await transaction.CommitAsync(ct); return result;
        }
        catch (DbUpdateException error) when (error.GetBaseException() is PostgresException { SqlState: "23505" }) { throw Conflict(); }
        finally { foreach (var entry in db.ChangeTracker.Entries<CoachingExpense>().ToArray()) entry.State = EntityState.Detached; }
    });
    private Task<T> ReadAsync<T>(Func<Task<T>> action, CancellationToken ct) => db.Database.CreateExecutionStrategy().ExecuteAsync(async () => {
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, ct); return await action();
    });
    private static BusinessRuleException Conflict() => new("Finance.Conflict", "Gider kaydı değişti veya işlem kimliği daha önce kullanıldı. Güncel kaydı yükleyin.");
    private static BusinessRuleException NotFound() => new("Finance.NotFound", "Gider kaydı bulunamadı.");
    private static BusinessRuleException Forbidden() => new("Authorization.Forbidden", "Gider kayıtları için yetkiniz yok.");
    private sealed record Owner(Guid? InstitutionId, Guid? CoachId);
}
