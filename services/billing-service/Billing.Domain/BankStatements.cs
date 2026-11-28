using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace Billing.Domain;

public enum BankTransactionStatus
{
    /// <summary>No order could be tied to it by itself; an admin looks at it.</summary>
    Unmatched = 0,
    /// <summary>Its code and amount fit a waiting order, and the order's product is approved by hand.</summary>
    Matched = 1,
    /// <summary>Used by an approved payment; cannot be used again.</summary>
    Approved = 2,
    /// <summary>Not a sale (set by an admin).</summary>
    Ignored = 3
}

/// <summary>One upload of a bank statement for one bank account.</summary>
public sealed class BankStatementImport
{
    public Guid Id { get; set; }
    public Guid BankAccountId { get; set; }
    public string FileName { get; set; } = string.Empty;
    public Guid UploadedBy { get; set; }
    public DateTime UploadedAt { get; set; }
    public int RowCount { get; set; }
    public int AddedCount { get; set; }
    public int DuplicateCount { get; set; }
    public int MatchedCount { get; set; }
    public int AutoApprovedCount { get; set; }
}

/// <summary>An incoming line of a bank statement. The sender's name is personal data and is kept with the financial records.</summary>
public sealed class BankTransaction
{
    public Guid Id { get; set; }
    public Guid BankAccountId { get; set; }
    public Guid ImportId { get; set; }
    public DateTime BookedAt { get; set; }
    public decimal Amount { get; set; }
    public string Description { get; set; } = string.Empty;
    public string? Sender { get; set; }
    public string? Reference { get; set; }
    /// <summary>The payment code read from the description, if any.</summary>
    public string? PaymentCode { get; set; }
    /// <summary>The same line uploaded again is recognised by this and not added twice.</summary>
    public string Fingerprint { get; set; } = string.Empty;
    public BankTransactionStatus Status { get; set; }
    /// <summary>The order its code points to, or the one an admin tied it to.</summary>
    public Guid? OrderId { get; set; }
    public Guid? PaymentId { get; set; }
    /// <summary>Why it was not matched by itself, or the admin's note.</summary>
    public string? Note { get; set; }
    public Guid? ReviewedBy { get; set; }
    public DateTime? ReviewedAt { get; set; }
    public DateTime CreatedAt { get; set; }
}

/// <summary>
/// Which columns of the uploaded table hold what; zero-based. The header row itself is skipped. Some banks (Halkbank)
/// write every amount without a sign and say in another column whether the money came in ("A", alacak) or went out
/// ("B", borç): then <see cref="DirectionColumn"/> and <see cref="IncomingValue"/> tell the incoming lines apart.
/// </summary>
public sealed record StatementMapping(int HeaderRow, int DateColumn, int DescriptionColumn, int AmountColumn, int? SenderColumn, int? ReferenceColumn,
    int? DirectionColumn = null, string? IncomingValue = null);

public sealed record StatementLine(DateTime BookedAt, decimal Amount, string Description, string? Sender, string? Reference);

/// <summary>Reading a bank statement: finding the columns, dates, amounts and the payment code (stage 3).</summary>
/// <summary>
/// What Billing still decides about statements itself. Reading the file (CSV, .xlsx), the guessed columns and the payment
/// code moved to the shared payment service (28.11.2026); see IStatementReader.
/// </summary>
public static class StatementRules
{
    public const int MaxFileBytes = 5 * 1024 * 1024;

    /// <summary>
    /// The identity of a statement line. Two transfers can be alike in everything, so the position among its twins in the
    /// file is part of it: the same file uploaded again adds nothing, and two real twins are both kept.
    /// </summary>
    public static string Fingerprint(Guid bankAccountId, StatementLine line, int occurrence)
    {
        var text = string.Join('|', bankAccountId.ToString("N"), line.BookedAt.ToString("O", CultureInfo.InvariantCulture),
            line.Amount.ToString("F2", CultureInfo.InvariantCulture), line.Description, line.Reference, occurrence.ToString(CultureInfo.InvariantCulture));
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
    }
}
