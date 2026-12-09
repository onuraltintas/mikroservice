using EduPlatform.Shared.Kernel.Primitives;
using Identity.Domain.Entities;

using Identity.Application.Queries.GetAllUsers;
using Identity.Application.Queries.GetUserProfile;
using Identity.Application.DTOs.Institutions;
using Identity.Domain.Enums;
using EduPlatform.Shared.Contracts.Reporting;

namespace Identity.Application.Interfaces;

public interface IUserRepository
{
    Task AddAsync(User user, CancellationToken cancellationToken);
    void TrackProductAccessIfNew(User user, PlatformProduct product);
    Task<User?> GetByIdAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>
    /// Paket F L5 / PR #124 review L3: the current address of an active account, read without tracking or the
    /// role/permission graph; null when the account does not exist or is inactive (deactivated or erased).
    /// </summary>
    async Task<string?> GetActiveEmailAsync(Guid id, CancellationToken cancellationToken)
    {
        var user = await GetByIdAsync(id, cancellationToken);
        return user is { IsActive: true } ? user.Email : null;
    }
    Task<IReadOnlyList<SpeedReadingUserDirectoryItem>> GetSpeedReadingDirectoryAsync(
        IReadOnlyCollection<Guid> userIds,
        CancellationToken cancellationToken);
    Task<IReadOnlyList<Guid>> GetSpeedReadingAudienceUserIdsAsync(
        string? role,
        CancellationToken cancellationToken);
    Task<bool> IsSpeedReadingMembershipEligibleAsync(
        Guid userId,
        string role,
        CancellationToken cancellationToken) => Task.FromResult(false);
    Task<User?> GetByEmailAsync(string email, CancellationToken cancellationToken);
    Task<User?> GetByLoginAsync(string loginProvider, string providerKey, CancellationToken cancellationToken);
    Task<bool> TryAddLoginAsync(User user, UserLogin login, CancellationToken cancellationToken);
    void Delete(User user);
      Task<PagedList<UserProfileDto>> GetAllAsync(int page, int pageSize, string? searchTerm, string? role, bool? isActive, Guid? institutionId, CancellationToken cancellationToken, PlatformProduct? product = null);
      Task<UserSummaryDto> GetSummaryAsync(Guid? institutionId, CancellationToken cancellationToken, PlatformProduct? product = null);

    /// <summary>Erased accounts, newest first. The ordinary list and the summary leave them out.</summary>
    Task<PagedList<UserProfileDto>> GetErasedAsync(int page, int pageSize, CancellationToken cancellationToken) =>
        throw new NotSupportedException();
    Task<User?> GetByRefreshTokenAsync(string refreshToken, CancellationToken cancellationToken);
    Task<bool> RevokeRefreshTokenAsync(
        string refreshToken,
        string revokedByIp,
        string reason,
        CancellationToken cancellationToken);
    Task<bool> RotateRefreshTokenAsync(
        string refreshToken,
        RefreshToken replacementToken,
        string revokedByIp,
        string reason,
        CancellationToken cancellationToken);
    Task RevokeActiveRefreshTokensAsync(Guid userId, string reason, CancellationToken cancellationToken);

    /// <summary>E5 review M1: removes the account's external sign-ins (Google); saved with the unit of work.</summary>
    Task RemoveExternalLoginsAsync(Guid userId, CancellationToken cancellationToken) => throw new NotSupportedException();

    /// <summary>E5 review L1: true when a save failed on the unique address index.</summary>
    bool IsDuplicateEmailViolation(Exception exception) => false;

    /// <summary>
    /// When <paramref name="presentedToken"/> was already rotated, revokes every token of
    /// its family and returns <c>true</c>. A token rotated less than <see cref="Identity.Domain.Entities.RefreshToken.ReuseGrace"/>
    /// ago is only refused: two tabs that open together present the same token (live test 16.11.2026, #16).
    /// </summary>
    Task<bool> RevokeRefreshTokenFamilyOnReuseAsync(string presentedToken, CancellationToken cancellationToken, DateTime? utcNow = null) =>
        Task.FromResult(false);

