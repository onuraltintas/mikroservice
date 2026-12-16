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
