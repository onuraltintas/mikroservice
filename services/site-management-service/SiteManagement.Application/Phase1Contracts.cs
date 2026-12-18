using SiteManagement.Domain;

namespace SiteManagement.Application;

// ---- CMS & Inquiries ----
public sealed record AdminCmsSectionDto(
    Guid Id,
    string SectionKey,
    string Title,
    string? Subtitle,
    string PayloadJson,
    bool IsPublished,
    int DisplayOrder,
    DateTimeOffset UpdatedAtUtc);

public sealed record UpsertCmsSectionRequest(
    string SectionKey,
    string Title,
    string? Subtitle,
    string PayloadJson,
    bool IsPublished,
    int DisplayOrder);

public sealed record CreateContactInquiryRequest(
    string FullName,
    string Email,
    string? PhoneNumber,
    string? PropertyName,
    int? EstimatedUnitCount,
    string Message,
    /// <summary>reCAPTCHA v3 token (action <c>site_takip_contact</c>), checked through Identity.</summary>
    string? CaptchaToken = null,
    /// <summary>A field people never see: a filled one is a bot (the form "succeeds" but nothing is kept).</summary>
    string? Website = null);

public sealed record ContactInquiryDto(
    Guid Id,
    string FullName,
    string Email,
    string? PhoneNumber,
    string? PropertyName,
    int? EstimatedUnitCount,
    string Message,
    bool IsReviewed,
    DateTimeOffset CreatedAtUtc,
    IReadOnlyList<ContactInquiryReplyDto>? Replies = null);

public sealed record ContactInquiryReplyDto(Guid Id, string Subject, string Body, DateTimeOffset SentAtUtc);

public sealed record ReplyToInquiryRequest(string? Subject, string Body);

// ---- Admin Property Management ----
public sealed record AdminPropertyListItemDto(
    Guid Id,
    string Name,
    PropertyType PropertyType,
    PropertyStatus Status,
    string? City,
    string? District,
    int BlockCount,
    int ActiveUnitCount,
    int UnitCapacityLimit,
    string? PlanName,
    decimal MonthlyLateFeePercent,
    DateTimeOffset CreatedAtUtc,
    DateTimeOffset? TrialEndsAtUtc = null,
    DateTimeOffset? PlanEndsAtUtc = null,
    Guid? BillingOwnerUserId = null,
    int SmsMonthlyLimit = 0,
    int SmsUsedThisMonth = 0);

public sealed record UpdateAdminPropertyPlanRequest(
    string? PlanName,
    int UnitCapacityLimit,
    PropertyStatus Status,
    decimal MonthlyLateFeePercent,
    DateTimeOffset? PlanEndsAtUtc = null,
    DateTimeOffset? TrialEndsAtUtc = null,
    Guid? BillingOwnerUserId = null,
    /// <summary>SMS a month through the OnAl Netgsm account; null keeps the current value.</summary>
    int? SmsMonthlyLimit = null);

// ---- Setup Wizard & Core Property Hierarchy ----
public sealed record SetupBlockInput(
    string Name,
    int FloorCount,
    int UnitsPerFloor,
    string? UnitPrefix);

public sealed record PropertySetupRequest(
    string Name,
    PropertyType PropertyType,
    string? City,
    string? District,
    string? Address,
    decimal MonthlyLateFeePercent,
    string OpeningAccountName,
    AccountType OpeningAccountType,
    string? BankName,
    string? Iban,
    long OpeningBalanceMinorUnits,
    IReadOnlyList<SetupBlockInput> Blocks);

public sealed record PropertySummaryDto(
    Guid Id,
    string Name,
    PropertyType PropertyType,
    PropertyStatus Status,
    string? City,
    string? District,
    int BlockCount,
    int UnitCount,
    decimal MonthlyLateFeePercent,
    IReadOnlyList<PropertyRole> UserRoles);

public sealed record UnitOccupancyDto(
    Guid Id,
    OccupancyRole Role,
    string FullName,
    string? PhoneNumber,
    string? Email,
    DateOnly StartDate,
    DateOnly? EndDate,
    bool IsActive);