    /// <summary>Deletes one batch of tokens that expired or were revoked before the cutoff.</summary>
    Task<int> PurgeRefreshTokensAsync(DateTime expiredOrRevokedBefore, int batchSize, CancellationToken cancellationToken) =>
        Task.FromResult(0);
    Task RevokeActiveRefreshTokensForProductAsync(
        Guid userId,
        PlatformProduct product,
        string reason,
        CancellationToken cancellationToken);
    Task RevokeActiveRefreshTokensForInstitutionAsync(Guid institutionId, string reason, CancellationToken cancellationToken);
    Task<List<User>> GetUsersByRolesAsync(List<string> roleNames, CancellationToken cancellationToken);
}

public interface IIdempotencyRepository
{
    Task<IdempotencyRecord?> GetAsync(
        string scope,
        string key,
        CancellationToken cancellationToken);

    Task AddAsync(IdempotencyRecord record, CancellationToken cancellationToken);
}

public interface IRoleRepository
{
    Task<Role?> GetByNameAsync(string roleName, CancellationToken cancellationToken);
    Task<Role?> GetByIdAsync(Guid id, CancellationToken cancellationToken);
    Task<Role?> GetByIdWithPermissionsAsync(Guid id, CancellationToken cancellationToken);
    Task<IEnumerable<Role>> GetAllAsync(CancellationToken cancellationToken);
    Task AddAsync(Role role, CancellationToken cancellationToken);
    void Delete(Role role);
    void AddRolePermission(RolePermission permission);
    void RemoveRolePermission(RolePermission permission);
    Task RemovePermissionFromAllRolesAsync(string permissionKey, CancellationToken cancellationToken);
}

public interface IInstitutionRepository
{
    Task<IReadOnlyList<InstitutionAdmin>> GetAdminsForRegistrationAsync(Guid userId, CancellationToken cancellationToken);
    Task AddAsync(Institution institution, CancellationToken cancellationToken);
    Task AddAdminAsync(InstitutionAdmin admin, CancellationToken cancellationToken);
    void RemoveAdmin(InstitutionAdmin admin);
    Task<PagedList<InstitutionDto>> GetAllAsync(int page, int pageSize, string? searchTerm, bool? isActive, Guid? institutionId, CancellationToken cancellationToken);
    Task<InstitutionDto?> GetDtoByIdAsync(Guid id, CancellationToken cancellationToken);
    Task<Institution?> GetByIdAsync(Guid id, CancellationToken cancellationToken);
    Task<bool> HasAdminAsync(Guid institutionId, Guid userId, PlatformProduct product, CancellationToken cancellationToken);
    Task<IReadOnlyList<Guid>> GetManagedSpeedReadingInstitutionIdsAsync(
        Guid userId,
        CancellationToken cancellationToken);

