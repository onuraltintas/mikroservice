using System.Globalization;
using System.Security.Claims;
using CourseManagement.Domain;
using CourseManagement.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace CourseManagement.API;

public sealed record SetTeacherPayRuleRequest(TeacherPayKind Kind, decimal Rate, DateOnly StartsOn);
public sealed record PayTeacherRequest(Guid Id, string Month, decimal Amount, DateOnly PaidOn);
public sealed record TeacherPayVisibilityRequest(bool Visible);
public sealed record TeacherPayRuleView(Guid Id, string Kind, decimal Rate, DateOnly StartsOn);
public sealed record TeacherPayLineView(string Kind, decimal Rate, decimal Quantity, decimal Amount);
public sealed record TeacherPayLessonView(DateTimeOffset StartsAt, int Minutes, string CourseName, string? GroupName);
public sealed record TeacherPayPaymentView(Guid Id, decimal Amount, DateOnly PaidOn);
/// <summary>Lessons are listed only when the pay depends on them.</summary>
public sealed record TeacherPayStatement(Guid TeacherUserId, string? TeacherName, bool IsActive, IReadOnlyList<TeacherPayRuleView> Rules,
    IReadOnlyList<TeacherPayLineView> Lines, IReadOnlyList<TeacherPayLessonView> Lessons, IReadOnlyList<TeacherPayPaymentView> Payments,
    decimal Earned, decimal Paid, decimal Remaining);

