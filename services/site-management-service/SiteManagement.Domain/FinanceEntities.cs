namespace SiteManagement.Domain;

public enum AccountType
{
    Cash = 1,
    Bank = 2
}

public enum ChargeScope
{
    /// <summary>Olağan işletme gideri / aidat (kiracı ve malik müteselsil sorumlu).</summary>
    Operating = 1,
    /// <summary>Demirbaş / yatırım gideri (KMK gereği yalnızca kat malikine yazılır).</summary>
    Capital = 2
}

public enum LedgerEntryType
{
    AssessmentDebit = 1,
    LateFeeDebit = 2,
    PaymentCredit = 3,
    ExpenseDebit = 4,
    Reversal = 5
}

public enum PaymentMethod
{
    ManualCash = 1,
    ManualBankTransfer = 2,
    BankStatementAuto = 3,
    OnlineCard = 4
}

public enum PaymentIntentStatus
{
    Pending = 1,
    Succeeded = 2,
    Failed = 3,
    Cancelled = 4,
    Refunded = 5
}

public enum BankLineDirection
{
    IncomingCredit = 1,
    OutgoingDebit = 2
}

public enum BankLineMatchStatus
{
    Unmatched = 1,
    Suggested = 2,
    Applied = 3,
    Ignored = 4,
    /// <summary>The money is already in the books (entered by hand or imported); the line only points at that entry.</summary>
    AlreadyRecorded = 5
}

public sealed class FinancialAccount
{
    public Guid Id { get; set; }
    public Guid PropertyId { get; set; }
    public string Name { get; set; } = string.Empty;
    public AccountType AccountType { get; set; }
    public string? BankName { get; set; }
    public string? Iban { get; set; }
    public string Currency { get; set; } = "TRY";
    public long OpeningBalanceMinorUnits { get; set; }
    public string? AccountHolderName { get; set; }
    /// <summary>Plan 2.1: the account residents see as the site's payment account.</summary>
    public bool ShowToResidents { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTimeOffset CreatedAtUtc { get; set; }

    public Property? Property { get; set; }
}

/// <summary>
/// Değiştirilemez (immutable) muhasebe defteri satırı. Tutarlar kuruş bazında tam sayıdır.
/// Silme yerine ReversalEntryId ile ters kayıt oluşturulur.
/// </summary>
public sealed class LedgerEntry
{
    public Guid Id { get; set; }
    public Guid PropertyId { get; set; }
    public Guid? UnitId { get; set; }
    public Guid? UnitOccupancyId { get; set; }
    public Guid? FinancialAccountId { get; set; }
    public LedgerEntryType EntryType { get; set; }
    public ChargeScope? ChargeScope { get; set; }
    public PaymentMethod? PaymentMethod { get; set; }
    public long AmountMinorUnits { get; set; }
    public string Currency { get; set; } = "TRY";
    public DateOnly EntryDate { get; set; }
    public DateOnly? DueDate { get; set; }
    public string Description { get; set; } = string.Empty;
    public Guid? ReversalOfEntryId { get; set; }
    /// <summary>Site-wide sequential receipt number of a payment, e.g. "2026-000123".</summary>
    public string? ReceiptNumber { get; set; }
    public Guid CreatedByUserId { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; }
}

public sealed class ExpenseRecord
{
    public Guid Id { get; set; }
    public Guid PropertyId { get; set; }
    public Guid FinancialAccountId { get; set; }
    public Guid? LedgerEntryId { get; set; }
    public string Category { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string? VendorName { get; set; }
    public long AmountMinorUnits { get; set; }
    public DateOnly ExpenseDate { get; set; }
    public bool HasDocument { get; set; }
    public string? NoDocumentReason { get; set; }
    /// <summary>15.12.2026: the manager shows this bill (fuel, electricity, water…) to owners and tenants.</summary>
    public bool SharedWithResidents { get; set; }
    public Guid CreatedByUserId { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; }
}

/// <summary>
/// 16.12.2026: an expense category the manager defined, renamed or hid. Expenses keep their category as text; a category in use
/// needs no row here. A row adds a category before any expense uses it, or hides one from the pickers.
/// </summary>
public sealed class ExpenseCategory
{
    public Guid Id { get; set; }
    public Guid PropertyId { get; set; }
    public string Name { get; set; } = string.Empty;
    public bool IsHidden { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; }
}

public sealed class BankStatementImport
{
    public Guid Id { get; set; }
    public Guid PropertyId { get; set; }
    public Guid FinancialAccountId { get; set; }
    public string SourceFileName { get; set; } = string.Empty;
    public string ProviderKey { get; set; } = "statement-file";
    public int TotalLineCount { get; set; }
    public int AppliedLineCount { get; set; }
    public Guid UploadedByUserId { get; set; }
    public DateTimeOffset UploadedAtUtc { get; set; }
}

public sealed class BankStatementLine
{
    public Guid Id { get; set; }
    public Guid ImportId { get; set; }
    public Guid PropertyId { get; set; }
    public DateOnly TransactionDate { get; set; }
    public BankLineDirection Direction { get; set; }
    public long AmountMinorUnits { get; set; }
    public string Description { get; set; } = string.Empty;
    public string? CounterpartyName { get; set; }
    public string? CounterpartyIban { get; set; }
    /// <summary>Aynı ekstrenin iki kez yüklenmesini engelleyen tekil hash.</summary>
    public string ExternalTransactionHash { get; set; } = string.Empty;
    public BankLineMatchStatus MatchStatus { get; set; } = BankLineMatchStatus.Unmatched;
    public int MatchScore { get; set; }
    public Guid? MatchedNoticeId { get; set; }
    public int LineIndex { get; set; }
    public Guid? MatchedUnitId { get; set; }
    public string? MatchedExpenseCategory { get; set; }
    public Guid? AppliedLedgerEntryId { get; set; }
}

public sealed class BankMatchRule
{
    public Guid Id { get; set; }
    public Guid PropertyId { get; set; }
    public BankLineDirection Direction { get; set; }
    public string MatchPattern { get; set; } = string.Empty;
    public Guid? TargetUnitId { get; set; }
    public string? TargetExpenseCategory { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; }
}

/// <summary>V2 BDDK lisanslı ödeme kuruluşu (iyzico/PayTR/Sanal POS) için hazır ödeme niyeti tablosu.</summary>
public sealed class PaymentIntent
{
    public Guid Id { get; set; }
    public Guid PropertyId { get; set; }
    public Guid UnitId { get; set; }
    public Guid? UnitOccupancyId { get; set; }
    public string ProviderKey { get; set; } = "manual";
    public string? ExternalReference { get; set; }
    public long AmountMinorUnits { get; set; }
    public string Currency { get; set; } = "TRY";
    public PaymentIntentStatus Status { get; set; } = PaymentIntentStatus.Pending;
    public long CommissionMinorUnits { get; set; }
    public long TotalMinorUnits { get; set; }
    public string ChargeIdsJson { get; set; } = "[]";
    public Guid? PayerUserId { get; set; }
    public string? ProviderToken { get; set; }
    public Guid? PaymentLedgerEntryId { get; set; }
    public string? FailureReason { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; }
    public DateTimeOffset? CompletedAtUtc { get; set; }
}

public sealed class AuditLogEntry
{
    public Guid Id { get; set; }
    public Guid? PropertyId { get; set; }
    public Guid ActorUserId { get; set; }
    public Guid? ImpersonatedByAdminId { get; set; }
    public string Action { get; set; } = string.Empty;
    public string EntityType { get; set; } = string.Empty;
    public string? EntityId { get; set; }
    public string? DetailsJson { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; }
}
