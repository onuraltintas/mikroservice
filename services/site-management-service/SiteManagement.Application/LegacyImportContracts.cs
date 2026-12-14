using SiteManagement.Domain;

namespace SiteManagement.Application;

// 14.12.2026: a one-time move of a site's history from the old desktop program (SiteOtomasyon) into Site Takip.
// The package is exported read-only from the old database; amounts are in TL as the old program kept them.

public sealed record LegacyPackage(
    string Source,
    DateTimeOffset ExportedAtUtc,
    IReadOnlyList<LegacyUnit> Units,
    IReadOnlyList<LegacyPerson> People,
    IReadOnlyList<LegacyIncomeType> IncomeTypes,
    IReadOnlyList<LegacyIncome> Incomes,
    IReadOnlyList<LegacyExpenseType> ExpenseTypes,
    IReadOnlyList<LegacyExpense> Expenses);

public sealed record LegacyUnit(int Id, string Block, int Number, int Floor);

/// <summary>A person of a unit. Role is "Malik" or "Kiracı" (from the role sheet); a tenant may name the owner.</summary>
public sealed record LegacyPerson(int Id, int UnitId, string FullName, string? Phone, string? Phone2, string? Email, string? Status,
    DateTime? CreatedAt, string? Role, string? OwnerName, string? OwnerPhone, DateOnly? StartDate = null, DateOnly? EndDate = null);

public sealed record LegacyIncomeType(int Id, string Name);

/// <summary>One row of the old program: a debt and what was paid on it. Status is not trusted; the amounts are.</summary>
public sealed record LegacyIncome(int Id, int PersonId, int TypeId, decimal Debt, decimal Paid, string? Status, string? Year, string? Month,
    DateTime DebtDate, DateTime DueDate, DateTime? PaidDate);

public sealed record LegacyExpenseType(int Id, string Name, string? Vendor);

public sealed record LegacyExpense(int Id, int TypeId, string? Title, string? Status, decimal Amount, decimal Paid, DateTime DebtDate, DateTime? PaidDate);

/// <summary>A unit the old program had and the site has not (the caretaker's flat, say); it is created.</summary>
public sealed record LegacyNewUnit(string Block, int Number, UnitType UnitType);

/// <param name="BlockNames">Old block name → the site's block name, e.g. "H" → "H Blok".</param>
public sealed record LegacyImportOptions(
    Guid FinancialAccountId,
    PaymentMethod PaymentMethod,
    IReadOnlyDictionary<string, string> BlockNames,
    IReadOnlyList<LegacyNewUnit>? NewUnits,
    bool DryRun);

public sealed record LegacyImportRequest(LegacyPackage Package, LegacyImportOptions Options);

public sealed record LegacyUnitBalance(string Unit, int Charges, long ChargedMinorUnits, long PaidMinorUnits, long OpenMinorUnits, long CreditMinorUnits);

public sealed record LegacyImportReport(
    bool DryRun,
    int UnitsMatched,
    int UnitsCreated,
    int OccupanciesCreated,
    int ChargeTypesCreated,
    int Charges,
    long ChargedMinorUnits,
    int ExemptCharges,
    long ExemptMinorUnits,
    int Payments,
    long PaidMinorUnits,
    long AllocatedMinorUnits,
    long CreditMinorUnits,
    long OpenMinorUnits,
    int Expenses,
    long ExpenseMinorUnits,
    IReadOnlyList<LegacyUnitBalance> Units,
    IReadOnlyList<string> Warnings);

/// <summary>What the admin screen needs to fill in the options: the site's accounts and blocks, and whether it is still empty.</summary>
public sealed record LegacyImportTarget(IReadOnlyList<LegacyTargetAccount> Accounts, IReadOnlyList<LegacyTargetBlock> Blocks, IReadOnlyList<string> NotEmpty);

public sealed record LegacyTargetAccount(Guid Id, string Name, AccountType AccountType);

public sealed record LegacyTargetBlock(string Name, IReadOnlyList<string> Units);

public sealed class LegacyImportException(string code, string message, IReadOnlyList<string>? errors = null) : Exception(message)
{
    public string Code { get; } = code;
    public IReadOnlyList<string> Errors { get; } = errors ?? [];
}