/// <summary>What teachers earn and were paid, month by month (23.12.2026). The owner's; a teacher sees their own when the owner allows it.</summary>
public static class TeacherPayEndpoints
{
    public static void MapTeacherPayEndpoints(this RouteGroupBuilder api)
    {
        api.MapGet("/workspaces/{workspaceId:guid}/finance/teacher-pay", async (Guid workspaceId, string? month, ClaimsPrincipal user,
            CourseManagementDbContext db, CancellationToken ct) =>
        {
            var workspace = await OwnedAsync(db, workspaceId, user, ct);
            if (workspace is null) return Results.NotFound();
            if (!TryMonth(month, out var first)) return Results.BadRequest(new { code = "TeacherPay.InvalidMonth" });
            var (teachers, unassigned) = await StatementsAsync(db, workspaceId, first, null, ct);
            return Results.Ok(new { month = Key(first), workspace.TeachersSeePay, teachers, unassigned });
        });

        api.MapPut("/workspaces/{workspaceId:guid}/finance/teacher-pay/visibility", async (Guid workspaceId, TeacherPayVisibilityRequest request,
            ClaimsPrincipal user, CourseManagementDbContext db, CancellationToken ct) =>
        {
            var workspace = await OwnedAsync(db, workspaceId, user, ct);
            if (workspace is null) return Results.NotFound();
            workspace.SetTeachersSeePay(request.Visible);
            Audit(db, workspaceId, user, workspaceId, "TeacherPay.VisibilityChanged");
            await db.SaveChangesAsync(ct);
            return Results.Ok(new { workspace.TeachersSeePay });
        });

        // Setting a rule for a day that already has one replaces it.
        api.MapPut("/workspaces/{workspaceId:guid}/finance/teacher-pay/{teacherId:guid}/rule", async (Guid workspaceId, Guid teacherId,
            SetTeacherPayRuleRequest request, ClaimsPrincipal user, CourseManagementDbContext db, CancellationToken ct) =>
        {
            if (await OwnedAsync(db, workspaceId, user, ct) is null || !await IsStaffAsync(db, workspaceId, teacherId, true, ct)) return Results.NotFound();
            if (!TeacherPayRule.IsValid(request.Kind, request.Rate, request.StartsOn)) return Results.BadRequest(new { code = "TeacherPay.InvalidRule" });
            var rule = await SetRuleAsync(db, workspaceId, teacherId, request.Kind, request.Rate, request.StartsOn, ct);
            Audit(db, workspaceId, user, teacherId, "TeacherPay.RuleSet");
            try { await db.SaveChangesAsync(ct); }
            catch (DbUpdateException exception) when (IsUniqueViolation(exception)) { return Results.Conflict(new { code = "TeacherPay.RuleConflict" }); }
            return Results.Ok(ToView(rule));
        });

        api.MapDelete("/workspaces/{workspaceId:guid}/finance/teacher-pay/rules/{ruleId:guid}", async (Guid workspaceId, Guid ruleId,
            ClaimsPrincipal user, CourseManagementDbContext db, CancellationToken ct) =>
        {
            if (await OwnedAsync(db, workspaceId, user, ct) is null) return Results.NotFound();
            var rule = await db.TeacherPayRules.SingleOrDefaultAsync(item => item.Id == ruleId && item.WorkspaceId == workspaceId, ct);
            if (rule is null) return Results.NotFound();
            db.TeacherPayRules.Remove(rule);
            Audit(db, workspaceId, user, rule.TeacherUserId, "TeacherPay.RuleRemoved");
            await db.SaveChangesAsync(ct);
            return Results.NoContent();
        });

        // The payment is a salary expense; it is corrected or deleted among the expenses. Paying more than earned is allowed (an advance).
        api.MapPost("/workspaces/{workspaceId:guid}/finance/teacher-pay/{teacherId:guid}/payments", async (Guid workspaceId, Guid teacherId,
            PayTeacherRequest request, ClaimsPrincipal user, CourseManagementDbContext db, CancellationToken ct) =>
        {
            if (await OwnedAsync(db, workspaceId, user, ct) is null || !await IsStaffAsync(db, workspaceId, teacherId, false, ct)) return Results.NotFound();
            if (request.Id == Guid.Empty || string.IsNullOrEmpty(request.Month) || !TryMonth(request.Month, out var month)
                || !Expense.IsValid(ExpenseCategory.Salary, request.Amount, request.PaidOn, null))
                return Results.BadRequest(new { code = "Expense.InvalidInput" });
            var existing = await db.Expenses.AsNoTracking().SingleOrDefaultAsync(item => item.Id == request.Id, ct);
            if (existing is not null)
                return existing.WorkspaceId == workspaceId && existing.TeacherUserId == teacherId && existing.PayMonth == month
                    && existing.Amount == request.Amount && existing.SpentOn == request.PaidOn && existing.CancelledAt is null
                    ? Results.Ok(ToView(existing)) : Results.Conflict(new { code = "Expense.IdempotencyConflict" });
            var payment = Expense.CreateTeacherPayment(request.Id, workspaceId, AssignmentEndpoints.UserId(user), teacherId, month,
                request.Amount, request.PaidOn, DateTimeOffset.UtcNow);
            db.Expenses.Add(payment);
            Audit(db, workspaceId, user, payment.Id, "TeacherPay.Paid");
            try { await db.SaveChangesAsync(ct); }
            catch (DbUpdateException exception) when (IsUniqueViolation(exception)) { return Results.Conflict(new { code = "Expense.IdempotencyConflict" }); }
            return Results.Created($"/api/course-management/v1/workspaces/{workspaceId}/finance/expenses/{payment.Id}", ToView(payment));
        });

        api.MapGet("/workspaces/{workspaceId:guid}/me/pay", async (Guid workspaceId, string? month, ClaimsPrincipal user,
            CourseManagementDbContext db, CancellationToken ct) =>
        {
            var userId = AssignmentEndpoints.UserId(user);
            if (!await db.Workspaces.AnyAsync(item => item.Id == workspaceId && item.TeachersSeePay, ct)
                || !await IsStaffAsync(db, workspaceId, userId, true, ct)) return Results.NotFound();
            if (!TryMonth(month, out var first)) return Results.BadRequest(new { code = "TeacherPay.InvalidMonth" });
            var (teachers, _) = await StatementsAsync(db, workspaceId, first, userId, ct);
            return Results.Ok(new { month = Key(first), statement = teachers.Single() });
        });
    }

    /// <summary>A teacher who leaves the institution earns nothing from the next day on; rules set for later days go too.</summary>
    internal static async Task StopAsync(CourseManagementDbContext db, Guid workspaceId, Guid teacherId, CancellationToken ct)
    {
        var tomorrow = TeacherPay.DayOf(DateTimeOffset.UtcNow).AddDays(1);
        var rules = await db.TeacherPayRules.Where(item => item.WorkspaceId == workspaceId && item.TeacherUserId == teacherId).ToListAsync(ct);
        if (rules.Count == 0) return;
        db.TeacherPayRules.RemoveRange(rules.Where(item => item.StartsOn > tomorrow));
        if (TeacherPay.RuleOn(rules, tomorrow) is { Kind: not TeacherPayKind.None })
            await SetRuleAsync(db, workspaceId, teacherId, TeacherPayKind.None, 0m, tomorrow, ct);
    }

