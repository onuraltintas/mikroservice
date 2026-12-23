using System.Security.Claims;
using Coaching.Application.Authorization;
using Coaching.Application.Finance;
using Coaching.Application.Interfaces;
using Coaching.Application.Profiles;
using Coaching.Domain.Entities;
using Coaching.Domain.Profiles;
using Coaching.Infrastructure.Data;
using Coaching.Infrastructure.Finance;
using EduPlatform.Shared.Contracts.Coaching;
using EduPlatform.Shared.Kernel.Exceptions;
using EduPlatform.Shared.Security.Interfaces;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using System.Data.Common;
using Shared.IntegrationTests.Fixtures;

namespace Identity.API.IntegrationTests;

[Collection("Database")]
public sealed class CoachingFeeServiceTests(PostgresFixture postgres)
{
    private static readonly DateOnly Today = new(2026, 10, 13);
    private static readonly Clock Time = new();
    private static CoachingFeeCreate Input() => new(Guid.NewGuid(), "Koçluk dönemi", 1000m, [new(Today.AddDays(-1), 400m), new(Today.AddMonths(1), 600m)]);
    private DbContextOptions<CoachingDbContext> Options => new DbContextOptionsBuilder<CoachingDbContext>()
        .UseNpgsql(postgres.ConnectionString, x => x.EnableRetryOnFailure()).Options;

    [Fact]
    public async Task ReceivablesRetainUnpaidFormerStudentsAndExcludeForeignClosedOrCancelledFees()
    {
        await using var db = new CoachingDbContext(Options); await db.Database.EnsureDeletedAsync(); await db.Database.EnsureCreatedAsync();
        try {
            var student = Guid.NewGuid(); var institution = Guid.NewGuid(); var actor = new Actor(Guid.NewGuid(), "InstitutionAdmin");
            var scope = new Scope(new(false, institution, [student]));
            var service = new CoachingFeeService(db, actor, new Identity(student), scope, Time);
            var unpaid = await service.CreateAsync(student, Input());
            var closed = await service.CreateAsync(student, Input());
            await service.PayAsync(student, closed.Id, new(Guid.NewGuid(), closed.Version, 1000m, CoachingFeePaymentMethod.Cash, Today, null));
            var cancelled = await service.CreateAsync(student, Input()); await service.CancelAsync(student, cancelled.Id, new(cancelled.Version, "Vazgeçildi"));
            scope.Value = new(false, Guid.NewGuid(), [student]); await service.CreateAsync(student, Input());
            scope.Value = new(false, institution, []);
            var rows = await service.GetReceivablesAsync(pageSize: 1);
            Assert.Equal(1, rows.TotalCount); Assert.Equal(unpaid.Id, Assert.Single(rows.Items).Id);
            Assert.Equal(1000m, rows.Balance); Assert.Equal(400m, rows.OverdueAmount);
            Assert.Empty((await service.GetReceivablesAsync(pageNumber: 2, pageSize: 1)).Items);
            await Assert.ThrowsAsync<ArgumentException>(() => service.GetReceivablesAsync(pageSize: 101));
            actor.Roles = ["Student"]; actor.UserId = student;
            await Assert.ThrowsAsync<BusinessRuleException>(() => service.GetReceivablesAsync());
        } finally { await db.Database.EnsureDeletedAsync(); }
    }

