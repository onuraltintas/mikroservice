namespace SiteManagement.Domain;

/// <summary>16.12.2026: a bill the site has to pay (salary, elevator maintenance, accountant…), before it is paid.</summary>
public sealed class Payable
{
    public Guid Id { get; set; }
    public Guid PropertyId { get; set; }
    public string PayeeName { get; set; } = string.Empty;
    public string Category { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string? InvoiceNumber { get; set; }
    public string? Note { get; set; }
    public long AmountMinorUnits { get; set; }
    public DateOnly DueDate { get; set; }
    /// <summary>Paid and partly paid are worked out from the payments, so a reversed expense reopens the bill by itself.</summary>
    public bool IsCancelled { get; set; }
    public string? CancelReason { get; set; }
    public DateTimeOffset? CancelledAtUtc { get; set; }
    public Guid? RecurringPayableId { get; set; }
    /// <summary>yyyy-MM of a bill a recurring plan opened.</summary>
    public string? Period { get; set; }
    public Guid CreatedByUserId { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; }
}

/// <summary>An expense that paid (part of) a bill.</summary>
public sealed class PayablePayment
{
    public Guid Id { get; set; }
    public Guid PropertyId { get; set; }
    public Guid PayableId { get; set; }
    public Guid ExpenseRecordId { get; set; }
    public long AmountMinorUnits { get; set; }
    public DateOnly PaidOn { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; }
}

/// <summary>16.12.2026: a bill's file (PDF, photo or e-invoice XML). Without a payable it is an upload waiting for the manager's form.</summary>
public sealed class PayableFile
{
    public Guid Id { get; set; }
    public Guid PropertyId { get; set; }
    public Guid? PayableId { get; set; }
    public string OriginalFileName { get; set; } = string.Empty;
    public string ContentType { get; set; } = string.Empty;
    public long SizeBytes { get; set; }
    public string StorageRelativePath { get; set; } = string.Empty;
    public string Sha256Hex { get; set; } = string.Empty;
    /// <summary>What was read from it: the seller's tax number, the subscriber number and the bill number.</summary>
    public string? TaxNumber { get; set; }
    public string? SubscriberNo { get; set; }
    public string? InvoiceNumber { get; set; }
    public Guid UploadedByUserId { get; set; }
    public DateTimeOffset UploadedAtUtc { get; set; }
}

/// <summary>A biller the site knows by its tax or subscriber number: the payee and expense category the manager chose.</summary>
public sealed class PayableVendor
{
    public Guid Id { get; set; }
    public Guid PropertyId { get; set; }
    /// <summary>"vkn:1234567890" or "abone:7542806162".</summary>
    public string Key { get; set; } = string.Empty;
    public string PayeeName { get; set; } = string.Empty;
    public string Category { get; set; } = string.Empty;
    public DateTimeOffset UpdatedAtUtc { get; set; }
}

/// <summary>A bill that comes every month (salary, accountant, elevator); one is opened for each month on its own.</summary>
public sealed class RecurringPayable
{
    public Guid Id { get; set; }
    public Guid PropertyId { get; set; }
    public string PayeeName { get; set; } = string.Empty;
    public string Category { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public long AmountMinorUnits { get; set; }
    /// <summary>1–28: the due day in each month.</summary>
    public int DayOfMonth { get; set; }
    public string StartPeriod { get; set; } = string.Empty;
    public string? LastPeriod { get; set; }
    public bool IsActive { get; set; } = true;
    public Guid CreatedByUserId { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; }
}
