using SiteManagement.Domain;

namespace SiteManagement.Application;

public sealed record LedgerFilterQuery(
    DateOnly? FromDate,
    DateOnly? ToDate,
    LedgerEntryType? EntryType,
    Guid? BlockId,
    Guid? UnitId,
    PaymentMethod? PaymentMethod,
    long? MinAmountMinorUnits,
    long? MaxAmountMinorUnits,
    string? SearchText);

public sealed record LedgerReportRowDto(
    Guid Id,
    DateOnly EntryDate,
    DateOnly? DueDate,
    LedgerEntryType EntryType,
    ChargeScope? ChargeScope,
    PaymentMethod? PaymentMethod,
    string? BlockName,
    string? UnitNumber,
    long AmountMinorUnits,
    string Description,
    Guid? ReversalOfEntryId,
    DateTimeOffset CreatedAtUtc,
    string? ReceiptNumber = null,
    bool IsReversed = false);

/// <summary>One page of the ledger with the count and total of every matching row (18.12.2026).</summary>
public sealed record LedgerPageDto(IReadOnlyList<LedgerReportRowDto> Items, int TotalCount, long TotalMinorUnits);

public sealed record UnitBalanceAgingDto(
    Guid UnitId,
    string BlockName,
    string UnitNumber,
    string? PrimaryResidentName,
    long TotalAssessedMinorUnits,
    long TotalPaidMinorUnits,
    long BalanceMinorUnits,
    int MaxOverdueDays,
    string AgingBucket);

public sealed record AuditLogItemDto(
    Guid Id,
    Guid ActorUserId,
    Guid? ImpersonatedByAdminId,
    string Action,
    string EntityType,
    string? EntityId,
    DateTimeOffset CreatedAtUtc);

public sealed record ResidentPersonalLedgerItemDto(
    Guid Id,
    DateOnly EntryDate,
    DateOnly? DueDate,
    LedgerEntryType EntryType,
    long AmountMinorUnits,
    string Description);

public sealed record ResidentDashboardSummaryDto(
    Guid PropertyId,
    string PropertyName,
    string? UnitLabel,
    long PersonalAssessedMinorUnits,
    long PersonalPaidMinorUnits,
    long PersonalBalanceMinorUnits,
    IReadOnlyList<ResidentPersonalLedgerItemDto> PersonalEntries,
    long SiteTotalIncomeMinorUnits,
    long SiteTotalExpenseMinorUnits);

public sealed record AnnouncementDto(
    Guid Id,
    string Title,
    string Content,
    bool IsPinned,
    DateTimeOffset CreatedAtUtc,
    Guid? GeneralMeetingId = null);

public sealed record CreateAnnouncementRequest(string Title, string Content, bool IsPinned);

public sealed record MaintenanceTicketDto(
    Guid Id,
    Guid? UnitId,
    string Category,
    string Title,
    string Description,
    bool HasPhotoAttachment,
    TicketStatus Status,
    string? ManagerNote,
    DateTimeOffset CreatedAtUtc,
    DateTimeOffset UpdatedAtUtc);

public sealed record CreateTicketRequest(
    Guid? UnitId,
    string Category,
    string Title,
    string Description,
    bool HasPhotoAttachment);

public sealed record UpdateTicketStatusRequest(TicketStatus Status, string? ManagerNote);