    [Fact]
    public async Task SummaryCountsNetReceiptsAndUnpaidInstallmentsByMonthWithinTheCoachsOwnFees()
    {
        await using var db = new CoachingDbContext(Options); await db.Database.EnsureDeletedAsync(); await db.Database.EnsureCreatedAsync();
        try {
            var student = Guid.NewGuid(); var actor = new Actor(Guid.NewGuid(), "Teacher");
            var service = new CoachingFeeService(db, actor, new Identity(student), new Scope(CoachingAdminScope.Global), Time);
            // Overdue 400, today 100, next month 300, later than six months 200.
            var fee = await service.CreateAsync(student, new(Guid.NewGuid(), "Dönem", 1000m,
                [new(Today.AddDays(-1), 400m), new(Today, 100m), new(Today.AddMonths(1), 300m), new(Today.AddMonths(6), 200m)]));
            fee = await service.PayAsync(student, fee.Id, new(Guid.NewGuid(), fee.Version, 150m, CoachingFeePaymentMethod.Cash, Today.AddMonths(-1), null));
            fee = await service.PayAsync(student, fee.Id, new(Guid.NewGuid(), fee.Version, 50m, CoachingFeePaymentMethod.BankTransfer, Today, null));
            var mistake = Guid.NewGuid(); fee = await service.PayAsync(student, fee.Id, new(mistake, fee.Version, 80m, CoachingFeePaymentMethod.Cash, Today, null));
            fee = await service.ReverseAsync(student, fee.Id, mistake, new(Guid.NewGuid(), fee.Version, Today, "Hatalı"));
            await service.PayAsync(student, fee.Id, new(Guid.NewGuid(), fee.Version, 10m, CoachingFeePaymentMethod.Cash, Today.AddMonths(-12), null));
            var cancelled = await service.CreateAsync(student, Input()); await service.CancelAsync(student, cancelled.Id, new(cancelled.Version, "Vazgeçildi"));

            var summary = await service.GetSummaryAsync();
            Assert.Equal(12, summary.Collected.Count); Assert.Equal((2025, 11), (summary.Collected[0].Year, summary.Collected[0].Month));
            Assert.Equal(new CoachingCollectedMonth(2026, 9, 150m, 0m, 150m), summary.Collected[10]);
            Assert.Equal(new CoachingCollectedMonth(2026, 10, 0m, 50m, 50m), summary.Collected[11]);
            Assert.Equal(200m, summary.CollectedTotal);
            Assert.Equal([100m, 300m, 0m, 0m, 0m, 0m], summary.Expected.Select(x => x.Amount)); Assert.Equal(1, summary.Expected[0].InstallmentCount);
            Assert.Equal(200m, summary.ExpectedLater); Assert.Equal(190m, summary.OverdueAmount);
            Assert.Equal((await service.GetReceivablesAsync()).Balance, summary.OverdueAmount + summary.Expected.Sum(x => x.Amount) + summary.ExpectedLater);

            var other = await new CoachingFeeService(db, new Actor(Guid.NewGuid(), "Teacher"), new Identity(student), new Scope(CoachingAdminScope.Global), Time).GetSummaryAsync();
            Assert.Equal(0m, other.CollectedTotal + other.OverdueAmount + other.ExpectedLater + other.Expected.Sum(x => x.Amount));
            actor.Roles = ["Student"]; actor.UserId = student;
            await Assert.ThrowsAsync<BusinessRuleException>(() => service.GetSummaryAsync());
        } finally { await db.Database.EnsureDeletedAsync(); }
    }

    [Fact]
    public async Task ListsFilterByStudentAndMethodWithoutLeavingTheCoachsScope()
    {
        await using var db = new CoachingDbContext(Options); await db.Database.EnsureDeletedAsync(); await db.Database.EnsureCreatedAsync();
        try {
            Guid first = Guid.NewGuid(), second = Guid.NewGuid(); var actor = new Actor(Guid.NewGuid(), "Teacher");
            CoachingFeeService For(Guid student, Actor who) => new(db, who, new Identity(student), new Scope(CoachingAdminScope.Global), Time, new Directory(first));
            async Task Fee(Guid student, Actor who, decimal cash, decimal bank) {
                var service = For(student, who); var fee = await service.CreateAsync(student, Input());
                fee = await service.PayAsync(student, fee.Id, new(Guid.NewGuid(), fee.Version, cash, CoachingFeePaymentMethod.Cash, Today, null));
                await service.PayAsync(student, fee.Id, new(Guid.NewGuid(), fee.Version, bank, CoachingFeePaymentMethod.BankTransfer, Today, null));
            }
            await Fee(first, actor, 10m, 20m); await Fee(second, actor, 30m, 40m); var foreign = Guid.NewGuid(); await Fee(foreign, new Actor(Guid.NewGuid(), "Teacher"), 50m, 60m);
            var mine = For(first, actor);
            var cash = await mine.GetCashAsync(Today, Today, student: first, method: CoachingFeePaymentMethod.BankTransfer);
            Assert.Equal((0m, 20m, 1), (cash.CashTotal, cash.BankTransferTotal, cash.TotalCount));
            Assert.Equal(970m, (await mine.GetReceivablesAsync(student: first)).Balance);
            Assert.Equal(0, (await mine.GetCashAsync(Today, Today, student: foreign)).TotalCount); Assert.Equal(0m, (await mine.GetReceivablesAsync(student: foreign)).Balance);
            Assert.Equal([new(first, "Ali Kaya"), new(second, null)], await mine.GetStudentsAsync());
            await Assert.ThrowsAsync<BusinessRuleException>(() => mine.GetCoachesAsync(Today, Today));
            actor.Roles = ["SystemAdmin"]; await Assert.ThrowsAsync<BusinessRuleException>(() => mine.GetStudentsAsync());
        } finally { await db.Database.EnsureDeletedAsync(); }
    }

