using System.Security.Claims;
using Coaching.Application.Authorization;
using Coaching.Application.Finance;
using Coaching.Domain.Entities;
using Coaching.Infrastructure.Data;
using Coaching.Infrastructure.Finance;
using EduPlatform.Shared.Kernel.Exceptions;
using EduPlatform.Shared.Security.Interfaces;
using Microsoft.EntityFrameworkCore;
using Shared.IntegrationTests.Fixtures;

namespace Identity.API.IntegrationTests;

[Collection("Database")]
public sealed class CoachingExpenseServiceTests(PostgresFixture postgres)
{
    // 23:30 UTC on 30 January is already 31 January in Turkey.
    private static readonly DateOnly Today = new(2026, 1, 31);
    private static readonly Clock Time = new();
    private static readonly DateOnly YearEnd = Today.AddDays(366);
    private static CoachingExpenseCreate Rent(int months = 1, decimal amount = 1000m, DateOnly? on = null) =>
        new(Guid.NewGuid(), CoachingExpenseCategory.Rent, " Ofis kirası ", amount, on ?? Today, months);
    private CoachingDbContext Open() => new(new DbContextOptionsBuilder<CoachingDbContext>().UseNpgsql(postgres.ConnectionString, x => x.EnableRetryOnFailure()).Options);
    private static CoachingExpenseService For(CoachingDbContext db, Actor actor, Guid? institution = null) => new(db, actor, new Scope(new(false, institution, [])), Time);

    private async Task Run(Func<CoachingDbContext, Task> test)
    {
        await using var db = Open(); await db.Database.EnsureDeletedAsync(); await db.Database.EnsureCreatedAsync();
        try { await test(db); } finally { await db.Database.EnsureDeletedAsync(); }
    }

    [Fact]
    public Task AMonthlyExpenseGetsOneRecordAMonthAndTheSameRequestIsNotEnteredTwice() => Run(async db => {
        var service = For(db, new(Guid.NewGuid(), "Teacher")); var request = Rent(4);
        var rows = await service.CreateAsync(request);
        Assert.Equal([new(2026, 1, 31), new(2026, 2, 28), new(2026, 3, 31), new(2026, 4, 30)], rows.Select(x => x.SpentOn));
        Assert.All(rows, x => Assert.Equal(("Ofis kirası", 4), (x.Description, x.SeriesCount)));
        Assert.Equal(rows.Select(x => x.Id), (await service.CreateAsync(request)).Select(x => x.Id)); Assert.Equal(4, await db.CoachingExpenses.CountAsync());
        await Assert.ThrowsAsync<BusinessRuleException>(() => service.CreateAsync(request with { Amount = 5m }));
        await Assert.ThrowsAsync<BusinessRuleException>(() => service.CreateAsync(request with { Months = 3 }));
        foreach (var bad in new[] { Rent(0), Rent(13), Rent(amount: 0m), Rent(amount: 1.001m), Rent(on: Today.AddYears(1).AddDays(1)), Rent(on: Today.AddYears(-6)), Rent(12, on: Today.AddMonths(2)),
            Rent() with { Category = 0 }, Rent() with { Category = CoachingExpenseCategory.Other, Description = " " }, Rent() with { RequestId = Guid.Empty } })
            await Assert.ThrowsAnyAsync<ArgumentException>(() => service.CreateAsync(bad));
        Assert.Equal(4, await db.CoachingExpenses.CountAsync());
    });

    [Fact]
    public Task CancellingKeepsTheRecordAndCanStopTheFollowingMonths() => Run(async db => {
        var service = For(db, new(Guid.NewGuid(), "Teacher")); var rows = await service.CreateAsync(Rent(4)); var single = Assert.Single(await service.CreateAsync(Rent(amount: 50m)));
        await Assert.ThrowsAsync<ArgumentException>(() => service.CancelAsync(rows[0].Id, new(rows[0].Version, " ")));
        Assert.Equal(1, await service.CancelAsync(rows[2].Id, new(rows[2].Version, "Mart indirimli")));
        await Assert.ThrowsAsync<BusinessRuleException>(() => service.CancelAsync(rows[2].Id, new(rows[2].Version + 1, "Yeniden")));
        await Assert.ThrowsAsync<BusinessRuleException>(() => service.CancelAsync(rows[1].Id, new(rows[1].Version + 1, "Eski sürüm")));
        Assert.Equal(2, await service.CancelAsync(rows[1].Id, new(rows[1].Version, "Taşındık", AndLater: true)));
        var list = await service.GetAsync(Today, YearEnd);
        Assert.Equal((1050m, 5), (list.Total, list.TotalCount)); Assert.Equal(new CoachingExpenseCategoryTotal(CoachingExpenseCategory.Rent, 1050m), Assert.Single(list.Categories));
        Assert.Equal("Mart indirimli", list.Items.Single(x => x.Id == rows[2].Id).CancellationReason); Assert.False(list.Items.Single(x => x.Id == single.Id).IsCancelled);
    });