    private static async Task<TeacherPayRule> SetRuleAsync(CourseManagementDbContext db, Guid workspaceId, Guid teacherId,
        TeacherPayKind kind, decimal rate, DateOnly startsOn, CancellationToken ct)
    {
        var rule = await db.TeacherPayRules.SingleOrDefaultAsync(item => item.WorkspaceId == workspaceId
            && item.TeacherUserId == teacherId && item.StartsOn == startsOn, ct);
        if (rule is null) db.TeacherPayRules.Add(rule = TeacherPayRule.Create(workspaceId, teacherId, kind, rate, startsOn, DateTimeOffset.UtcNow));
        else rule.Change(kind, rate);
        return rule;
    }

    /// <summary>Unassigned: money collected in the month that belongs to no teacher's student, so no percentage counts it.</summary>
    private static async Task<(IReadOnlyList<TeacherPayStatement> Teachers, decimal Unassigned)> StatementsAsync(CourseManagementDbContext db,
        Guid workspaceId, DateOnly month, Guid? only, CancellationToken ct)
    {
        var start = FinanceListEndpoints.Start(month);
        var end = FinanceListEndpoints.Start(month.AddMonths(1));
        var rules = await db.TeacherPayRules.AsNoTracking().Where(item => item.WorkspaceId == workspaceId
            && (only == null || item.TeacherUserId == only)).ToListAsync(ct);
        var payments = await db.Expenses.AsNoTracking().Where(item => item.WorkspaceId == workspaceId && item.PayMonth == month
            && item.TeacherUserId != null && item.CancelledAt == null && (only == null || item.TeacherUserId == only))
            .OrderBy(item => item.SpentOn).ThenBy(item => item.Id).ToListAsync(ct);
        var members = await db.Memberships.AsNoTracking().Where(item => item.WorkspaceId == workspaceId && item.IsActive
            && item.Role != WorkspaceRole.Student && (only == null || item.UserId == only)).Select(item => item.UserId).ToListAsync(ct);
        var lessons = await (from lesson in db.LessonSessions.AsNoTracking()
            join course in db.Courses.AsNoTracking() on lesson.CourseId equals course.Id
            where lesson.WorkspaceId == workspaceId && lesson.Status == LessonSessionStatus.Completed && lesson.StartsAt >= start && lesson.StartsAt < end
                && (only == null || lesson.TeacherUserId == only)
            orderby lesson.StartsAt
            select new { lesson.TeacherUserId, lesson.StartsAt, lesson.EndsAt, CourseName = course.Name,
                GroupName = db.Groups.Where(item => item.Id == lesson.GroupId).Select(item => item.Name).FirstOrDefault() }).ToListAsync(ct);

        var received = await db.Payments.AsNoTracking().Where(item => item.WorkspaceId == workspaceId && item.ReceivedAt >= start && item.ReceivedAt < end)
            .Select(item => new { item.Id, item.ReceivedAt, item.Amount }).ToDictionaryAsync(item => item.Id, ct);
        var receivedIds = received.Keys.ToArray();
        var shares = await db.PaymentTeacherShares.AsNoTracking().Where(item => Enumerable.Contains(receivedIds, item.PaymentId)).ToListAsync(ct);
        // Payments from before shares were kept (or with no teacher at the time) are matched to today's groups.
        var matched = shares.Select(item => item.PaymentId).ToHashSet();
        var openIds = receivedIds.Where(id => !matched.Contains(id)).ToArray();
        var allocations = await db.PaymentAllocations.AsNoTracking().Where(item => Enumerable.Contains(openIds, item.PaymentId))
            .Select(item => new { item.PaymentId, item.InstallmentId, item.Amount }).ToListAsync(ct);
        shares.AddRange(await PaymentTeacherShares.ResolveAsync(db, workspaceId,
            allocations.Select(item => (item.PaymentId, item.InstallmentId, item.Amount)).ToArray(), ct));

        var ids = members.Concat(rules.Where(item => item.StartsOn < month.AddMonths(1) && item.Kind != TeacherPayKind.None).Select(item => item.TeacherUserId))
            .Concat(payments.Select(item => item.TeacherUserId!.Value)).Distinct().ToArray();
        var names = await db.UserProfiles.AsNoTracking().Where(item => Enumerable.Contains(ids, item.UserId))
            .ToDictionaryAsync(item => item.UserId, item => item.DisplayName, ct);
        var statements = ids.Select(id =>
        {
            var own = rules.Where(item => item.TeacherUserId == id).OrderBy(item => item.StartsOn).ToArray();
            var taught = lessons.Where(item => item.TeacherUserId == id).ToArray();
            var lines = TeacherPay.ForMonth(month, own, taught.Select(item => new TaughtLesson(item.StartsAt, item.EndsAt)).ToArray(),
                shares.Where(item => item.TeacherUserId == id).Select(item => new CollectedShare(received[item.PaymentId].ReceivedAt, item.Amount)).ToArray());
            var paid = payments.Where(item => item.TeacherUserId == id).ToArray();
            var earned = lines.Sum(item => item.Amount);
            var byLesson = lines.Any(item => item.Kind is TeacherPayKind.PerLesson or TeacherPayKind.PerHour);
            return new TeacherPayStatement(id, names.GetValueOrDefault(id), members.Contains(id), own.Select(ToView).ToArray(),
                lines.Select(item => new TeacherPayLineView(item.Kind.ToString(), item.Rate, item.Quantity, item.Amount)).ToArray(),
                byLesson ? taught.Select(item => new TeacherPayLessonView(item.StartsAt, (int)(item.EndsAt - item.StartsAt).TotalMinutes, item.CourseName, item.GroupName)).ToArray() : [],
                paid.Select(ToView).ToArray(), earned, paid.Sum(item => item.Amount), earned - paid.Sum(item => item.Amount));
        }).Where(item => item.IsActive || item.Lines.Count > 0 || item.Payments.Count > 0)
            .OrderBy(item => item.TeacherName, StringComparer.Create(CultureInfo.GetCultureInfo("tr-TR"), true)).ThenBy(item => item.TeacherUserId).ToArray();
        return (statements, received.Values.Sum(item => item.Amount) - shares.Sum(item => item.Amount));
    }