    [Fact]
    public async Task TheInstitutionSeesEachStudentsMoneyOnceUnderTheCoachOfToday()
    {
        await using var db = new CoachingDbContext(Options); await db.Database.EnsureDeletedAsync(); await db.Database.EnsureCreatedAsync();
        try {
            var institution = Guid.NewGuid(); Guid coach = Guid.NewGuid(), former = Guid.NewGuid(), other = Guid.NewGuid();
            Guid moved = Guid.NewGuid(), shared = Guid.NewGuid(), alone = Guid.NewGuid(); var actor = new Actor(Guid.NewGuid(), "InstitutionAdmin");
            var service = new CoachingFeeService(db, actor, new Identity(moved), new Scope(new(false, institution, [moved, shared, alone])), Time, new Directory(coach));
            CoachingTeacherStudentAssignment Link(Guid teacher, Guid student, string? subject = null, Guid? place = null) =>
                CoachingTeacherStudentAssignment.Create(teacher, student, place ?? institution, subject, actor.UserId!.Value);
            db.AddRange(new[] { moved, shared, alone }.Select(CoachingStudentProfile.Create)); db.AddRange(new[] { coach, former, other }.Select(CoachingTeacherProfile.Create));
            await db.SaveChangesAsync();
            var ended = Link(former, moved); ended.SetActive(false, actor.UserId!.Value);
            // Two subjects with one coach are one coach; a link in another institution does not count.
            db.AddRange(ended, Link(coach, moved, "Matematik"), Link(coach, moved, "Türkçe"), Link(other, moved, null, Guid.NewGuid()), Link(coach, shared), Link(other, shared));
            await db.SaveChangesAsync();
            foreach (var (student, amount) in new[] { (moved, 100m), (shared, 200m), (alone, 300m) }) {
                var fee = await service.CreateAsync(student, Input());
                fee = await service.PayAsync(student, fee.Id, new(Guid.NewGuid(), fee.Version, amount, CoachingFeePaymentMethod.Cash, Today, null));
                await service.PayAsync(student, fee.Id, new(Guid.NewGuid(), fee.Version, 50m, CoachingFeePaymentMethod.Cash, Today.AddDays(-40), null));
            }
            var rows = await service.GetCoachesAsync(Today.AddDays(-1), Today);
            Assert.Equal([
                new(CoachingFinanceCoachRowKind.Coach, coach, "Ali Kaya", 1, 100m, 850m, 250m),
                new(CoachingFinanceCoachRowKind.SeveralCoaches, null, null, 1, 200m, 750m, 150m),
                new(CoachingFinanceCoachRowKind.NoCoach, null, null, 1, 300m, 650m, 50m)], rows);
            var open = await service.GetReceivablesAsync(); Assert.Equal((open.Balance, open.OverdueAmount), (rows.Sum(x => x.Balance), rows.Sum(x => x.OverdueAmount)));
            await Assert.ThrowsAsync<ArgumentException>(() => service.GetCoachesAsync(Today, Today.AddDays(-1)));
        } finally { await db.Database.EnsureDeletedAsync(); }
    }