    [Fact]
    public Task NetIncomeIsReceiptsLessTheExpensesOfTheMonthUpToToday() => Run(async db => {
        var coach = Guid.NewGuid(); var service = For(db, new(coach, "Teacher")); var now = Time.GetUtcNow().UtcDateTime;
        async Task Fee(Guid? owner, Guid? institution, params (decimal Amount, DateOnly On)[] receipts) {
            var fee = CoachingFeeAgreement.Create(Guid.NewGuid(), Guid.NewGuid(), institution, owner, coach, "Koçluk", 9000m, [new(Today, 9000m)], now);
            foreach (var receipt in receipts) fee.AddPayment(Guid.NewGuid(), coach, receipt.Amount, CoachingFeePaymentMethod.Cash, receipt.On, now, null);
            db.Add(fee); await db.SaveChangesAsync();
        }
        await Fee(coach, null, (3000m, Today), (500m, new(2025, 12, 5)), (70m, new(2025, 1, 31))); await Fee(Guid.NewGuid(), null, (800m, Today)); await Fee(null, Guid.NewGuid(), (900m, Today));
        await service.CreateAsync(Rent(3)); await service.CreateAsync(Rent(amount: 700m, on: new(2025, 12, 1))); await service.CreateAsync(Rent(amount: 60m, on: new(2025, 1, 31)));
        var wrong = Assert.Single(await service.CreateAsync(Rent(amount: 5m))); await service.CancelAsync(wrong.Id, new(wrong.Version, "Yanlış"));
        var net = await service.GetNetAsync();
        Assert.Equal((12, new CoachingNetMonth(2025, 2, 0m, 0m, 0m)), (net.Months.Count, net.Months[0]));
        Assert.Equal([new(2025, 12, 500m, 700m, -200m), new(2026, 1, 3000m, 1000m, 2000m)], net.Months.TakeLast(2));
        Assert.Equal((3500m, 1700m, 1800m, 2000m, 2), (net.Collected, net.Spent, net.Net, net.Planned, net.PlannedCount));
    });

    [Fact]
    public Task EachCoachAndInstitutionSeesOnlyItsOwnExpenses() => Run(async db => {
        var institution = Guid.NewGuid(); Actor coach = new(Guid.NewGuid(), "Teacher"), manager = new(Guid.NewGuid(), "InstitutionAdmin"), owner = new(Guid.NewGuid(), "InstitutionOwner");
        var mine = Assert.Single(await For(db, coach).CreateAsync(Rent())); var theirs = Assert.Single(await For(db, manager, institution).CreateAsync(Rent(amount: 20m)));
        Assert.Equal(mine.Id, Assert.Single((await For(db, coach).GetAsync(Today, Today)).Items).Id);
        Assert.Equal(theirs.Id, Assert.Single((await For(db, owner, institution).GetAsync(Today, Today)).Items).Id);
        Assert.Equal(0, (await For(db, new(Guid.NewGuid(), "Teacher")).GetAsync(Today, Today)).TotalCount); Assert.Equal(0, (await For(db, manager, Guid.NewGuid()).GetAsync(Today, Today)).TotalCount);
        Assert.Equal(0m, (await For(db, new(Guid.NewGuid(), "Teacher")).GetNetAsync()).Spent);
        await Assert.ThrowsAsync<BusinessRuleException>(() => For(db, coach).CancelAsync(theirs.Id, new(theirs.Version, "Başkasının")));
        await Assert.ThrowsAsync<BusinessRuleException>(() => For(db, manager, institution).CancelAsync(mine.Id, new(mine.Version, "Başkasının")));
        foreach (var role in new[] { "Student", "Parent", "SystemAdmin" }) {
            var service = For(db, new(coach.UserId!.Value, role));
            await Assert.ThrowsAsync<BusinessRuleException>(() => service.GetAsync(Today, Today)); await Assert.ThrowsAsync<BusinessRuleException>(() => service.GetNetAsync());
            await Assert.ThrowsAsync<BusinessRuleException>(() => service.CreateAsync(Rent()));
        }
        await Assert.ThrowsAsync<BusinessRuleException>(() => For(db, manager).GetNetAsync());
    });

    [Fact]
    public Task TheListIsFilteredAndPaged() => Run(async db => {
        var service = For(db, new(Guid.NewGuid(), "Teacher")); await service.CreateAsync(Rent()); await service.CreateAsync(Rent(on: Today.AddDays(-1)));
        await service.CreateAsync(new(Guid.NewGuid(), CoachingExpenseCategory.Transport, null, 40m, Today));
        var page = await service.GetAsync(Today.AddDays(-1), Today, CoachingExpenseCategory.Rent, 2, 1);
        Assert.Equal((2000m, 2, Today.AddDays(-1)), (page.Total, page.TotalCount, Assert.Single(page.Items).SpentOn));
        Assert.Equal([CoachingExpenseCategory.Rent, CoachingExpenseCategory.Transport], (await service.GetAsync(Today, Today)).Categories.Select(x => x.Category));
        await Assert.ThrowsAsync<ArgumentException>(() => service.GetAsync(Today, Today.AddDays(-1))); await Assert.ThrowsAsync<ArgumentException>(() => service.GetAsync(Today, Today.AddDays(367)));
        await Assert.ThrowsAsync<ArgumentException>(() => service.GetAsync(Today, Today, pageSize: 101));
    });

    private sealed class Clock : TimeProvider { public override DateTimeOffset GetUtcNow() => new(2026, 1, 30, 23, 30, 0, TimeSpan.Zero); }
    private sealed class Actor(Guid id, params string[] roles) : ICurrentUserService {
        public Guid? UserId => id; public IEnumerable<string> Roles => roles;
        public string? Email => null; public string? FullName => null; public bool IsAuthenticated => true; public ClaimsPrincipal? User => null;
    }
    private sealed class Scope(CoachingAdminScope value) : ICoachingAdminScopeAuthorization {
        public Task<CoachingAdminScope> RequireReadScopeAsync(CancellationToken ct) => Task.FromResult(value);
    }
}