    /// <summary>"2026-12"; this month in Türkiye when not given.</summary>
    private static bool TryMonth(string? value, out DateOnly month)
    {
        var today = TeacherPay.DayOf(DateTimeOffset.UtcNow);
        month = new DateOnly(today.Year, today.Month, 1);
        return string.IsNullOrEmpty(value)
            || DateOnly.TryParseExact($"{value}-01", "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out month) && month.Year is >= 2000 and <= 2100;
    }
    private static string Key(DateOnly month) => month.ToString("yyyy-MM", CultureInfo.InvariantCulture);

    private static Task<bool> IsStaffAsync(CourseManagementDbContext db, Guid workspaceId, Guid userId, bool active, CancellationToken ct) =>
        db.Memberships.AnyAsync(item => item.WorkspaceId == workspaceId && item.UserId == userId && item.Role != WorkspaceRole.Student && (!active || item.IsActive), ct);

    private static Task<Workspace?> OwnedAsync(CourseManagementDbContext db, Guid workspaceId, ClaimsPrincipal user, CancellationToken ct)
    {
        var userId = AssignmentEndpoints.UserId(user);
        return db.Workspaces.SingleOrDefaultAsync(item => item.Id == workspaceId && item.OwnerUserId == userId, ct);
    }

    private static TeacherPayRuleView ToView(TeacherPayRule rule) => new(rule.Id, rule.Kind.ToString(), rule.Rate, rule.StartsOn);
    private static TeacherPayPaymentView ToView(Expense item) => new(item.Id, item.Amount, item.SpentOn);
    private static bool IsUniqueViolation(DbUpdateException exception) => exception.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation };
    private static void Audit(CourseManagementDbContext db, Guid workspaceId, ClaimsPrincipal user, Guid targetId, string action) =>
        db.AuditEntries.Add(WorkspaceAuditEntry.Create(workspaceId, AssignmentEndpoints.UserId(user), targetId, action));
}