    [Fact]
    public async Task StaffListsNameTheStudentAndKeepTheAmountsWhenTheDirectoryIsDown()
    {
        await using var db = new CoachingDbContext(Options); await db.Database.EnsureDeletedAsync(); await db.Database.EnsureCreatedAsync();
        try {
            var student = Guid.NewGuid(); var directory = new Directory(student);
            var service = new CoachingFeeService(db, new Actor(Guid.NewGuid(), "Teacher"), new Identity(student), new Scope(CoachingAdminScope.Global), Time, directory);
            var fee = await service.CreateAsync(student, Input());
            await service.PayAsync(student, fee.Id, new(Guid.NewGuid(), fee.Version, 100m, CoachingFeePaymentMethod.Cash, Today, null));
            Assert.Equal("Ali Kaya", Assert.Single((await service.GetReceivablesAsync()).Items).StudentName);
            Assert.Equal("Ali Kaya", Assert.Single((await service.GetCashAsync(Today, Today)).Items).StudentName);
            directory.Down = true;
            var rows = await service.GetReceivablesAsync(); Assert.Null(Assert.Single(rows.Items).StudentName); Assert.Equal(900m, rows.Balance);
            Assert.Null(Assert.Single((await service.GetCashAsync(Today, Today)).Items).StudentName);
        } finally { await db.Database.EnsureDeletedAsync(); }
    }

    [Theory]
    [InlineData("create", false)]
    [InlineData("create", true)]
    [InlineData("pay", false)]
    [InlineData("pay", true)]
    [InlineData("reverse", false)]
    [InlineData("reverse", true)]
    [InlineData("cancel", false)]
    [InlineData("cancel", true)]
    public async Task TransientCommitFailuresRecoverExactlyOneFinancialOperation(string operation, bool afterCommit)
    {
        var failure = new CommitFailure(afterCommit);
        var options = new DbContextOptionsBuilder<CoachingDbContext>().UseNpgsql(postgres.ConnectionString, retry => retry.EnableRetryOnFailure(2, TimeSpan.Zero, null))
            .AddInterceptors(failure).Options;
        await using var db = new CoachingDbContext(options); await db.Database.EnsureDeletedAsync(); await db.Database.EnsureCreatedAsync();
        try {
            var student = Guid.NewGuid(); var actor = new Actor(Guid.NewGuid(), "InstitutionAdmin");
            var service = new CoachingFeeService(db, actor, new Identity(student), new Scope(new(false, Guid.NewGuid(), [student])), Time);
            var fee = await service.CreateAsync(student, Input()); var paymentId = Guid.NewGuid(); var requestId = Guid.NewGuid(); var input = Input();
            if (operation == "reverse") fee = await service.PayAsync(student, fee.Id, new(paymentId, fee.Version, 250m, CoachingFeePaymentMethod.Cash, Today, null));
            Task<CoachingFeeView> Run() => operation switch {
                "create" => service.CreateAsync(student, input),
                "pay" => service.PayAsync(student, fee.Id, new(requestId, fee.Version, 250m, CoachingFeePaymentMethod.Cash, Today, null)),
                "reverse" => service.ReverseAsync(student, fee.Id, paymentId, new(requestId, fee.Version, Today, "Düzeltme")),
                _ => service.CancelAsync(student, fee.Id, new(fee.Version, "İptal"))
            };
            failure.Armed = true; var first = await Run(); var replay = await Run();
            Assert.Equal(first.Id, replay.Id); Assert.Equal(first.Version, replay.Version); Assert.Equal(1, failure.Failures);
            Assert.Equal(operation == "create" ? 2 : 1, await db.CoachingFeeAgreements.CountAsync());
            Assert.Equal(operation == "pay" ? 1 : operation == "reverse" ? 2 : 0, await db.CoachingFeePayments.CountAsync());
            Assert.Equal(operation == "pay" ? 250m : 0m, await db.CoachingFeeAgreements.SumAsync(x => x.PaidAmount));
            Assert.Equal(operation == "cancel", first.IsCancelled);
        } finally { await db.Database.EnsureDeletedAsync(); }
    }