    Task<bool> CanManageSpeedReadingInstitutionAsync(
        Guid userId,
        Guid institutionId,
        CancellationToken cancellationToken);
    Task<IReadOnlyList<InstitutionAdminDto>> GetAdminsAsync(Guid institutionId, PlatformProduct product, CancellationToken cancellationToken);
    Task<InstitutionAdmin?> GetAdminAsync(Guid institutionId, Guid userId, PlatformProduct product, CancellationToken cancellationToken);
    Task<Guid?> GetInstitutionIdByAdminIdAsync(Guid adminUserId, PlatformProduct product, CancellationToken cancellationToken);
    /// <summary>
    /// The active institutions a user is an active admin of, in any product: the billing service keeps one account
    /// per institution and lets its admins buy for it.
    /// </summary>
    /// <summary>ADR-005 A4 / ADR-004: the active institution of a student's profile (the AI setting and the school name to mask).</summary>
    Task<IReadOnlyList<EduPlatform.Shared.Contracts.Billing.BillingInstitution>> GetStudentInstitutionsAsync(Guid userId, CancellationToken cancellationToken);
    /// <summary>ADR-004 L3.3: the active institutions a teacher works in (their teacher profile), for maxöğren seat pools.</summary>
    Task<IReadOnlyList<EduPlatform.Shared.Contracts.Billing.BillingInstitution>> GetTeachingInstitutionsAsync(Guid userId, CancellationToken cancellationToken);
    Task<IReadOnlyList<EduPlatform.Shared.Contracts.Billing.BillingInstitution>> GetAdministeredInstitutionsAsync(
        Guid userId, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<EduPlatform.Shared.Contracts.Billing.BillingInstitution>>([]);
    Task<Guid?> GetPrimaryInstitutionIdByUserIdAsync(Guid userId, PlatformProduct product, CancellationToken cancellationToken);
    Task<bool> IsUserInInstitutionAsync(Guid userId, Guid institutionId, PlatformProduct product, CancellationToken cancellationToken);
    Task<PagedList<InstitutionStudentRosterItem>> GetStudentRosterAsync(
        Guid institutionId,
        int pageNumber,
        int pageSize,
        string? searchTerm,
        int? gradeLevel,
        bool? isActive,
        Guid? teacherUserId,
        CancellationToken cancellationToken);
    Task<CoachingAdminAccessAuthorization?> AuthorizeCoachingAdminAsync(
        Guid viewerUserId,
        CancellationToken cancellationToken);
    /// <summary>Roadmap O13: an admin of several institutions may pick one (it must be theirs); the list is returned too.</summary>
    Task<CoachingAdminAccessAuthorization?> AuthorizeCoachingAdminAsync(
        Guid viewerUserId,
        Guid? preferredInstitutionId,
        CancellationToken cancellationToken) => AuthorizeCoachingAdminAsync(viewerUserId, cancellationToken);
    Task<SpeedReadingStudentSearch?> SearchSpeedReadingStudentsAsync(
        Guid viewerUserId,
        string searchTerm,
        CancellationToken cancellationToken);
    Task<CoachingTeacherAuthorization?> AuthorizeCoachingTeacherTargetsAsync(
        Guid teacherUserId,
        IReadOnlyCollection<Guid> studentUserIds,
        Guid? requestedInstitutionId,
        bool isSystemAdministrator,
        CancellationToken cancellationToken);
    Task<bool> IsActiveCoachingInstitutionStudentAsync(Guid institutionId, Guid studentUserId, CancellationToken cancellationToken) =>
        Task.FromResult(false);
    Task<CoachingStudentReadAuthorization?> AuthorizeCoachingStudentReadAsync(
        Guid viewerUserId,
        IReadOnlyCollection<Guid> studentUserIds,
        Guid? targetTeacherUserId,
        CancellationToken cancellationToken);
    Task<IReadOnlyCollection<Guid>?> GetCoachingReportStudentUserIdsAsync(
        Guid viewerUserId,
        Guid institutionId,
        int? gradeLevel,
        CancellationToken cancellationToken);
    Task<CoachingReportStudentPage?> GetCoachingReportStudentPageAsync(
        Guid viewerUserId,
        Guid institutionId,
        int? gradeLevel,
        int pageNumber,
        int pageSize,
        CancellationToken cancellationToken,
        string? search = null,
        Guid? teacherUserId = null);
    Task<CoachingReportTeacherPage?> GetCoachingReportTeacherPageAsync(
        Guid viewerUserId,
        Guid institutionId,
        int pageNumber,
        int pageSize,
        string? search,
        CancellationToken cancellationToken);
    Task<IReadOnlyList<SpeedReadingInstitutionScopeItem>> GetSpeedReadingInstitutionScopeAsync(
        CancellationToken cancellationToken);
}

public interface ILocationRepository
{
    Task<IReadOnlyList<Identity.Application.DTOs.ProvinceDto>> GetProvincesAsync(
        string? search,
        CancellationToken cancellationToken);
    Task<IReadOnlyList<Identity.Application.DTOs.DistrictDto>> GetDistrictsAsync(
        string provinceId,
        string? search,
        CancellationToken cancellationToken);
    Task<(Province Province, District District)?> GetLocationAsync(
        string provinceId,
        string districtId,
        CancellationToken cancellationToken);
}

public sealed record CoachingTeacherAuthorization(Guid? InstitutionId);
public sealed record CoachingAdminAccessAuthorization(bool IsGlobal, Guid? InstitutionId)
{
    public IReadOnlyList<CoachingAdminInstitution> Institutions { get; init; } = [];
}

public sealed record CoachingAdminInstitution(Guid Id, string Name);
public sealed record SpeedReadingStudentSearch(IReadOnlyCollection<Guid> StudentUserIds, bool HasMore);
public sealed record CoachingStudentReadAuthorization(IReadOnlyCollection<Guid> AllowedStudentUserIds);
public sealed record CoachingReportStudentPage(
    IReadOnlyCollection<Guid> StudentUserIds,
    int TotalCount,
    IReadOnlyCollection<CoachingReportStudentItem>? Students = null);

public sealed record CoachingReportTeacherPage(
    IReadOnlyCollection<CoachingReportTeacherItem> Teachers,
    int TotalCount);

public sealed record CoachingReportTeacherItem(
    Guid UserId,
    string FirstName,
    string LastName,
    string Email);

public sealed record CoachingReportStudentItem(
    Guid UserId,
    string FirstName,
    string LastName,
    string Email,
    int? GradeLevel,
    string? TeacherName,
    Guid? TeacherUserId = null);

public sealed record InstitutionStudentRosterItem(
    Guid UserId,
    string FirstName,
    string LastName,
    string Email,
    int? GradeLevel,
    bool IsActive,
    DateTime? LastLoginAt,
    DateTime CreatedAt,
    Guid? TeacherUserId,
    string? TeacherName);

public interface IUnitOfWork
{
    Task<int> SaveChangesAsync(CancellationToken cancellationToken);
    void ClearTracking();
}

public interface ITeacherRepository
{
    Task<TeacherProfile?> GetExistingForRegistrationAsync(Guid userId, CancellationToken cancellationToken);
    Task AddAsync(TeacherProfile teacher, CancellationToken cancellationToken);
    Task<TeacherProfile?> GetByUserIdAsync(Guid userId, CancellationToken cancellationToken);
    Task<TeacherProfile?> GetByUserIdAsync(Guid userId, Guid? institutionId, CancellationToken cancellationToken);
    Task<TeacherProfile?> GetByIdAsync(Guid id, CancellationToken cancellationToken);
    Task<PagedList<Identity.Application.Queries.GetTeacherStudents.TeacherStudentDto>> GetStudentsByTeacherUserIdAsync(
        Guid teacherUserId,
        int pageNumber,
        int pageSize,
        string? searchTerm,
        int? gradeLevel,
        bool? isActive,
        IReadOnlyCollection<Guid>? studentUserIds,
        CancellationToken cancellationToken);
    Task AddStudentAssignmentAsync(TeacherStudentAssignment assignment, CancellationToken cancellationToken);
    Task<TeacherStudentAssignment?> GetAssignmentAsync(Guid teacherId, Guid studentId, CancellationToken cancellationToken);
    Task<IReadOnlyList<TeacherStudentAssignment>> GetActiveAssignmentsForStudentAsync(
        Guid studentId,
        Guid institutionId,
        CancellationToken cancellationToken);
    Task<IReadOnlyList<TeacherStudentAssignment>> GetActiveAssignmentsForTeacherAsync(
        Guid teacherId,
        Guid institutionId,
        CancellationToken cancellationToken);
}

public interface IStudentRepository
{
    Task AddAsync(StudentProfile student, CancellationToken cancellationToken);
    Task<StudentProfile?> GetExistingForRegistrationAsync(Guid userId, CancellationToken cancellationToken);
    Task<StudentProfile?> GetByUserIdAsync(Guid userId, CancellationToken cancellationToken);
    Task<StudentProfile?> GetByUserIdAsync(Guid userId, Guid? institutionId, CancellationToken cancellationToken);
    Task<StudentProfile?> GetByIdAsync(Guid id, CancellationToken cancellationToken);
}

public interface IInvitationRepository
{
    Task AddAsync(Invitation invitation, CancellationToken cancellationToken);
    Task<Invitation?> GetByIdAsync(Guid id, CancellationToken cancellationToken);
    Task<List<Invitation>> GetPendingByEmailAsync(string email, CancellationToken cancellationToken);
    Task<List<PendingInvitationReadModel>> GetPendingWithInviterEmailAsync(
        string email,
        CancellationToken cancellationToken);
    Task<List<Invitation>> GetByInviterIdAsync(Guid inviterId, CancellationToken cancellationToken);
    Task<List<Invitation>> GetPendingByInviterIdAsync(
        Guid inviterId,
        DateTime now,
        CancellationToken cancellationToken);
}

public sealed record PendingInvitationReadModel(
    Guid Id,
    string InviterEmail,
    InvitationType Type,
    InvitationStatus Status,
    string? Message,
    DateTime CreatedAt,
    DateTime ExpiresAt);