public sealed record UnitDto(
    Guid Id,
    Guid BlockId,
    string BlockName,
    string UnitNumber,
    int FloorNumber,
    UnitType UnitType,
    decimal AreaSquareMeters,
    decimal LandShareRatio,
    bool IsActive,
    IReadOnlyList<UnitOccupancyDto> ActiveOccupancies);

public sealed record BlockDto(
    Guid Id,
    string Name,
    int FloorCount,
    bool IsDefault,
    IReadOnlyList<UnitDto> Units);

public sealed record PropertyStructureDto(
    Guid PropertyId,
    string PropertyName,
    PropertyType PropertyType,
    decimal MonthlyLateFeePercent,
    int UnitCapacityLimit,
    IReadOnlyList<BlockDto> Blocks);

public sealed record CreateBlockRequest(string Name, int FloorCount);

public sealed record CreateUnitRequest(
    Guid BlockId,
    string UnitNumber,
    int FloorNumber,
    UnitType UnitType,
    decimal AreaSquareMeters,
    decimal LandShareRatio);

/// <summary>14.12.2026: a unit's details corrected after it was entered (block, number, floor, type, area, land share).</summary>
public sealed record UpdateUnitRequest(
    Guid BlockId,
    string UnitNumber,
    int FloorNumber,
    UnitType UnitType,
    decimal AreaSquareMeters,
    decimal LandShareRatio);

/// <summary>The corrected unit, or a code and message when it is not found (both null) or the change is refused.</summary>
public sealed record UnitUpdateResult(UnitDto? Unit, string? Code = null, string? Message = null);

public sealed record TransferOccupancyRequest(
    OccupancyRole Role,
    string NewFullName,
    string? PhoneNumber,
    string? Email,
    DateOnly EffectiveDate,
    bool ClosePreviousActiveOfSameRole,
    bool AcknowledgeOpenDebt = false);

/// <summary>14.12.2026: a resident change. Refused with <c>Occupancy.OpenDebt</c> while the person leaving still owes and the
/// manager has not acknowledged that the debt stays with them.</summary>
/// <summary>18.12.2026: a tenant moves out and nobody moves in; <paramref name="LastDay"/> is the last day they lived there.</summary>
public sealed record EndOccupancyRequest(DateOnly LastDay, bool AcknowledgeOpenDebt = false);

public sealed record TransferOccupancyResult(UnitOccupancyDto? Occupancy, string? Code = null, string? Message = null, long OpenMinorUnits = 0);

/// <summary>14.12.2026: corrects a resident's name, phone or e-mail; dates, role and the money stay as they are.</summary>
/// <summary><paramref name="NoContact"/>: no SMS or e-mail to this person (null keeps the current choice).</summary>
public sealed record UpdateOccupancyRequest(string FullName, string? PhoneNumber, string? Email, bool? NoContact = null);

public sealed record OccupancyUpdateResult(UnitOccupancyDto? Occupancy, string? Code = null, string? Message = null);

public sealed record BulkUnitImportRow(
    string BlockName,
    string UnitNumber,
    int FloorNumber,
    decimal AreaSquareMeters,
    decimal LandShareRatio,
    string? OwnerFullName,
    string? OwnerPhone,
    string? TenantFullName,
    string? TenantPhone);

public sealed record BulkUnitImportResult(
    int CreatedBlocks,
    int CreatedUnits,
    int CreatedOccupancies,
    int SkippedDuplicates,
    IReadOnlyList<string> Warnings);

/// <summary>07.12.2026: removing a unit, a resident record or an empty block that nothing else refers to yet.</summary>
public enum StructureDeleteOutcome
{
    Deleted = 1,
    NotFound = 2,
    Blocked = 3
}

public sealed record StructureDeleteResult(StructureDeleteOutcome Outcome, string? Code = null, string? Message = null)
{
    public static readonly StructureDeleteResult Deleted = new(StructureDeleteOutcome.Deleted);
    public static readonly StructureDeleteResult NotFound = new(StructureDeleteOutcome.NotFound);
    public static StructureDeleteResult Blocked(string code, string message) => new(StructureDeleteOutcome.Blocked, code, message);
}