    [Fact]
    public async Task AReceiptCannotBeDeletedWhileItsAgreementIsRetained()
    {
        await using var db = new CoachingDbContext(Options); await db.Database.EnsureDeletedAsync(); await db.Database.EnsureCreatedAsync();
        try {
            var student = Guid.NewGuid(); var actor = new Actor(Guid.NewGuid(), "Teacher");
            var service = new CoachingFeeService(db, actor, new Identity(student), new Scope(CoachingAdminScope.Global), Time);
            var fee = await service.CreateAsync(student, Input());
            await service.PayAsync(student, fee.Id, new(Guid.NewGuid(), fee.Version, 50m, CoachingFeePaymentMethod.Cash, Today, null));
            db.CoachingFeePayments.Remove(await db.CoachingFeePayments.SingleAsync());
            await Assert.ThrowsAsync<InvalidOperationException>(() => db.SaveChangesAsync()); db.ChangeTracker.Clear();
            Assert.Equal(50m, (await db.CoachingFeePayments.AsNoTracking().SingleAsync()).Amount);
            Assert.Equal(50m, (await db.CoachingFeeAgreements.AsNoTracking().SingleAsync()).PaidAmount);
        } finally { await db.Database.EnsureDeletedAsync(); }
    }

    [Fact]
    public async Task InstitutionAndIndependentCoachOwnSeparateFeesAndStudentIsReadOnly()
    {
        await using var db = new CoachingDbContext(Options); await db.Database.EnsureDeletedAsync(); await db.Database.EnsureCreatedAsync();
        try {
            var student = Guid.NewGuid(); var institution = Guid.NewGuid(); var manager = Guid.NewGuid(); var coach = Guid.NewGuid();
            var actor = new Actor(manager, "InstitutionAdmin"); var identity = new Identity(student);
            var scope = new Scope(new(false, institution, [student])); var service = new CoachingFeeService(db, actor, identity, scope, Time);
            var fee = await service.CreateAsync(student, Input()); Assert.Equal(institution, fee.InstitutionId); Assert.Null(fee.CoachId);
            Assert.True((await service.GetStudentAsync(student)).CanCreate);
            var input = Input(); var other = await service.CreateAsync(student, input);
            Assert.Equal(other.Id, (await service.CreateAsync(student, input)).Id);
            await Assert.ThrowsAsync<BusinessRuleException>(() => service.CreateAsync(student, input with { Title = "Different retry" }));
            actor.UserId = coach; actor.Roles = ["Teacher"]; identity.Institution = institution;
            await Assert.ThrowsAsync<BusinessRuleException>(() => service.CreateAsync(student, Input()));
            Assert.Empty((await service.GetStudentAsync(student)).Agreements);
            Assert.False((await service.GetStudentAsync(student)).CanCreate);
            identity.Institution = null; var independent = await service.CreateAsync(student, Input());
            Assert.Equal(coach, independent.CoachId); Assert.Null(independent.InstitutionId);
            Assert.True((await service.GetStudentAsync(student)).CanCreate);
            await Assert.ThrowsAsync<BusinessRuleException>(() => service.PayAsync(student, fee.Id, new(Guid.NewGuid(), fee.Version, 100m, CoachingFeePaymentMethod.Cash, Today, null)));
            actor.UserId = student; actor.Roles = ["Student"];
            var own = await service.GetStudentAsync(student); Assert.Equal(3, own.TotalCount); Assert.False(own.CanManage); Assert.Equal(3000m, own.Balance);
            Assert.False(own.CanCreate);
            await Assert.ThrowsAsync<BusinessRuleException>(() => service.CreateAsync(student, Input()));
            await Assert.ThrowsAsync<BusinessRuleException>(() => service.GetStudentAsync(Guid.NewGuid()));
            actor.Roles = ["Student", "Teacher"];
            var ownWithTeacherRole = await service.GetStudentAsync(student, studentView: true);
            Assert.Equal(3, ownWithTeacherRole.TotalCount); Assert.False(ownWithTeacherRole.CanManage); Assert.False(ownWithTeacherRole.CanCreate);
            Assert.Equal(0, (await service.GetPaymentsAsync(student, fee.Id, studentView: true)).TotalCount);
            Assert.Equal(fee.Id, (await service.GetAsync(student, fee.Id, studentView: true)).Id);
            await Assert.ThrowsAsync<BusinessRuleException>(() => service.GetStudentAsync(Guid.NewGuid(), studentView: true));
            actor.UserId = manager; actor.Roles = ["InstitutionOwner"]; scope.Value = new(false, Guid.NewGuid(), [student]);
            Assert.Empty((await service.GetStudentAsync(student)).Agreements);
            actor.Roles = ["SystemAdmin"]; Assert.Equal(3, (await service.GetStudentAsync(student)).TotalCount);
            await Assert.ThrowsAsync<BusinessRuleException>(() => service.CreateAsync(student, Input()));
        } finally { await db.Database.EnsureDeletedAsync(); }
    }

