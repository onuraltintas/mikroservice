using SiteManagement.Domain;

namespace SiteManagement.Application;

public sealed record UserProfileDto(
    Guid IdentityUserId,
    string FullName,
    string? Email,
    string? PhoneNumber,
    string PreferredTheme,
    bool IsProfileCompleted,
    DateTimeOffset? KvkkAcceptedAtUtc,
    int PendingInvitationCount);

public sealed record CompleteUserProfileRequest(
    string FullName,
    string? PhoneNumber,
    string? PreferredTheme,
    bool AcceptKvkk,
    bool AutoAcceptPendingInvitations = true);

public sealed record PropertyMemberItemDto(
    Guid MembershipId,
    Guid IdentityUserId,
    string FullName,
    string? Email,
    string? PhoneNumber,
    PropertyRole Role,
    DateTimeOffset CreatedAtUtc);

public sealed record AssignPropertyRoleRequest(
    Guid TargetIdentityUserId,
    PropertyRole Role);

public sealed record CreatePropertyInvitationRequest(
    string Email,
    PropertyRole Role,
    Guid? UnitId,
    int ValidDays = 14);

public sealed record PropertyInvitationDto(
    Guid Id,
    Guid PropertyId,
    string Email,
    PropertyRole Role,
    Guid? UnitId,
    string InviteToken,
    DateTimeOffset ExpiresAtUtc,
    bool IsAccepted,
    bool IsRevoked);

public sealed record PropertyMembersAndInvitationsDto(
    IReadOnlyList<PropertyMemberItemDto> Members,
    IReadOnlyList<PropertyInvitationDto> PendingInvitations);

public sealed record PublicInvitationPreviewDto(
    bool IsValid,
    string? Error,
    string? PropertyName,
    string? MaskedEmail,
    PropertyRole? Role,
    DateTimeOffset? ExpiresAtUtc);

public sealed record VerifyInviteEmailRequest(string Token, string Email);

public sealed record VerifyInviteEmailResponse(bool IsValid);

public sealed record PropertyDirectoryItemDto(
    Guid Id,
    string Name,
    string? City,
    string? District,
    string JoinCode,
    PropertyType PropertyType,
    IReadOnlyList<string> BlockNames);

public sealed record CreateJoinRequestDto(
    Guid? PropertyId,
    string? JoinCode,
    PropertyRole RequestedRole,
    string? BlockName,
    string UnitNumber,
    string? Note);

public sealed record PropertyJoinRequestDto(
    Guid Id,
    Guid PropertyId,
    string PropertyName,
    Guid RequesterIdentityUserId,
    string FullName,
    string? Email,
    string? PhoneNumber,
    PropertyRole RequestedRole,
    string? BlockName,
    string UnitNumber,
    Guid? UnitId,
    string? Note,
    JoinRequestStatus Status,
    string? RejectionReason,
    DateTimeOffset CreatedAtUtc,
    DateTimeOffset? ReviewedAtUtc);

public sealed record ReviewJoinRequestDto(
    bool Approve,
    Guid? AssignedUnitId = null,
    string? RejectionReason = null);

public sealed record MyActiveMembershipDto(
    Guid PropertyId,
    string PropertyName,
    string JoinCode,
    PropertyRole Role);

public sealed record MyOnboardingStateDto(
    UserProfileDto Profile,
    IReadOnlyList<MyActiveMembershipDto> ActiveMemberships,
    IReadOnlyList<PropertyJoinRequestDto> PendingJoinRequests);
