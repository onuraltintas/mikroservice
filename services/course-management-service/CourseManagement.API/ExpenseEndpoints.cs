using System.Security.Claims;
using CourseManagement.Domain;
using CourseManagement.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace CourseManagement.API;

public sealed record CreateExpenseRequest(Guid Id, ExpenseCategory Category, decimal Amount, DateOnly SpentOn, string? Description, int Months = 1);
public sealed record UpdateExpenseRequest(ExpenseCategory Category, decimal Amount, DateOnly SpentOn, string? Description);
/// <summary>WithFollowing also cancels the later months of the same monthly expense.</summary>
public sealed record CancelExpenseRequest(bool WithFollowing = false);
public sealed record ExpenseView(Guid Id, string Category, decimal Amount, DateOnly SpentOn, string? Description, bool IsMonthly,
    string? TeacherName = null, DateOnly? PayMonth = null);

/// <summary>Expenses and the net income report (23.12.2026). Owner only, like the other money pages.</summary>
public static class ExpenseEndpoints
{
    public static void MapExpenseEndpoints(this RouteGroupBuilder api)
    {
        api.MapGet("/workspaces/{workspaceId:guid}/finance/expenses", async (Guid workspaceId, DateOnly? from, DateOnly? to,
            ExpenseCategory? category, int? skip, int? take, ClaimsPrincipal user, CourseManagementDbContext db, CancellationToken ct) =>
        {
            if (!await IsOwner(db, workspaceId, user, ct)) return Results.NotFound();
            if (skip is < 0 || take is < 1 or > 100 || category is { } chosen && !Enum.IsDefined(chosen))
                return Results.BadRequest(new { code = "Finance.InvalidFilter" });
            var rows = Active(db, workspaceId).AsNoTracking();
            if (from is DateOnly first) rows = rows.Where(item => item.SpentOn >= first);
            if (to is DateOnly last) rows = rows.Where(item => item.SpentOn <= last);
            if (category is ExpenseCategory kind) rows = rows.Where(item => item.Category == kind);
            var total = await rows.CountAsync(ct);
            var sum = await rows.SumAsync(item => (decimal?)item.Amount, ct) ?? 0m;
            var page = await rows.OrderByDescending(item => item.SpentOn).ThenBy(item => item.Id)
                .Skip(skip ?? 0).Take(take ?? 25).ToListAsync(ct);
            return Results.Ok(new { total, sum, skip = skip ?? 0, take = take ?? 25, items = await ToViewsAsync(db, page, ct) });
        });

        api.MapPost("/workspaces/{workspaceId:guid}/finance/expenses", async (Guid workspaceId, CreateExpenseRequest request,
            ClaimsPrincipal user, CourseManagementDbContext db, CancellationToken ct) =>
        {
            if (!await IsOwner(db, workspaceId, user, ct)) return Results.NotFound();
            if (request.Id == Guid.Empty || request.Months is < 1 or > Expense.MaxMonths
                || !Expense.IsValid(request.Category, request.Amount, request.SpentOn, request.Description))
                return Results.BadRequest(new { code = "Expense.InvalidInput" });
            var existing = await db.Expenses.AsNoTracking().SingleOrDefaultAsync(item => item.Id == request.Id, ct);
            if (existing is not null) return Repeated(existing, workspaceId, request);
            var created = Expense.Create(request.Id, workspaceId, AssignmentEndpoints.UserId(user), request.Category, request.Amount,
                request.SpentOn, request.Description, request.Months, DateTimeOffset.UtcNow);
            db.Expenses.AddRange(created);
            Audit(db, workspaceId, user, request.Id, "Finance.ExpenseRecorded");
            try { await db.SaveChangesAsync(ct); }
            catch (DbUpdateException exception) when (exception.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
            {
                return Results.Conflict(new { code = "Expense.IdempotencyConflict" });
            }
            return Results.Created($"/api/course-management/v1/workspaces/{workspaceId}/finance/expenses/{request.Id}",
                new { expense = ToView(created[0]), count = created.Count });
        });

        api.MapPut("/workspaces/{workspaceId:guid}/finance/expenses/{expenseId:guid}", async (Guid workspaceId, Guid expenseId,
            UpdateExpenseRequest request, ClaimsPrincipal user, CourseManagementDbContext db, CancellationToken ct) =>
        {
            if (!await IsOwner(db, workspaceId, user, ct)) return Results.NotFound();
            if (!Expense.IsValid(request.Category, request.Amount, request.SpentOn, request.Description))
                return Results.BadRequest(new { code = "Expense.InvalidInput" });
            var expense = await Active(db, workspaceId).SingleOrDefaultAsync(item => item.Id == expenseId, ct);
            if (expense is null) return Results.NotFound();
            if (expense.TeacherUserId is not null && request.Category != ExpenseCategory.Salary) return Results.BadRequest(new { code = "Expense.TeacherPaymentCategory" });
            expense.Update(request.Category, request.Amount, request.SpentOn, request.Description);
            Audit(db, workspaceId, user, expenseId, "Finance.ExpenseUpdated");
            await db.SaveChangesAsync(ct);
            return Results.Ok(ToView(expense));
        });

        api.MapPost("/workspaces/{workspaceId:guid}/finance/expenses/{expenseId:guid}/cancel", async (Guid workspaceId, Guid expenseId,
            CancelExpenseRequest request, ClaimsPrincipal user, CourseManagementDbContext db, CancellationToken ct) =>
        {
            if (!await IsOwner(db, workspaceId, user, ct)) return Results.NotFound();
            var expense = await Active(db, workspaceId).SingleOrDefaultAsync(item => item.Id == expenseId, ct);
            if (expense is null) return Results.NotFound();
            var targets = new List<Expense> { expense };
            if (request.WithFollowing && expense.SeriesId is Guid series)
                targets.AddRange(await Active(db, workspaceId).Where(item => item.SeriesId == series && item.Id != expenseId
                    && item.SpentOn > expense.SpentOn).ToListAsync(ct));
            var now = DateTimeOffset.UtcNow;
            foreach (var target in targets) target.Cancel(now);
            Audit(db, workspaceId, user, expenseId, "Finance.ExpenseCancelled");
            await db.SaveChangesAsync(ct);
            return Results.Ok(new { cancelled = targets.Count });
        });

        // Net income of a period: money collected less money spent, by month and by category, with the expenses themselves.
        api.MapGet("/workspaces/{workspaceId:guid}/finance/profit", async (Guid workspaceId, DateOnly? from, DateOnly? to,
            ClaimsPrincipal user, CourseManagementDbContext db, CancellationToken ct) =>
        {
            if (!await IsOwner(db, workspaceId, user, ct)) return Results.NotFound();
            var (first, last, problem) = FinanceListEndpoints.ReportPeriod(from, to);
            if (problem is not null) return Results.BadRequest(new { code = problem });
            var start = FinanceListEndpoints.Start(first);
            var end = FinanceListEndpoints.Start(last.AddDays(1));
            var payments = await db.Payments.AsNoTracking().Where(item => item.WorkspaceId == workspaceId
                    && item.ReceivedAt >= start && item.ReceivedAt < end)
                .Select(item => new CollectionPayment(item.Id, item.ReceivedAt, item.Method, item.Amount)).ToListAsync(ct);
            var expenses = await Active(db, workspaceId).AsNoTracking().Where(item => item.SpentOn >= first && item.SpentOn <= last)
                .OrderBy(item => item.SpentOn).ThenBy(item => item.Id).ToListAsync(ct);
            var report = ProfitReport.Build(payments,
                expenses.Select(item => new ExpenseAmount(item.Category, item.SpentOn, item.Amount)).ToArray());
            return Results.Ok(new { from = first, to = last, report.Income, report.Expense, report.Net, report.ByMonth, report.ByCategory,
                expenses = await ToViewsAsync(db, expenses, ct) });
        });
    }

    private static IQueryable<Expense> Active(CourseManagementDbContext db, Guid workspaceId) =>
        db.Expenses.Where(item => item.WorkspaceId == workspaceId && item.CancelledAt == null);

    private static ExpenseView ToView(Expense item) =>
        new(item.Id, item.Category.ToString(), item.Amount, item.SpentOn, item.Description, item.SeriesId is not null);

    /// <summary>With the teacher's name where the expense is a payment to a teacher; the name is not stored with the expense.</summary>
    private static async Task<IReadOnlyList<ExpenseView>> ToViewsAsync(CourseManagementDbContext db, IReadOnlyCollection<Expense> items, CancellationToken ct)
    {
        var teacherIds = items.Where(item => item.TeacherUserId is not null).Select(item => item.TeacherUserId!.Value).Distinct().ToArray();
        var names = await db.UserProfiles.AsNoTracking().Where(item => Enumerable.Contains(teacherIds, item.UserId))
            .ToDictionaryAsync(item => item.UserId, item => item.DisplayName, ct);
        return items.Select(item => item.TeacherUserId is Guid teacher
            ? ToView(item) with { TeacherName = names.GetValueOrDefault(teacher) ?? "Öğretmen", PayMonth = item.PayMonth } : ToView(item)).ToArray();
    }

    private static IResult Repeated(Expense existing, Guid workspaceId, CreateExpenseRequest request) =>
        existing.WorkspaceId == workspaceId && existing.CancelledAt is null && existing.Category == request.Category
        && existing.Amount == request.Amount && existing.SpentOn == request.SpentOn && existing.SeriesId is not null == request.Months > 1
            ? Results.Ok(new { expense = ToView(existing), count = request.Months })
            : Results.Conflict(new { code = "Expense.IdempotencyConflict" });

    private static void Audit(CourseManagementDbContext db, Guid workspaceId, ClaimsPrincipal user, Guid targetId, string action) =>
        db.AuditEntries.Add(WorkspaceAuditEntry.Create(workspaceId, AssignmentEndpoints.UserId(user), targetId, action));

    private static Task<bool> IsOwner(CourseManagementDbContext db, Guid workspaceId, ClaimsPrincipal user, CancellationToken ct)
    {
        var userId = AssignmentEndpoints.UserId(user);
        return db.Workspaces.AnyAsync(item => item.Id == workspaceId && item.OwnerUserId == userId, ct);
    }
}