    [Fact]
    public async Task PartialPaymentsAllocateEarliestInstallmentsAndCashStatementPreservesReversals()
    {
        await using var db = new CoachingDbContext(Options); await db.Database.EnsureDeletedAsync(); await db.Database.EnsureCreatedAsync();
        try {
            var student = Guid.NewGuid(); var actor = new Actor(Guid.NewGuid(), "InstitutionAdmin");
            var scope = new Scope(new(false, Guid.NewGuid(), [student])); var service = new CoachingFeeService(db, actor, new Identity(student), scope, Time);
            var fee = await service.CreateAsync(student, Input()); Assert.Equal(400m, fee.OverdueAmount);
            var paymentId = Guid.NewGuid(); var payment = new CoachingFeePaymentInput(paymentId, fee.Version, 250m, CoachingFeePaymentMethod.Cash, Today, "Makbuz");
            var paid = await service.PayAsync(student, fee.Id, payment); Assert.Equal(750m, paid.Balance); Assert.Equal(150m, paid.OverdueAmount);
            Assert.Equal(paid.Version, (await service.PayAsync(student, fee.Id, payment)).Version);
            Assert.Equal(150m, paid.Installments[0].Balance); Assert.Equal(600m, paid.Installments[1].Balance);
            await Assert.ThrowsAsync<BusinessRuleException>(() => service.PayAsync(student, fee.Id, payment with { Amount = 200m }));
            await Assert.ThrowsAsync<BusinessRuleException>(() => service.PayAsync(student, fee.Id, payment with { RequestId = Guid.NewGuid() }));
            var second = await service.PayAsync(student, fee.Id, new(Guid.NewGuid(), paid.Version, 100m, CoachingFeePaymentMethod.BankTransfer, Today, null));
            Assert.Equal(650m, second.Balance); Assert.Equal(50m, second.OverdueAmount);
            var history = await service.GetPaymentsAsync(student, fee.Id, 1, 1); Assert.Single(history.Items); Assert.Equal(2, history.TotalCount);
            var reversed = await service.ReverseAsync(student, fee.Id, paymentId, new(Guid.NewGuid(), second.Version, Today, "Hatalı tahsilat"));
            Assert.Equal(900m, reversed.Balance); Assert.Equal(300m, reversed.OverdueAmount);
            var cash = await service.GetCashAsync(Today, Today); Assert.Equal(0m, cash.CashTotal); Assert.Equal(100m, cash.BankTransferTotal); Assert.Equal(3, cash.TotalCount);
            Assert.Contains(cash.Items, x => x.ReversalOfPaymentId == paymentId && x.Amount == -250m);
            scope.Value = new(false, scope.Value.InstitutionId, []);
            Assert.Equal(900m, (await service.GetStudentAsync(student)).Balance);
            Assert.False((await service.GetStudentAsync(student)).CanCreate);
            await Assert.ThrowsAsync<BusinessRuleException>(() => service.CreateAsync(student, Input()));
            await service.PayAsync(student, fee.Id, new(Guid.NewGuid(), reversed.Version, 50m, CoachingFeePaymentMethod.Cash, Today, null));
            Assert.Equal(2, await db.CoachingFeeAgreements.Select(x => x.Payments.Count(p => p.Amount > 0 && !x.Payments.Any(r => r.ReversalOfPaymentId == p.Id))).SingleAsync());
        } finally { await db.Database.EnsureDeletedAsync(); }
    }

