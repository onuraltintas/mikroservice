using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using SiteManagement.Application;
using SiteManagement.Domain;
using SiteManagement.Infrastructure;
using Xunit;

namespace SiteManagement.Application.UnitTests;

/// <summary>Expenses: an undocumented expense, its document added later, and a reversal that keeps the record.</summary>
public sealed class Phase2FinanceTests
{
    private static SiteManagementDbContext CreateDb() =>
        new(new DbContextOptionsBuilder<SiteManagementDbContext>().UseInMemoryDatabase($"sm-fin-{Guid.NewGuid():N}").Options);

    [Fact]
    public async Task ReversalAndUndocumentedExpense_MaintainImmutableAuditTrail()
    {
        await using var db = CreateDb();
        var ops = new SiteManagementOperations(db, TimeProvider.System);
        var finance = new SiteManagementFinanceOperations(db, TimeProvider.System);
        var managerId = Guid.NewGuid();

        var setup = await ops.SetupPropertyAsync(new PropertySetupRequest(
            "Yıldız Apt", PropertyType.Apartment, null, null, null, 5m, "Kasa", AccountType.Cash, null, null, 0,
            [new SetupBlockInput("Ana Bina", 1, 1, null)]), managerId, CancellationToken.None);
        var accountId = (await db.FinancialAccounts.FirstAsync()).Id;

        var wrong = await finance.RecordExpenseAsync(setup.PropertyId, new RecordExpenseRequest(
            accountId, "Elektrik", "Yanlış tutar", null, 99_000, new DateOnly(2026, 11, 10), HasDocument: true, null), managerId, CancellationToken.None);
        var wrongEntry = (await db.ExpenseRecords.FirstAsync(x => x.Id == wrong.Id)).LedgerEntryId!.Value;
        var reversalId = await finance.ReverseLedgerEntryAsync(setup.PropertyId, wrongEntry, "Hatalı giriş", managerId, CancellationToken.None);
        reversalId.Should().NotBeNull();
        (await db.LedgerEntries.CountAsync(e => e.PropertyId == setup.PropertyId)).Should().Be(2, "the reversal is a new entry; nothing is deleted");

        var expense = await finance.RecordExpenseAsync(setup.PropertyId, new RecordExpenseRequest(
            accountId, "Temizlik", "Kova ve paspas", null, 35_000, new DateOnly(2026, 11, 12), HasDocument: false, "Fiş kayboldu"), managerId, CancellationToken.None);
        expense.HasDocument.Should().BeFalse();

        var attached = await finance.AttachExpenseDocumentFlagAsync(setup.PropertyId, expense.Id, managerId, CancellationToken.None);
        attached.Should().BeTrue();

        var docExpenses = await finance.GetExpensesAsync(setup.PropertyId, hasDocument: true, null, null, null, CancellationToken.None);
        docExpenses.Should().Contain(x => x.Id == expense.Id);
    }
}