    [Fact]
    public async Task ConcurrentReceiptsCannotOverpayAndIdenticalReceiptRetriesDoNotDuplicate()
    {
        await using var db = new CoachingDbContext(Options); await db.Database.EnsureDeletedAsync(); await db.Database.EnsureCreatedAsync();
        try {
            var student = Guid.NewGuid(); var actor = new Actor(Guid.NewGuid(), "InstitutionAdmin");
            var scope = new Scope(new(false, Guid.NewGuid(), [student])); var identity = new Identity(student);
            var service = new CoachingFeeService(db, actor, identity, scope, Time); var fee = await service.CreateAsync(student, Input());
            async Task<bool> Pay(Guid id) {
                await using var concurrent = new CoachingDbContext(Options);
                try { await new CoachingFeeService(concurrent, actor, identity, scope, Time).PayAsync(student, fee.Id,
                    new(id, fee.Version, 800m, CoachingFeePaymentMethod.Cash, Today, null)); return true; }
                catch (BusinessRuleException error) when (error.Code == "Finance.Conflict") { return false; }
            }
            var attempts = await Task.WhenAll(Pay(Guid.NewGuid()), Pay(Guid.NewGuid())); Assert.Single(attempts.Where(x => x));
            Assert.Equal(200m, (await service.GetStudentAsync(student)).Balance); Assert.Equal(1, await db.CoachingFeePayments.CountAsync());
        } finally { await db.Database.EnsureDeletedAsync(); }
    }

    [Fact]
    public async Task FutureReceiptsInvalidPagesAndImmutablePaymentUpdatesAreRejected()
    {
        await using var db = new CoachingDbContext(Options); await db.Database.EnsureDeletedAsync(); await db.Database.EnsureCreatedAsync();
        try {
            var student = Guid.NewGuid(); var actor = new Actor(Guid.NewGuid(), "Teacher");
            var service = new CoachingFeeService(db, actor, new Identity(student), new Scope(CoachingAdminScope.Global), Time);
            var fee = await service.CreateAsync(student, Input());
            await Assert.ThrowsAsync<ArgumentException>(() => service.PayAsync(student, fee.Id, new(Guid.NewGuid(), fee.Version, 50m, CoachingFeePaymentMethod.Cash, Today.AddDays(1), null)));
            await Assert.ThrowsAsync<ArgumentException>(() => service.GetStudentAsync(student, 1, 101));
            await Assert.ThrowsAsync<ArgumentException>(() => service.GetCashAsync(Today.AddDays(1), Today));
            await service.PayAsync(student, fee.Id, new(Guid.NewGuid(), fee.Version, 50m, CoachingFeePaymentMethod.Cash, Today, null));
            var payment = await db.CoachingFeePayments.SingleAsync(); db.Entry(payment).Property(x => x.Amount).CurrentValue = 60m;
            await Assert.ThrowsAsync<InvalidOperationException>(() => db.SaveChangesAsync()); db.ChangeTracker.Clear();
            Assert.Equal(50m, (await db.CoachingFeePayments.AsNoTracking().SingleAsync()).Amount);
        } finally { await db.Database.EnsureDeletedAsync(); }
    }

    // Roadmap Y7: a verified parent sees their child's fees and payments read-only.
    [Fact]
    public async Task LinkedParentsReadTheirChildsFeesOnly()
    {
        await using var db = new CoachingDbContext(Options); await db.Database.EnsureDeletedAsync(); await db.Database.EnsureCreatedAsync();
        try {
            var student = Guid.NewGuid(); var parent = Guid.NewGuid(); var institution = Guid.NewGuid();
            var actor = new Actor(Guid.NewGuid(), "InstitutionAdmin"); var scope = new Scope(new(false, institution, [student]));
            var identity = new Identity(student) { LinkedParent = parent };
            var fee = await new CoachingFeeService(db, actor, identity, scope, Time).CreateAsync(student, Input());
            actor.Roles = ["Parent"]; actor.UserId = parent;
            var service = new CoachingFeeService(db, actor, identity, scope, Time);

            var account = await service.GetStudentAsync(student, studentView: true);
            Assert.Equal(1000m, account.Balance);
            Assert.Equal(fee.Id, (await service.GetAsync(student, fee.Id, default, studentView: true)).Id);
            await Assert.ThrowsAsync<BusinessRuleException>(() => service.GetStudentAsync(Guid.NewGuid(), studentView: true));
            await Assert.ThrowsAsync<BusinessRuleException>(() => service.GetStudentAsync(student));
            await Assert.ThrowsAsync<BusinessRuleException>(() => service.CreateAsync(student, Input()));
        } finally { await db.Database.EnsureDeletedAsync(); }
    }

    private sealed class Clock : TimeProvider { public override DateTimeOffset GetUtcNow() => new(2026, 10, 13, 12, 0, 0, TimeSpan.Zero); }
    private sealed class CommitFailure(bool afterCommit) : DbTransactionInterceptor {
        public bool Armed; public int Failures;
        private void Fail(bool after) { if (Armed && after == afterCommit) { Armed = false; Failures++; throw new Npgsql.NpgsqlException("Injected transient financial commit failure", new TimeoutException()); } }
        public override ValueTask<InterceptionResult> TransactionCommittingAsync(DbTransaction transaction, TransactionEventData data, InterceptionResult result, CancellationToken ct = default) { Fail(false); return ValueTask.FromResult(result); }
        public override Task TransactionCommittedAsync(DbTransaction transaction, TransactionEndEventData data, CancellationToken ct = default) { Fail(true); return Task.CompletedTask; }
    }
    private sealed class Actor(Guid id, params string[] roles) : ICurrentUserService {
        public Guid? UserId { get; set; } = id; public IEnumerable<string> Roles { get; set; } = roles;
        public string? Email => null; public string? FullName => null; public bool IsAuthenticated => true; public ClaimsPrincipal? User => null;
    }
    private sealed class Directory(Guid student) : ICoachingAccountDirectory {
        public bool Down { get; set; }
        public Task<IReadOnlyList<CoachingAccount>> GetAccountsAsync(IReadOnlyCollection<Guid> ids, CancellationToken ct) => Down
            ? throw new HttpRequestException("Identity is down")
            : Task.FromResult<IReadOnlyList<CoachingAccount>>(ids.Where(x => x == student).Select(x => new CoachingAccount(x, "Ali", "Kaya", "ali@example.test", true, true, ["Student"], null)).ToArray());
        public Task<CoachingAccount?> FindByEmailAsync(string email, CancellationToken ct) => throw new NotSupportedException();
        public Task<CoachingAdminAccessScope?> AuthorizeAdminAsync(Guid id, CancellationToken ct) => throw new NotSupportedException();
        public Task<bool> IsActiveInstitutionAsync(Guid id, CancellationToken ct) => throw new NotSupportedException();
        public Task<CoachingAgreementRepresentativeAuthorization?> AuthorizeRepresentativeAsync(Guid viewer, Guid target, CancellationToken ct) => throw new NotSupportedException();
    }
    private sealed class Scope(CoachingAdminScope value) : ICoachingAdminScopeAuthorization {
        public CoachingAdminScope Value { get; set; } = value;
        public Task<CoachingAdminScope> RequireReadScopeAsync(CancellationToken ct) => Task.FromResult(Value);
    }
    private sealed class Identity(Guid student) : ICoachingIdentityAuthorizationClient {
        public Guid? Institution { get; set; }
        public Task<CoachingAdminAccessScope?> AuthorizeCoachingAdminAsync(Guid viewerUserId, CancellationToken ct) => throw new NotImplementedException();
        public Task<Guid?> AuthorizeTeacherTargetsAsync(Guid teacherId, IReadOnlyCollection<Guid> students, Guid? institution, bool admin, CancellationToken ct) {
            if (!students.SequenceEqual([student])) throw new BusinessRuleException("Authorization.Forbidden", "Foreign student"); return Task.FromResult(Institution);
        }
        public Guid? LinkedParent { get; init; }
        public Task<IReadOnlyCollection<Guid>> AuthorizeStudentReadAsync(Guid viewerUserId, IReadOnlyCollection<Guid> students, CancellationToken ct) =>
            Task.FromResult<IReadOnlyCollection<Guid>>(viewerUserId == LinkedParent ? students.Where(x => x == student).ToArray() : []);
    }
}
