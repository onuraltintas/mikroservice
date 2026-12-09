using Identity.Application.Interfaces;
using Identity.Application.Exceptions;
using Identity.Application.Authorization;
using Identity.Domain.Entities;
using Identity.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Npgsql;

using Identity.Application.Queries.GetAllUsers;
using Identity.Application.Queries.GetUserProfile;
using Identity.Application.Queries.GetTeacherStudents;
using Identity.Application.DTOs.Institutions;
using Identity.Application.DTOs;
using Identity.Domain.Enums;
using EduPlatform.Shared.Contracts.Reporting;

namespace Identity.Infrastructure.Repositories;

/// <summary>
/// V1 (audit finding): the parents among an institution's people are those with a verified Mother/Father/Guardian link
/// to one of its active students (the legacy StudentProfile.ParentId was removed in V6a).
/// </summary>
internal static class InstitutionParentScope
{
    public static IQueryable<Guid> VerifiedParentUserIds(IdentityDbContext context, Guid institutionId) =>
        from link in context.ParentStudentRelationships
        where link.Status == ParentStudentRelationshipStatus.Verified
            && (link.Relationship == ParentRelationship.Mother || link.Relationship == ParentRelationship.Father
                || link.Relationship == ParentRelationship.Guardian)
            && context.StudentProfiles.Any(student => student.UserId == link.StudentUserId
                && student.InstitutionId == institutionId
                && student.IsActive
                && student.User.IsActive
                && student.Institution != null
                && student.Institution.IsActive)
        select link.ParentUserId;
}

public sealed class LocationRepository : ILocationRepository
{
    private readonly IdentityDbContext _context;

    public LocationRepository(IdentityDbContext context)
    {
        _context = context;
    }

    /// <summary>
    /// E2 (#15): the 81 provinces (and at most a few dozen districts of one province) are listed in Turkish alphabetical order
    /// (Ç after C, I before İ, Ş after S), which the database collation does not give, and found with either ı/i or I/İ.
    /// </summary>
    public async Task<IReadOnlyList<ProvinceDto>> GetProvincesAsync(
        string? search,
        CancellationToken cancellationToken)
    {
        var provinces = await _context.Provinces.AsNoTracking()
            .Select(province => new ProvinceDto(province.Id, province.Name))
            .ToListAsync(cancellationToken);
        return TurkishPlaceNames.Filter(provinces, province => province.Name, search);
    }

    public async Task<IReadOnlyList<DistrictDto>> GetDistrictsAsync(
        string provinceId,
        string? search,
        CancellationToken cancellationToken)
    {
        var districts = await _context.Districts.AsNoTracking()
            .Where(district => district.ProvinceId == provinceId)
            .Select(district => new DistrictDto(district.Id, district.ProvinceId, district.Name))
            .ToListAsync(cancellationToken);
        return TurkishPlaceNames.Filter(districts, district => district.Name, search);
    }

    public async Task<(Province Province, District District)?> GetLocationAsync(
        string provinceId,
        string districtId,
        CancellationToken cancellationToken)
    {
        var district = await _context.Districts
            .Include(candidate => candidate.Province)
            .SingleOrDefaultAsync(candidate =>
                candidate.Id == districtId && candidate.ProvinceId == provinceId,
                cancellationToken);

        return district is null ? null : (district.Province, district);
    }
}

public class UserRepository : IUserRepository
{
    private readonly IdentityDbContext _context;

    public UserRepository(IdentityDbContext context)
    {
        _context = context;
    }

    public async Task AddAsync(User user, CancellationToken cancellationToken)
    {
        await _context.Users.AddAsync(user, cancellationToken);
    }

    public void TrackProductAccessIfNew(User user, PlatformProduct product)
    {
        var access = user.ProductAccesses.SingleOrDefault(candidate => candidate.Product == product);
        if (access is not null)
        {
            _context.Entry(access).State = EntityState.Added;
        }
    }

    public async Task<User?> GetByIdAsync(Guid id, CancellationToken cancellationToken)
    {
        return await _context.Users
            .Include(u => u.ProductAccesses)
            .Include(u => u.Roles)
                .ThenInclude(ur => ur.Role)
                    .ThenInclude(r => r.Permissions)
            .FirstOrDefaultAsync(u => u.Id == id, cancellationToken);
    }

    public async Task<string?> GetActiveEmailAsync(Guid id, CancellationToken cancellationToken)
    {
        return await _context.Users
            .AsNoTracking()
            .Where(u => u.Id == id && u.IsActive)
            .Select(u => u.Email)
            .FirstOrDefaultAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<SpeedReadingUserDirectoryItem>> GetSpeedReadingDirectoryAsync(
        IReadOnlyCollection<Guid> userIds,
        CancellationToken cancellationToken)
    {
        var ids = userIds
            .Where(id => id != Guid.Empty)
            .Distinct()
            .ToList();
        if (ids.Count == 0)
            return [];

        return await _context.Users
            .AsNoTracking()
            .Where(user => Enumerable.Contains(ids, user.Id))
            .Where(user => user.ProductAccesses.Any(access =>
                access.Product == PlatformProduct.SpeedReading && access.IsActive))
            .Select(user => new SpeedReadingUserDirectoryItem(
                user.Id,
                user.FirstName,
                user.LastName,
                user.IsActive)
            {
                Email = user.Email
            })
            .ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<Guid>> GetSpeedReadingAudienceUserIdsAsync(
        string? role,
        CancellationToken cancellationToken)
    {
        var query = _context.Users
            .AsNoTracking()
            .Where(user => user.IsActive
                && user.ProductAccesses.Any(access =>
                    access.Product == PlatformProduct.SpeedReading && access.IsActive));

        if (!string.IsNullOrWhiteSpace(role))
        {
            var normalizedRole = role.Trim();
            query = query.Where(user => user.Roles.Any(userRole =>
                !userRole.Role.IsDeleted
                && userRole.Role.Name == normalizedRole));
        }

        return await query
            .Select(user => user.Id)
            .ToListAsync(cancellationToken);
    }

    public Task<bool> IsSpeedReadingMembershipEligibleAsync(
        Guid userId,
        string role,
        CancellationToken cancellationToken)
    {
        var normalizedRole = role.Trim();
        if (userId == Guid.Empty
            || !(string.Equals(normalizedRole, "Student", StringComparison.OrdinalIgnoreCase)
                || string.Equals(normalizedRole, "Teacher", StringComparison.OrdinalIgnoreCase)))
        {
            return Task.FromResult(false);
        }

        var canonicalRole = string.Equals(normalizedRole, "Student", StringComparison.OrdinalIgnoreCase)
            ? "Student"
            : "Teacher";

        return _context.Users.AsNoTracking().AnyAsync(user =>
                user.Id == userId
                && user.IsActive
                && user.ProductAccesses.Any(access =>
                    access.Product == PlatformProduct.SpeedReading && access.IsActive)
                && user.Roles.Any(userRole =>
                    userRole.Product == PlatformProduct.SpeedReading
                    && !userRole.Role.IsDeleted
                    && userRole.Role.Name == canonicalRole),
            cancellationToken);
    }

    public async Task<User?> GetByEmailAsync(string email, CancellationToken cancellationToken)
    {
        var normalizedEmail = User.NormalizeEmail(email);
        return await _context.Users
            .Include(u => u.ProductAccesses)
            .Include(u => u.Roles)
                .ThenInclude(ur => ur.Role)
                    .ThenInclude(r => r.Permissions)
            .FirstOrDefaultAsync(u => u.Email == normalizedEmail, cancellationToken);
    }

    public async Task<User?> GetByLoginAsync(
        string loginProvider,
        string providerKey,
        CancellationToken cancellationToken)
    {
        return await _context.Users
            .Include(u => u.Logins)
            .Include(u => u.ProductAccesses)
            .Include(u => u.Roles)
                .ThenInclude(ur => ur.Role)
                    .ThenInclude(r => r.Permissions)
            .FirstOrDefaultAsync(
                user => user.Logins.Any(login =>
                    login.LoginProvider == loginProvider
                    && login.ProviderKey == providerKey),
                cancellationToken);
    }

    public async Task<bool> TryAddLoginAsync(
        User user,
        UserLogin login,
        CancellationToken cancellationToken)
    {
        // The login is created with an assigned Guid. When it is only added to
        // the aggregate navigation, EF Core can infer Modified instead of Added
        // and issue an UPDATE for a row that does not exist. Register the new
        // dependent explicitly so the external-login insert is deterministic.
        _context.UserLogins.Add(login);

        try
        {
            await _context.SaveChangesAsync(cancellationToken);
            user.AddLogin(login);
            return true;
        }
        catch (DbUpdateException exception) when (IsExternalLoginConstraintViolation(exception))
        {
            _context.Entry(login).State = EntityState.Detached;
            // SaveChanges rolls the transaction back, but EF keeps scalar
            // changes in the tracked aggregate. Reload it so a caller that
            // continues using this scoped context cannot accidentally persist
            // those changes after the duplicate-login result.
            await _context.Entry(user).ReloadAsync(cancellationToken);
            return false;
        }
    }

    private static bool IsExternalLoginConstraintViolation(DbUpdateException exception) =>
        exception.InnerException is PostgresException postgresException
        && string.Equals(
            postgresException.ConstraintName,
            "IX_UserLogins_LoginProvider_ProviderKey",
            StringComparison.Ordinal);

    /// <summary>A concurrent registration won the race for the same (normalised) address.</summary>
    public async Task RemoveExternalLoginsAsync(Guid userId, CancellationToken cancellationToken)
    {
        var logins = await _context.Set<UserLogin>().Where(login => login.UserId == userId).ToListAsync(cancellationToken);
        _context.Set<UserLogin>().RemoveRange(logins);
    }

    bool IUserRepository.IsDuplicateEmailViolation(Exception exception) =>
        exception is DbUpdateException update && IsDuplicateEmailViolation(update);

    public static bool IsDuplicateEmailViolation(DbUpdateException exception) =>
        exception.InnerException is PostgresException postgresException
        && postgresException.SqlState == PostgresErrorCodes.UniqueViolation
        && string.Equals(postgresException.ConstraintName, "IX_users_Email", StringComparison.Ordinal);

    public void Delete(User user)
    {
        _context.Users.Remove(user);
    }

    public async Task<User?> GetByRefreshTokenAsync(string refreshToken, CancellationToken cancellationToken)
    {
        // Read only the session data needed by the handler. RefreshToken.Id is
        // not used here because refresh rotation is performed atomically by
        // token value below; this keeps the flow independent from EF's entity
        // materialization of inherited keys.
        var now = DateTime.UtcNow;
        var digest = RefreshToken.Digest(refreshToken);
        var matchedToken = await _context.RefreshTokens
            .AsNoTracking()
            .Where(token => token.Token == digest
                && token.RevokedAt == null
                && token.ExpiresAt > now)
            .Select(token => new
            {
                token.UserId,
                token.ExpiresAt,
                token.IsPersistent,
                token.MfaVerifiedAt,
                token.Product,
                token.FamilyId,
                token.SessionStartedAt
            })
            .FirstOrDefaultAsync(cancellationToken);

        if (matchedToken is null)
            return null;

        var user = await _context.Users
            .AsNoTracking()
            .Include(u => u.ProductAccesses)
            .Include(u => u.Roles)
                .ThenInclude(userRole => userRole.Role)
                    .ThenInclude(role => role.Permissions)
            .FirstOrDefaultAsync(u => u.Id == matchedToken.UserId, cancellationToken);

        if (user is null)
            return null;

        user.AddRefreshToken(RefreshToken.Create(
            matchedToken.UserId,
            refreshToken,
            matchedToken.ExpiresAt,
            createdByIp: null,
            matchedToken.IsPersistent,
            matchedToken.MfaVerifiedAt,
            matchedToken.Product,
            matchedToken.FamilyId,
            matchedToken.SessionStartedAt));
        return user;
    }

    public async Task<bool> RevokeRefreshTokenAsync(
        string refreshToken,
        string revokedByIp,
        string reason,
        CancellationToken cancellationToken)
    {
        var now = DateTime.UtcNow;
        var digest = RefreshToken.Digest(refreshToken);
        var affectedRows = await _context.RefreshTokens
            .Where(token => token.Token == digest && token.RevokedAt == null)
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(token => token.RevokedAt, now)
                .SetProperty(token => token.RevokedByIp, revokedByIp)
                .SetProperty(token => token.ReasonRevoked, reason)
                .SetProperty(token => token.UpdatedAt, now), cancellationToken);

        return affectedRows == 1;
    }

    public async Task<bool> RotateRefreshTokenAsync(
        string refreshToken,
        RefreshToken replacementToken,
        string revokedByIp,
        string reason,
        CancellationToken cancellationToken)
    {
        var executionStrategy = _context.Database.CreateExecutionStrategy();
        return await executionStrategy.ExecuteAsync(async () =>
        {
            await using var transaction = await _context.Database.BeginTransactionAsync(cancellationToken);

            var now = DateTime.UtcNow;
            var digest = RefreshToken.Digest(refreshToken);
            var affectedRows = await _context.RefreshTokens
                .Where(token => token.Token == digest
                    && token.RevokedAt == null
                    && token.ExpiresAt > now)
                .ExecuteUpdateAsync(setters => setters
                    .SetProperty(token => token.RevokedAt, now)
                    .SetProperty(token => token.RevokedByIp, revokedByIp)
                    .SetProperty(token => token.ReasonRevoked, reason)
                    .SetProperty(token => token.UpdatedAt, now), cancellationToken);

            if (affectedRows != 1)
            {
                await transaction.RollbackAsync(cancellationToken);
                return false;
            }

            await _context.RefreshTokens.AddAsync(replacementToken, cancellationToken);
            await _context.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return true;
        });
    }

    public async Task<bool> RevokeRefreshTokenFamilyOnReuseAsync(
        string presentedToken,
        CancellationToken cancellationToken,
        DateTime? utcNow = null)
    {
        // A token that was already exchanged for a successor is being presented again:
        // either the client or a thief holds a stale copy. Neither can be told apart, so
        // the whole sign-in (every token of the family) is ended.
        var digest = RefreshToken.Digest(presentedToken);
        var reused = await _context.RefreshTokens
            .AsNoTracking()
            .Where(token => token.Token == digest
                && token.RevokedAt != null
                && token.ReasonRevoked == RefreshToken.RotatedReason)
            .Select(token => new { token.FamilyId, token.RevokedAt })
            .FirstOrDefaultAsync(cancellationToken);
        if (reused is null)
        {
            return false;
        }

        var now = utcNow ?? DateTime.UtcNow;
        // Two tabs that open together present the same token; the later one is refused, the session stays.
        if (reused.RevokedAt is { } rotatedAt && now - rotatedAt <= RefreshToken.ReuseGrace)
        {
            return false;
        }

        await _context.RefreshTokens
            .Where(token => token.FamilyId == reused.FamilyId && token.RevokedAt == null)
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(token => token.RevokedAt, now)
                .SetProperty(token => token.RevokedByIp, "system")
                .SetProperty(token => token.ReasonRevoked, "refresh token reuse detected")
                .SetProperty(token => token.UpdatedAt, now), cancellationToken);
        return true;
    }

    public async Task<int> PurgeRefreshTokensAsync(
        DateTime expiredOrRevokedBefore,
        int batchSize,
        CancellationToken cancellationToken)
    {
        var batch = _context.RefreshTokens
            .Where(token => token.ExpiresAt < expiredOrRevokedBefore
                || token.RevokedAt != null && token.RevokedAt < expiredOrRevokedBefore)
            .OrderBy(token => token.ExpiresAt)
            .Select(token => token.Id)
            .Take(batchSize);
        return await _context.RefreshTokens
            .Where(token => batch.Contains(token.Id))
            .ExecuteDeleteAsync(cancellationToken);
    }

    public async Task RevokeActiveRefreshTokensAsync(
        Guid userId,
        string reason,
        CancellationToken cancellationToken)
    {
        var now = DateTime.UtcNow;
        var activeTokens = await _context.RefreshTokens
            .Where(token => token.UserId == userId
                && token.RevokedAt == null
                && token.ExpiresAt > now)
            .ToListAsync(cancellationToken);

        foreach (var token in activeTokens)
        {
            token.Revoke("system", reason);
        }
    }

    public async Task RevokeActiveRefreshTokensForProductAsync(
        Guid userId,
        PlatformProduct product,
        string reason,
        CancellationToken cancellationToken)
    {
        var now = DateTime.UtcNow;
        var activeTokens = await _context.RefreshTokens
            .Where(token => token.UserId == userId
                && token.Product == product
                && token.RevokedAt == null
                && token.ExpiresAt > now)
            .ToListAsync(cancellationToken);

        foreach (var token in activeTokens)
        {
            token.Revoke("system", reason);
        }
    }

    public async Task RevokeActiveRefreshTokensForInstitutionAsync(
        Guid institutionId,
        string reason,
        CancellationToken cancellationToken)
    {
        var now = DateTime.UtcNow;
        var activeTokens = await _context.RefreshTokens
            .Where(token => token.RevokedAt == null
                && token.ExpiresAt > now
                && (_context.InstitutionAdmins.Any(admin =>
                        admin.InstitutionId == institutionId && admin.UserId == token.UserId)
                    || _context.TeacherProfiles.Any(teacher =>
                        teacher.InstitutionId == institutionId && teacher.UserId == token.UserId)
                    // V1 (audit): parents are not institution members; their sessions outlive a child's institution.
                    || _context.StudentProfiles.Any(student =>
                        student.InstitutionId == institutionId && student.UserId == token.UserId)))
            .ToListAsync(cancellationToken);

        foreach (var token in activeTokens)
        {
            token.Revoke("system", reason);
        }
    }

    public async Task<PagedList<UserProfileDto>> GetAllAsync(int page, int pageSize, string? searchTerm, string? role, bool? isActive, Guid? institutionId, CancellationToken cancellationToken, PlatformProduct? product = null)
    {
        if (page is < 1 or > GetAllUsersQuery.MaxPageNumber)
        {
            throw new ArgumentOutOfRangeException(nameof(page));
        }

        if (pageSize is < 1 or > GetAllUsersQuery.MaxPageSize)
        {
            throw new ArgumentOutOfRangeException(nameof(pageSize));
        }

        // 16.11.2026: an erased account keeps its row (requests, audit and payment records point at it) but is not a user.
        var query = _context.Users
            .AsNoTracking()
            .Where(user => !user.Email.EndsWith(User.ErasedEmailDomain));

        if (product is { } scopedProduct)
        {
            query = query.Where(user => user.ProductAccesses.Any(access =>
                access.Product == scopedProduct && access.IsActive));
        }

        if (institutionId.HasValue)
        {
            var scopedInstitutionId = institutionId.Value;
            var parents = InstitutionParentScope.VerifiedParentUserIds(_context, scopedInstitutionId);
            query = query.Where(u =>
                _context.InstitutionAdmins.Any(a =>
                    a.UserId == u.Id &&
                    a.InstitutionId == scopedInstitutionId &&
                    a.IsActive &&
                    a.Institution.IsActive) ||
                _context.TeacherProfiles.Any(t =>
                    t.UserId == u.Id &&
                    t.InstitutionId == scopedInstitutionId &&
                    t.IsActive &&
                    t.Institution != null &&
                    t.Institution.IsActive) ||
                _context.StudentProfiles.Any(s =>
                    s.UserId == u.Id &&
                    s.InstitutionId == scopedInstitutionId &&
                    s.IsActive &&
                    s.Institution != null &&
                    s.Institution.IsActive) ||
                parents.Contains(u.Id));
        }

        if (!string.IsNullOrWhiteSpace(searchTerm))
        {
            var searchPattern = $"%{searchTerm}%";
            query = query.Where(u =>
                EF.Functions.ILike(u.Email, searchPattern) ||
                EF.Functions.ILike(u.FirstName, searchPattern) ||
                EF.Functions.ILike(u.LastName, searchPattern) ||
                EF.Functions.ILike(u.FirstName + " " + u.LastName, searchPattern));
        }

        if (isActive.HasValue)
        {
            query = query.Where(u => u.IsActive == isActive.Value);
        }

        if (!string.IsNullOrWhiteSpace(role))
        {
            query = query.Where(user => user.Roles.Any(userRole =>
                userRole.Role.Name == role
                && (product == null
                    || userRole.Product == product
                    || userRole.Product == null
                    && userRole.Role.Name == Identity.Domain.Enums.UserRole.SystemAdmin.ToString())));
        }

        var totalCount = await query.CountAsync(cancellationToken);

        var users = await query
            .OrderByDescending(u => u.CreatedAt)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Include(u => u.ProductAccesses)
            .Include(u => u.Roles)
            .ThenInclude(ur => ur.Role)
            .ToListAsync(cancellationToken);

        var dtos = users.Select(u => new UserProfileDto
        {
            UserId = u.Id,
            Email = u.Email,
            Role = GetVisibleRoles(u, product).FirstOrDefault()?.Role?.Name ?? "Unknown",
            FirstName = u.FirstName,
            LastName = u.LastName,
            FullName = (string.IsNullOrWhiteSpace(u.FirstName) && string.IsNullOrWhiteSpace(u.LastName)) 
                ? "-" 
                : $"{u.FirstName} {u.LastName}".Trim(),
            IsActive = u.IsActive,
            EmailConfirmed = u.EmailConfirmed,
            MfaEnabled = u.MfaEnabled,
            PhoneNumber = u.PhoneNumber,
            LastLoginAt = u.LastLoginAt,
            CreatedAt = u.CreatedAt,
            Roles = GetVisibleRoles(u, product).Select(userRole => userRole.Role.Name).ToList(),
            ProductRoles = GetVisibleRoles(u, product)
                .Select(userRole => new UserProductRoleDto(
                    userRole.Role.Name,
                    userRole.Product?.ToRouteValue(),
                    userRole.Role.IsDeleted))
                .ToList(),
            ProductAccesses = u.ProductAccesses
                .Select(access => new UserProductAccessDto(access.Product.ToRouteValue(), access.IsActive))
                .ToList()
        }).ToList();

        return new PagedList<UserProfileDto>(dtos, totalCount, page, pageSize);
    }

    public async Task<PagedList<UserProfileDto>> GetErasedAsync(int page, int pageSize, CancellationToken cancellationToken)
    {
        if (page is < 1 or > GetAllUsersQuery.MaxPageNumber) throw new ArgumentOutOfRangeException(nameof(page));
        if (pageSize is < 1 or > GetAllUsersQuery.MaxPageSize) throw new ArgumentOutOfRangeException(nameof(pageSize));

        var query = _context.Users.AsNoTracking().Where(user => user.Email.EndsWith(User.ErasedEmailDomain));
        var totalCount = await query.CountAsync(cancellationToken);
        var erased = await query
            .OrderByDescending(user => user.UpdatedAt)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(user => new { user.Id, user.Email, user.CreatedAt })
            .ToListAsync(cancellationToken);

        return new PagedList<UserProfileDto>(
            erased.Select(user => new UserProfileDto
            {
                UserId = user.Id,
                Email = user.Email,
                Role = "-",
                FullName = "-",
                IsActive = false,
                CreatedAt = user.CreatedAt
            }).ToList(),
            totalCount, page, pageSize);
    }

    public async Task<UserSummaryDto> GetSummaryAsync(
        Guid? institutionId,
        CancellationToken cancellationToken,
        PlatformProduct? product = null)
    {
        var query = _context.Users.AsNoTracking()
            .Where(user => !user.Email.EndsWith(User.ErasedEmailDomain));
        if (product is { } scopedProduct)
        {
            query = query.Where(user => user.ProductAccesses.Any(access =>
                access.Product == scopedProduct && access.IsActive));
        }
        if (institutionId.HasValue)
        {
            var scopedInstitutionId = institutionId.Value;
            var parents = InstitutionParentScope.VerifiedParentUserIds(_context, scopedInstitutionId);
            query = query.Where(u =>
                _context.InstitutionAdmins.Any(a =>
                    a.UserId == u.Id && a.InstitutionId == scopedInstitutionId && a.IsActive && a.Institution.IsActive) ||
                _context.TeacherProfiles.Any(t =>
                    t.UserId == u.Id && t.InstitutionId == scopedInstitutionId && t.IsActive && t.Institution != null && t.Institution.IsActive) ||
                _context.StudentProfiles.Any(s =>
                    s.UserId == u.Id && s.InstitutionId == scopedInstitutionId && s.IsActive && s.Institution != null && s.Institution.IsActive) ||
                parents.Contains(u.Id));
        }

        var totalUsers = await query.CountAsync(cancellationToken);
        var activeUsers = await query.CountAsync(user => user.IsActive, cancellationToken);
        return new UserSummaryDto(totalUsers, activeUsers, totalUsers - activeUsers);
    }

    public async Task<List<User>> GetUsersByRolesAsync(List<string> roleNames, CancellationToken cancellationToken)
    {
        return await _context.Users
            .Where(u => u.Roles.Any(r => Enumerable.Contains(roleNames, r.Role.Name)))
            .ToListAsync(cancellationToken);
    }

    private static IEnumerable<Identity.Domain.Entities.UserRole> GetVisibleRoles(
        User user,
        PlatformProduct? product) => product is null
        ? user.Roles
        : user.Roles.Where(userRole => userRole.Product == product
            || userRole.Product is null
            && userRole.Role.Name == Identity.Domain.Enums.UserRole.SystemAdmin.ToString());
}

public class InstitutionRepository : IInstitutionRepository
{
    public void RemoveAdmin(InstitutionAdmin admin) => _context.InstitutionAdmins.Remove(admin);

    public async Task<IReadOnlyList<InstitutionAdmin>> GetAdminsForRegistrationAsync(Guid userId, CancellationToken cancellationToken) =>
        await _context.InstitutionAdmins.IgnoreQueryFilters().Where(admin => admin.UserId == userId).ToListAsync(cancellationToken);
    private readonly IdentityDbContext _context;

    private sealed record TeacherReadProfile(Guid Id, Guid? InstitutionId, bool CanViewAllInstitutionStudents);
    private sealed record StudentReadProfile(
        Guid Id,
        Guid UserId,
        Guid? InstitutionId,
        bool ShareProgressWithTeachers);
    private sealed record TeacherStudentReadAssignment(Guid TeacherId, Guid StudentId, Guid? InstitutionId);

    public InstitutionRepository(IdentityDbContext context)
    {
        _context = context;
    }

    public async Task AddAsync(Institution institution, CancellationToken cancellationToken)
    {
        await _context.Institutions.AddAsync(institution, cancellationToken);
    }

    public async Task AddAdminAsync(InstitutionAdmin admin, CancellationToken cancellationToken)
    {
        await _context.InstitutionAdmins.AddAsync(admin, cancellationToken);
    }

    public async Task<IReadOnlyList<SpeedReadingInstitutionScopeItem>> GetSpeedReadingInstitutionScopeAsync(
        CancellationToken cancellationToken)
    {
        return await _context.Institutions
            .AsNoTracking()
            .Where(institution => institution.Admins.Any(admin =>
                admin.Product == PlatformProduct.SpeedReading
                && admin.IsActive
                && admin.User.IsActive))
            .OrderBy(institution => institution.Id)
            .Select(institution => new SpeedReadingInstitutionScopeItem(
                institution.Id,
                institution.Name,
                institution.IsActive))
            .ToListAsync(cancellationToken);
    }

    public async Task<PagedList<InstitutionDto>> GetAllAsync(
        int page,
        int pageSize,
        string? searchTerm,
        bool? isActive,
        Guid? institutionId,
        CancellationToken cancellationToken)
    {
        var query = _context.Institutions.AsNoTracking().AsQueryable();

        if (institutionId.HasValue)
        {
            query = query.Where(institution => institution.Id == institutionId.Value);
        }

        if (!string.IsNullOrWhiteSpace(searchTerm))
        {
            var normalizedSearch = searchTerm.Trim();
            var pattern = $"%{normalizedSearch.ToLowerInvariant()}%";
            query = query.Where(institution =>
                EF.Functions.Like(institution.Name.ToLower(), pattern)
                || (institution.City != null && EF.Functions.Like(institution.City.ToLower(), pattern))
                || (institution.Email != null && EF.Functions.Like(institution.Email.ToLower(), pattern)));
        }

        if (isActive.HasValue)
        {
            query = query.Where(institution => institution.IsActive == isActive.Value);
        }

        var totalCount = await query.CountAsync(cancellationToken);
        var institutions = await query
            .OrderByDescending(institution => institution.CreatedAt)
            .ThenBy(institution => institution.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(institution => new InstitutionDto(
                institution.Id,
                institution.Name,
                institution.Type,
                institution.LogoUrl,
                institution.Address,
                institution.City,
                institution.District,
                institution.ProvinceId,
                institution.DistrictId,
                institution.Phone,
                institution.Email,
                institution.Website,
                institution.IsActive,
                institution.Students.Count(student => student.IsActive),
                institution.Teachers.Count(teacher => teacher.IsActive),
                institution.Admins.Count(admin => admin.IsActive),
                institution.CreatedAt))
            .ToListAsync(cancellationToken);

        return new PagedList<InstitutionDto>(institutions, totalCount, page, pageSize);
    }

    public Task<Institution?> GetByIdAsync(Guid id, CancellationToken cancellationToken)
    {
        return _context.Institutions.FirstOrDefaultAsync(institution => institution.Id == id, cancellationToken);
    }

    public Task<InstitutionDto?> GetDtoByIdAsync(Guid id, CancellationToken cancellationToken)
    {
        return _context.Institutions
            .AsNoTracking()
            .Where(institution => institution.Id == id)
            .Select(institution => new InstitutionDto(
                institution.Id,
                institution.Name,
                institution.Type,
                institution.LogoUrl,
                institution.Address,
                institution.City,
                institution.District,
                institution.ProvinceId,
                institution.DistrictId,
                institution.Phone,
                institution.Email,
                institution.Website,
                institution.IsActive,
                institution.Students.Count(student => student.IsActive),
                institution.Teachers.Count(teacher => teacher.IsActive),
                institution.Admins.Count(admin => admin.IsActive),
                institution.CreatedAt))
            .FirstOrDefaultAsync(cancellationToken);
    }

    public Task<bool> HasAdminAsync(Guid institutionId, Guid userId, PlatformProduct product, CancellationToken cancellationToken)
    {
        return _context.InstitutionAdmins.AnyAsync(admin =>
            admin.InstitutionId == institutionId && admin.UserId == userId
            && admin.Product == product && admin.IsActive,
            cancellationToken);
    }

    public Task<bool> CanManageSpeedReadingInstitutionAsync(
        Guid userId,
        Guid institutionId,
        CancellationToken cancellationToken)
    {
        if (userId == Guid.Empty || institutionId == Guid.Empty)
            return Task.FromResult(false);

        return ActiveSpeedReadingAdministrations(userId)
            .AnyAsync(admin => admin.InstitutionId == institutionId, cancellationToken);
    }

    public async Task<IReadOnlyList<Guid>> GetManagedSpeedReadingInstitutionIdsAsync(
        Guid userId,
        CancellationToken cancellationToken)
    {
        if (userId == Guid.Empty)
            return [];

        return await ActiveSpeedReadingAdministrations(userId)
            .Select(admin => admin.InstitutionId)
            .Distinct()
            .ToListAsync(cancellationToken);
    }

    private IQueryable<InstitutionAdmin> ActiveSpeedReadingAdministrations(Guid userId) =>
        _context.InstitutionAdmins.AsNoTracking().Where(admin =>
            admin.UserId == userId
            && admin.Product == PlatformProduct.SpeedReading
            && admin.IsActive
            && admin.User.IsActive
            && admin.User.ProductAccesses.Any(access =>
                access.Product == PlatformProduct.SpeedReading && access.IsActive)
            && admin.User.Roles.Any(userRole =>
                userRole.Product == PlatformProduct.SpeedReading
                && !userRole.Role.IsDeleted
                && (userRole.Role.Name == Identity.Domain.Enums.UserRole.InstitutionAdmin.ToString()
                    || userRole.Role.Name == Identity.Domain.Enums.UserRole.InstitutionOwner.ToString()))
            && admin.Institution.IsActive);

    public async Task<IReadOnlyList<InstitutionAdminDto>> GetAdminsAsync(
        Guid institutionId,
        PlatformProduct product,
        CancellationToken cancellationToken)
    {
        return await _context.InstitutionAdmins
            .AsNoTracking()
            .Where(admin => admin.InstitutionId == institutionId && admin.Product == product)
            .OrderByDescending(admin => admin.IsActive)
            .ThenBy(admin => admin.User.Email)
            .Select(admin => new InstitutionAdminDto(
                admin.UserId,
                admin.User.Email,
                admin.User.FirstName,
                admin.User.LastName,
                admin.Role,
                admin.IsActive))
            .ToListAsync(cancellationToken);
    }

    public Task<InstitutionAdmin?> GetAdminAsync(
        Guid institutionId,
        Guid userId,
        PlatformProduct product,
        CancellationToken cancellationToken)
    {
        return _context.InstitutionAdmins.FirstOrDefaultAsync(
            admin => admin.InstitutionId == institutionId
                && admin.UserId == userId
                && admin.Product == product,
            cancellationToken);
    }

    public async Task<IReadOnlyList<EduPlatform.Shared.Contracts.Billing.BillingInstitution>> GetStudentInstitutionsAsync(
        Guid userId, CancellationToken cancellationToken) =>
        await _context.StudentProfiles
            .AsNoTracking()
            .Where(student => student.UserId == userId && student.InstitutionId != null && student.User.IsActive && student.Institution!.IsActive)
            .Select(student => new { InstitutionId = student.InstitutionId!.Value, student.Institution!.Name })
            .Distinct()
            .OrderBy(item => item.Name)
            .Select(item => new EduPlatform.Shared.Contracts.Billing.BillingInstitution(item.InstitutionId, item.Name))
            .ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<EduPlatform.Shared.Contracts.Billing.BillingInstitution>> GetTeachingInstitutionsAsync(
        Guid userId, CancellationToken cancellationToken) =>
        await _context.TeacherProfiles
            .AsNoTracking()
            .Where(teacher => teacher.UserId == userId && teacher.IsActive && teacher.InstitutionId != null && teacher.User.IsActive
                && teacher.Institution!.IsActive)
            .Select(teacher => new { InstitutionId = teacher.InstitutionId!.Value, teacher.Institution!.Name })
            .Distinct()
            .OrderBy(item => item.Name)
            .Select(item => new EduPlatform.Shared.Contracts.Billing.BillingInstitution(item.InstitutionId, item.Name))
            .ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<EduPlatform.Shared.Contracts.Billing.BillingInstitution>> GetAdministeredInstitutionsAsync(
        Guid userId, CancellationToken cancellationToken) =>
        await _context.InstitutionAdmins
            .AsNoTracking()
            .Where(admin => admin.UserId == userId && admin.IsActive && admin.User.IsActive && admin.Institution.IsActive)
            .Select(admin => new { admin.InstitutionId, admin.Institution.Name })
            .Distinct()
            .OrderBy(item => item.Name)
            .Select(item => new EduPlatform.Shared.Contracts.Billing.BillingInstitution(item.InstitutionId, item.Name))
            .ToListAsync(cancellationToken);

    public async Task<Guid?> GetInstitutionIdByAdminIdAsync(Guid adminUserId, PlatformProduct product, CancellationToken cancellationToken)
    {
        var admin = await _context.InstitutionAdmins
            .AsNoTracking()
            .FirstOrDefaultAsync(a =>
                a.UserId == adminUserId
                && a.Product == product
                && a.IsActive
                && a.User.IsActive
                && a.Institution.IsActive,
                cancellationToken);
        return admin?.InstitutionId;
    }

    public async Task<Guid?> GetPrimaryInstitutionIdByUserIdAsync(Guid userId, PlatformProduct product, CancellationToken cancellationToken)
    {
        var adminInstitutionId = await _context.InstitutionAdmins
            .AsNoTracking()
            .Where(a => a.UserId == userId
                && a.Product == product
                && a.IsActive
                && a.User.IsActive
                && a.Institution.IsActive)
            .OrderBy(a => a.CreatedAt)
            .ThenBy(a => a.Id)
            .Select(a => (Guid?)a.InstitutionId)
            .FirstOrDefaultAsync(cancellationToken);

        if (adminInstitutionId.HasValue)
        {
            return adminInstitutionId;
        }

        if (product != PlatformProduct.Coaching)
        {
            return null;
        }

        var teacherInstitutionId = await _context.TeacherProfiles
            .AsNoTracking()
            .Where(t => t.UserId == userId
                && t.IsActive
                && t.User.IsActive
                && t.InstitutionId.HasValue
                && t.Institution != null
                && t.Institution.IsActive)
            .OrderBy(t => t.CreatedAt)
            .ThenBy(t => t.Id)
            .Select(t => t.InstitutionId)
            .FirstOrDefaultAsync(cancellationToken);

        if (teacherInstitutionId.HasValue)
        {
            return teacherInstitutionId;
        }

        var studentInstitutionId = await _context.StudentProfiles
            .AsNoTracking()
            .Where(s => s.UserId == userId
                && s.IsActive
                && s.User.IsActive
                && s.InstitutionId.HasValue
                && s.Institution != null
                && s.Institution.IsActive)
            .OrderBy(s => s.CreatedAt)
            .ThenBy(s => s.Id)
            .Select(s => s.InstitutionId)
            .FirstOrDefaultAsync(cancellationToken);

        // V1 (audit): a parent is not an institution member, so a child's institution is never the parent's own scope
        // (the legacy StudentProfile.ParentId used to grant it).
        return studentInstitutionId;
    }

    public async Task<bool> IsUserInInstitutionAsync(Guid userId, Guid institutionId, PlatformProduct product, CancellationToken cancellationToken)
    {
        return await _context.InstitutionAdmins.AnyAsync(a =>
                   a.UserId == userId
                   && a.InstitutionId == institutionId
                   && a.Product == product
                   && a.IsActive
                   && a.User.IsActive
                   && a.Institution.IsActive,
                   cancellationToken)
            || product == PlatformProduct.Coaching && await _context.TeacherProfiles.AnyAsync(t =>
                   t.UserId == userId
                   && t.InstitutionId == institutionId
                   && t.IsActive
                   && t.User.IsActive
                   && t.Institution != null
                   && t.Institution.IsActive,
                   cancellationToken)
            || product == PlatformProduct.Coaching && await _context.StudentProfiles.AnyAsync(s =>
                   s.UserId == userId
                   && s.InstitutionId == institutionId
                   && s.IsActive
                   && s.User.IsActive
                   && s.Institution != null
                   && s.Institution.IsActive,
                   cancellationToken)
            || product == PlatformProduct.Coaching && await InstitutionParentScope.VerifiedParentUserIds(_context, institutionId)
                   .AnyAsync(parentUserId => parentUserId == userId, cancellationToken);
    }

    public async Task<PagedList<InstitutionStudentRosterItem>> GetStudentRosterAsync(
        Guid institutionId,
        int pageNumber,
        int pageSize,
        string? searchTerm,
        int? gradeLevel,
        bool? isActive,
        Guid? teacherUserId,
        CancellationToken cancellationToken)
    {
        var query = _context.StudentProfiles
            .AsNoTracking()
            .Where(student => student.InstitutionId == institutionId
                && student.Institution != null
                && student.Institution.IsActive);

        if (!string.IsNullOrWhiteSpace(searchTerm))
        {
            var pattern = $"%{searchTerm.Trim()}%";
            query = query.Where(student =>
                EF.Functions.ILike(student.FirstName, pattern)
                || EF.Functions.ILike(student.LastName, pattern)
                || EF.Functions.ILike(student.User.Email, pattern));
        }

        if (gradeLevel.HasValue)
        {
            query = query.Where(student => student.GradeLevel == gradeLevel.Value);
        }

        if (isActive.HasValue)
        {
            query = query.Where(student => student.IsActive == isActive.Value && student.User.IsActive == isActive.Value);
        }

        if (teacherUserId.HasValue)
        {
            query = query.Where(student => _context.TeacherStudentAssignments.Any(assignment =>
                assignment.StudentId == student.Id
                && assignment.InstitutionId == institutionId
                && assignment.IsActive
                && assignment.Teacher.UserId == teacherUserId.Value
                && assignment.Teacher.IsActive
                && assignment.Teacher.User.IsActive));
        }

        var totalCount = await query.CountAsync(cancellationToken);
        var students = await query
            .OrderBy(student => student.LastName)
            .ThenBy(student => student.FirstName)
            .ThenBy(student => student.Id)
            .Skip((pageNumber - 1) * pageSize)
            .Take(pageSize)
            .Select(student => new
            {
                student.UserId,
                student.FirstName,
                student.LastName,
                Email = student.User.Email,
                student.GradeLevel,
                IsActive = student.IsActive && student.User.IsActive,
                student.User.LastLoginAt,
                CreatedAt = student.CreatedAt,
                Assignment = _context.TeacherStudentAssignments
                    .Where(assignment => assignment.StudentId == student.Id
                        && assignment.InstitutionId == institutionId
                        && assignment.IsActive
                        && assignment.Teacher.IsActive
                        && assignment.Teacher.User.IsActive)
                    .OrderByDescending(assignment => assignment.StartDate)
                    .ThenByDescending(assignment => assignment.Id)
                    .Select(assignment => new
                    {
                        TeacherUserId = (Guid?)assignment.Teacher.UserId,
                        TeacherName = assignment.Teacher.FirstName + " " + assignment.Teacher.LastName
                    })
                    .FirstOrDefault()
            })
            .ToListAsync(cancellationToken);

        var items = students.Select(student => new InstitutionStudentRosterItem(
            student.UserId,
            student.FirstName,
            student.LastName,
            student.Email,
            student.GradeLevel,
            student.IsActive,
            student.LastLoginAt,
            student.CreatedAt,
            student.Assignment == null ? null : student.Assignment.TeacherUserId,
            student.Assignment == null ? null : student.Assignment.TeacherName)).ToList();

        return new PagedList<InstitutionStudentRosterItem>(items, totalCount, pageNumber, pageSize);
    }

    public Task<CoachingAdminAccessAuthorization?> AuthorizeCoachingAdminAsync(
        Guid viewerUserId,
        CancellationToken cancellationToken) => AuthorizeCoachingAdminAsync(viewerUserId, null, cancellationToken);

    public async Task<CoachingAdminAccessAuthorization?> AuthorizeCoachingAdminAsync(
        Guid viewerUserId,
        Guid? preferredInstitutionId,
        CancellationToken cancellationToken)
    {
        var viewer = await _context.Users
            .AsNoTracking()
            .Where(user => user.Id == viewerUserId && user.IsActive)
            .Select(user => new
            {
                HasCoachingAccess = user.ProductAccesses.Any(access => access.Product == PlatformProduct.Coaching && access.IsActive),
                Roles = user.Roles
                    .Where(userRole => !userRole.Role.IsDeleted && (userRole.Product == PlatformProduct.Coaching || userRole.Role.Name == "SystemAdmin"))
                    .Select(userRole => userRole.Role.Name)
                    .ToList()
            })
            .FirstOrDefaultAsync(cancellationToken);

        if (viewer is null)
        {
            return null;
        }

        if (viewer.Roles.Any(role =>
                string.Equals(role, "SystemAdmin", StringComparison.OrdinalIgnoreCase)))
        {
            return new CoachingAdminAccessAuthorization(IsGlobal: true, InstitutionId: null);
        }

        var isInstitutionAdministrator = viewer.Roles.Any(role =>
            string.Equals(role, "InstitutionAdmin", StringComparison.OrdinalIgnoreCase)
            || string.Equals(role, "InstitutionOwner", StringComparison.OrdinalIgnoreCase));
        if (!viewer.HasCoachingAccess || !isInstitutionAdministrator)
        {
            return null;
        }

        var institutions = await _context.InstitutionAdmins
            .AsNoTracking()
            .Where(admin => admin.UserId == viewerUserId
                && admin.Product == PlatformProduct.Coaching
                && admin.IsActive
                && admin.User.IsActive
                && admin.Institution.IsActive)
            .OrderBy(admin => admin.CreatedAt)
            .ThenBy(admin => admin.Id)
            .Select(admin => new CoachingAdminInstitution(admin.InstitutionId, admin.Institution.Name))
            .Take(50)
            .ToListAsync(cancellationToken);
        if (institutions.Count == 0) return null;

        // Roadmap O13: the selected branch when it is one of the admin's institutions, otherwise the earliest.
        var selected = institutions.FirstOrDefault(x => x.Id == preferredInstitutionId) ?? institutions[0];
        return new CoachingAdminAccessAuthorization(IsGlobal: false, selected.Id)
            { Institutions = institutions.DistinctBy(x => x.Id).ToArray() };
    }

    public async Task<SpeedReadingStudentSearch?> SearchSpeedReadingStudentsAsync(
        Guid viewerUserId,
        string searchTerm,
        CancellationToken cancellationToken)
    {
        var access = await AuthorizeCoachingAdminAsync(viewerUserId, cancellationToken);
        if (access is null)
        {
            return null;
        }

        var normalizedSearch = searchTerm.Trim().ToLowerInvariant();
        if (normalizedSearch.Length < 2)
        {
            return new SpeedReadingStudentSearch(Array.Empty<Guid>(), false);
        }

        var query = _context.Users
            .AsNoTracking()
            .Where(user => user.IsActive
                && user.Roles.Any(userRole =>
                    !userRole.Role.IsDeleted
                    && userRole.Role.Name == "Student")
                && ((user.FirstName + " " + user.LastName).ToLower().Contains(normalizedSearch)
                    || user.Email.ToLower().Contains(normalizedSearch)));

        if (!access.IsGlobal)
        {
            query = query.Where(user => user.StudentProfile != null
                && user.StudentProfile.IsActive
                && user.StudentProfile.InstitutionId == access.InstitutionId
                && user.StudentProfile.Institution != null
                && user.StudentProfile.Institution.IsActive);
        }

        var studentIds = await query
            .OrderBy(user => user.Id)
            .Take(501)
            .Select(user => user.Id)
            .ToListAsync(cancellationToken);
        return new SpeedReadingStudentSearch(studentIds.Take(500).ToArray(), studentIds.Count > 500);
    }

    public async Task<CoachingTeacherAuthorization?> AuthorizeCoachingTeacherTargetsAsync(
        Guid teacherUserId,
        IReadOnlyCollection<Guid> studentUserIds,
        Guid? requestedInstitutionId,
        bool isSystemAdministrator,
        CancellationToken cancellationToken)
    {
        var teacher = await _context.TeacherProfiles
            .AsNoTracking()
            .Include(profile => profile.User)
                .ThenInclude(user => user.Roles)
                    .ThenInclude(userRole => userRole.Role)
            .Include(profile => profile.Institution)
            .FirstOrDefaultAsync(profile =>
                profile.UserId == teacherUserId
                && profile.IsActive
                && profile.User.IsActive
                && profile.User.Roles.Any(userRole =>
                    userRole.Role.Name == "Teacher" && !userRole.Role.IsDeleted)
                && (!profile.InstitutionId.HasValue
                    || (profile.Institution != null && profile.Institution.IsActive)),
                cancellationToken);

        if (teacher == null)
        {
            return null;
        }

        if (!isSystemAdministrator
            && requestedInstitutionId.HasValue
            && teacher!.InstitutionId != requestedInstitutionId)
        {
            return null;
        }

        var institutionId = requestedInstitutionId ?? teacher!.InstitutionId;

        if (isSystemAdministrator && requestedInstitutionId.HasValue)
        {
            var activeInstitution = await _context.Institutions
                .AsNoTracking()
                .AnyAsync(institution =>
                    institution.Id == requestedInstitutionId.Value && institution.IsActive,
                    cancellationToken);

            if (!activeInstitution)
            {
                return null;
            }
        }

        var distinctStudentUserIds = studentUserIds.Distinct().ToArray();
        if (distinctStudentUserIds.Length == 0)
        {
            return new CoachingTeacherAuthorization(institutionId);
        }

        var students = await _context.StudentProfiles
            .AsNoTracking()
            .Include(profile => profile.User)
            .Include(profile => profile.Institution)
            .Where(profile =>
                Enumerable.Contains(distinctStudentUserIds, profile.UserId)
                && profile.IsActive
                && profile.User.IsActive
                && profile.InstitutionId == institutionId
                && (!profile.InstitutionId.HasValue
                    || (profile.Institution != null && profile.Institution.IsActive)))
            .Select(profile => new { profile.UserId, profile.Id })
            .ToListAsync(cancellationToken);

        if (students.Count != distinctStudentUserIds.Length)
        {
            return null;
        }

        if (!isSystemAdministrator)
        {
            var studentProfileIds = students.Select(student => student.Id).ToArray();
            var assignedStudentProfileIds = await _context.TeacherStudentAssignments
                .AsNoTracking()
                .Where(assignment =>
                    assignment.TeacherId == teacher!.Id
                    && assignment.IsActive
                    && Enumerable.Contains(studentProfileIds, assignment.StudentId)
                    && assignment.InstitutionId == institutionId)
                .Select(assignment => assignment.StudentId)
                .Distinct()
                .ToListAsync(cancellationToken);

            if (assignedStudentProfileIds.Count != studentProfileIds.Length)
            {
                return null;
            }
        }

        return new CoachingTeacherAuthorization(institutionId);
    }

    public Task<bool> IsActiveCoachingInstitutionStudentAsync(Guid institutionId, Guid studentUserId, CancellationToken cancellationToken) =>
        _context.StudentProfiles.AsNoTracking().AnyAsync(profile =>
            profile.UserId == studentUserId && profile.InstitutionId == institutionId
            && profile.IsActive && profile.User.IsActive && profile.Institution != null && profile.Institution.IsActive
            && profile.User.Roles.Any(userRole => userRole.Role.Name == "Student" && !userRole.Role.IsDeleted), cancellationToken);

    public async Task<CoachingStudentReadAuthorization?> AuthorizeCoachingStudentReadAsync(
        Guid viewerUserId,
        IReadOnlyCollection<Guid> studentUserIds,
        Guid? targetTeacherUserId,
        CancellationToken cancellationToken)
    {
        var distinctStudentUserIds = studentUserIds.Distinct().ToArray();
        if (distinctStudentUserIds.Length == 0)
        {
            return new CoachingStudentReadAuthorization(Array.Empty<Guid>());
        }

        var viewer = await _context.Users
            .AsNoTracking()
            .Where(user => user.Id == viewerUserId && user.IsActive)
            .Select(user => new
            {
                user.Id,
                Roles = user.Roles
                    .Where(userRole => !userRole.Role.IsDeleted)
                    .Select(userRole => userRole.Role.Name)
                    .ToList()
            })
            .FirstOrDefaultAsync(cancellationToken);

        if (viewer is null)
        {
            return null;
        }

        var isSystemAdministrator = viewer.Roles.Any(role =>
            string.Equals(role, "SystemAdmin", StringComparison.OrdinalIgnoreCase));
        var isParent = viewer.Roles.Any(role =>
            string.Equals(role, "Parent", StringComparison.OrdinalIgnoreCase));
        var isInstitutionAdministrator = viewer.Roles.Any(role =>
            string.Equals(role, "InstitutionAdmin", StringComparison.OrdinalIgnoreCase)
            || string.Equals(role, "InstitutionOwner", StringComparison.OrdinalIgnoreCase));
        var isTeacher = viewer.Roles.Any(role =>
            string.Equals(role, "Teacher", StringComparison.OrdinalIgnoreCase));
        var isStudent = viewer.Roles.Any(role =>
            string.Equals(role, "Student", StringComparison.OrdinalIgnoreCase));

        if (!isSystemAdministrator
            && !isParent
            && !isInstitutionAdministrator
            && !isTeacher
            && !isStudent)
        {
            return null;
        }

        var verifiedParentStudentUserIds = isParent
            ? await _context.ParentStudentRelationships
                .AsNoTracking()
                .Where(relationship => relationship.ParentUserId == viewerUserId
                    && relationship.Status == ParentStudentRelationshipStatus.Verified
                    && (relationship.Relationship == ParentRelationship.Mother
                        || relationship.Relationship == ParentRelationship.Father
                        || relationship.Relationship == ParentRelationship.Guardian)
                    && relationship.ParentUser.IsActive
                    && relationship.StudentUser.IsActive)
                .Select(relationship => relationship.StudentUserId)
                .ToListAsync(cancellationToken)
            : new List<Guid>();

        var institutionAdminIds = isInstitutionAdministrator
            ? await _context.InstitutionAdmins
                .AsNoTracking()
                .Where(admin => admin.UserId == viewerUserId
                    && admin.IsActive
                    && admin.Institution.IsActive)
                .Select(admin => admin.InstitutionId)
                .ToListAsync(cancellationToken)
            : new List<Guid>();

        var teacherProfiles = isTeacher
            ? await _context.TeacherProfiles
                .AsNoTracking()
                .Where(profile => profile.UserId == viewerUserId
                    && profile.IsActive
                    && profile.User.IsActive
                    && (!profile.InstitutionId.HasValue
                        || (profile.Institution != null && profile.Institution.IsActive)))
                .Select(profile => new TeacherReadProfile(
                    profile.Id,
                    profile.InstitutionId,
                    profile.CanViewAllInstitutionStudents))
                .ToListAsync(cancellationToken)
            : new List<TeacherReadProfile>();

        if (targetTeacherUserId.HasValue
            && targetTeacherUserId.Value != viewerUserId
            && !isSystemAdministrator
            && !isInstitutionAdministrator)
        {
            return null;
        }

        TeacherReadProfile? targetTeacherProfile = null;
        if (targetTeacherUserId.HasValue)
        {
            targetTeacherProfile = await _context.TeacherProfiles
                .AsNoTracking()
                .Where(profile => profile.UserId == targetTeacherUserId.Value
                    && profile.IsActive
                    && profile.User.IsActive
                    && profile.User.Roles.Any(userRole =>
                        !userRole.Role.IsDeleted
                        && userRole.Role.Name == "Teacher")
                    && (!profile.InstitutionId.HasValue
                        || (profile.Institution != null && profile.Institution.IsActive)))
                .Select(profile => new TeacherReadProfile(
                    profile.Id,
                    profile.InstitutionId,
                    profile.CanViewAllInstitutionStudents))
                .FirstOrDefaultAsync(cancellationToken);

            if (targetTeacherProfile is null)
            {
                return null;
            }

            if (!isSystemAdministrator
                && isInstitutionAdministrator
                && (!targetTeacherProfile.InstitutionId.HasValue
                    || !Enumerable.Contains(institutionAdminIds, targetTeacherProfile.InstitutionId.Value)))
            {
                return null;
            }
        }

        var authorizationTeacherProfiles = targetTeacherProfile is null
            ? teacherProfiles
            : new List<TeacherReadProfile> { targetTeacherProfile };

        var studentProfiles = await _context.StudentProfiles
            .AsNoTracking()
            .Where(profile => Enumerable.Contains(distinctStudentUserIds, profile.UserId)
                && profile.IsActive
                && profile.User.IsActive
                && (!profile.InstitutionId.HasValue
                    || (profile.Institution != null && profile.Institution.IsActive)))
            .Select(profile => new StudentReadProfile(
                profile.Id,
                profile.UserId,
                profile.InstitutionId,
                profile.ShareProgressWithTeachers))
            .ToListAsync(cancellationToken);

        var teacherProfileIds = authorizationTeacherProfiles
            .Select(profile => (Guid)profile.Id)
            .ToArray();
        var studentProfileIds = studentProfiles
            .Select(profile => profile.Id)
            .ToArray();
        var teacherAssignments = teacherProfileIds.Length == 0 || studentProfileIds.Length == 0
            ? new List<TeacherStudentReadAssignment>()
            : await _context.TeacherStudentAssignments
                .AsNoTracking()
                .Where(assignment => assignment.IsActive
                    && Enumerable.Contains(teacherProfileIds, assignment.TeacherId)
                    && Enumerable.Contains(studentProfileIds, assignment.StudentId))
                .Select(assignment => new TeacherStudentReadAssignment(
                    assignment.TeacherId,
                    assignment.StudentId,
                    assignment.InstitutionId))
                .ToListAsync(cancellationToken);

        var allowedStudentUserIds = studentProfiles
            .Where(profile =>
                isSystemAdministrator
                || (isStudent && profile.UserId == viewerUserId)
                || Enumerable.Contains(verifiedParentStudentUserIds, profile.UserId)
                || (profile.ShareProgressWithTeachers && (
                    (!targetTeacherUserId.HasValue
                        && Enumerable.Contains(institutionAdminIds, profile.InstitutionId ?? Guid.Empty)
                        && profile.InstitutionId.HasValue)
                    || authorizationTeacherProfiles.Any(teacher =>
                        teacher.CanViewAllInstitutionStudents
                            && teacher.InstitutionId == profile.InstitutionId
                            && profile.InstitutionId.HasValue)
                    || teacherAssignments.Any(assignment =>
                        assignment.StudentId == profile.Id
                        && authorizationTeacherProfiles.Any(teacher =>
                            teacher.Id == assignment.TeacherId
                            && teacher.InstitutionId == profile.InstitutionId)
                        && assignment.InstitutionId == profile.InstitutionId))))
            .Select(profile => profile.UserId)
            .Distinct()
            .ToArray();

        return new CoachingStudentReadAuthorization(allowedStudentUserIds);
    }

    public async Task<IReadOnlyCollection<Guid>?> GetCoachingReportStudentUserIdsAsync(
        Guid viewerUserId,
        Guid institutionId,
        int? gradeLevel,
        CancellationToken cancellationToken)
    {
        var viewer = await _context.Users
            .AsNoTracking()
            .Where(user => user.Id == viewerUserId && user.IsActive)
            .Select(user => new
            {
                user.Id,
                Roles = user.Roles
                    .Where(userRole => !userRole.Role.IsDeleted)
                    .Select(userRole => userRole.Role.Name)
                    .ToList()
            })
            .FirstOrDefaultAsync(cancellationToken);

        if (viewer is null)
        {
            return null;
        }

        var isSystemAdministrator = viewer.Roles.Any(role =>
            string.Equals(role, "SystemAdmin", StringComparison.OrdinalIgnoreCase));
        var hasInstitutionAdminScope = await _context.InstitutionAdmins
            .AsNoTracking()
            .AnyAsync(admin => admin.UserId == viewerUserId
                && admin.InstitutionId == institutionId
                && admin.IsActive
                && admin.User.IsActive
                && admin.Institution.IsActive,
                cancellationToken);

        if (!isSystemAdministrator && !hasInstitutionAdminScope)
        {
            return null;
        }

        var query = _context.StudentProfiles
            .AsNoTracking()
            .Where(profile => profile.UserId != Guid.Empty
                && profile.InstitutionId == institutionId
                && profile.IsActive
                && profile.User.IsActive
                && profile.Institution != null
                && profile.Institution.IsActive
                && profile.User.Roles.Any(userRole =>
                    !userRole.Role.IsDeleted
                    && userRole.Role.Name == "Student"));

        if (gradeLevel.HasValue)
        {
            query = query.Where(profile => profile.GradeLevel == gradeLevel.Value);
        }

        if (!isSystemAdministrator)
        {
            query = query.Where(profile => profile.ShareProgressWithTeachers);
        }

        return await query
            .OrderBy(profile => profile.UserId)
            .Select(profile => profile.UserId)
            .ToListAsync(cancellationToken);
    }

    public async Task<CoachingReportStudentPage?> GetCoachingReportStudentPageAsync(
        Guid viewerUserId,
        Guid institutionId,
        int? gradeLevel,
        int pageNumber,
        int pageSize,
          CancellationToken cancellationToken,
          string? search = null,
          Guid? teacherUserId = null)
    {
        if (pageNumber is < 1 or > 1000 || pageSize is < 1 or > 100)
        {
            return null;
        }

        var viewer = await _context.Users
            .AsNoTracking()
            .Where(user => user.Id == viewerUserId && user.IsActive)
            .Select(user => new
            {
                user.Id,
                Roles = user.Roles
                    .Where(userRole => !userRole.Role.IsDeleted)
                    .Select(userRole => userRole.Role.Name)
                    .ToList()
            })
            .FirstOrDefaultAsync(cancellationToken);

        if (viewer is null)
        {
            return null;
        }

        var isSystemAdministrator = viewer.Roles.Any(role =>
            string.Equals(role, "SystemAdmin", StringComparison.OrdinalIgnoreCase));
        var hasInstitutionAdminScope = await _context.InstitutionAdmins
            .AsNoTracking()
            .AnyAsync(admin => admin.UserId == viewerUserId
                && admin.InstitutionId == institutionId
                && admin.IsActive
                && admin.User.IsActive
                && admin.Institution.IsActive,
                cancellationToken);

        if (!isSystemAdministrator && !hasInstitutionAdminScope)
        {
            return null;
        }

        var query = _context.StudentProfiles
            .AsNoTracking()
            .Where(profile => profile.UserId != Guid.Empty
                && profile.InstitutionId == institutionId
                && profile.IsActive
                && profile.User.IsActive
                && profile.Institution != null
                && profile.Institution.IsActive
                && profile.User.Roles.Any(userRole =>
                    !userRole.Role.IsDeleted
                    && userRole.Role.Name == "Student"));

        if (gradeLevel.HasValue)
        {
            query = query.Where(profile => profile.GradeLevel == gradeLevel.Value);
        }

          if (!isSystemAdministrator)
          {
              query = query.Where(profile => profile.ShareProgressWithTeachers);
          }

          if (!string.IsNullOrWhiteSpace(search))
          {
              var term = search.Trim().ToLowerInvariant();
              query = Guid.TryParse(term, out var searchedUserId)
                  ? query.Where(profile => profile.UserId == searchedUserId)
                  : query.Where(profile =>
                      (profile.FirstName + " " + profile.LastName).ToLower().Contains(term)
                      || profile.User.Email.ToLower().Contains(term));
          }

          if (teacherUserId.HasValue)
          {
              query = query.Where(profile => _context.TeacherStudentAssignments.Any(assignment =>
                  assignment.StudentId == profile.Id
                  && assignment.InstitutionId == institutionId
                  && assignment.IsActive
                  && assignment.Teacher.IsActive
                  && assignment.Teacher.User.IsActive
                  && assignment.Teacher.UserId == teacherUserId.Value));
          }

        var totalCount = await query.CountAsync(cancellationToken);
        var students = await query
            .OrderBy(profile => profile.UserId)
            .Skip((pageNumber - 1) * pageSize)
            .Take(pageSize)
            .Select(profile => new
            {
                profile.UserId,
                profile.FirstName,
                profile.LastName,
                profile.User.Email,
                profile.GradeLevel,
                Teacher = _context.TeacherStudentAssignments
                    .Where(assignment => assignment.StudentId == profile.Id
                        && assignment.InstitutionId == institutionId
                        && assignment.IsActive
                        && assignment.Teacher.IsActive
                        && assignment.Teacher.User.IsActive)
                    .OrderByDescending(assignment => assignment.StartDate)
                    .ThenByDescending(assignment => assignment.Id)
                    .Select(assignment => new
                    {
                        assignment.Teacher.UserId,
                        Name = assignment.Teacher.FirstName + " " + assignment.Teacher.LastName
                    })
                    .FirstOrDefault()
            })
            .ToListAsync(cancellationToken);

        return new CoachingReportStudentPage(
            students.Select(student => student.UserId).ToArray(),
            totalCount,
              students.Select(student => new CoachingReportStudentItem(
                student.UserId,
                student.FirstName,
                student.LastName,
                student.Email,
                student.GradeLevel,
                student.Teacher == null ? null : student.Teacher.Name,
                  student.Teacher == null ? null : student.Teacher.UserId)).ToArray());
      }

      public async Task<CoachingReportTeacherPage?> GetCoachingReportTeacherPageAsync(
          Guid viewerUserId,
          Guid institutionId,
          int pageNumber,
          int pageSize,
          string? search,
          CancellationToken cancellationToken)
      {
          if (pageNumber is < 1 or > 1000 || pageSize is < 1 or > 100)
          {
              return null;
          }

          var viewer = await _context.Users.AsNoTracking()
              .Where(user => user.Id == viewerUserId && user.IsActive)
              .Select(user => new
              {
                  Roles = user.Roles.Where(role => !role.Role.IsDeleted)
                      .Select(role => role.Role.Name).ToList()
              })
              .FirstOrDefaultAsync(cancellationToken);
          if (viewer is null)
          {
              return null;
          }

          var isSystemAdmin = viewer.Roles.Any(role =>
              string.Equals(role, "SystemAdmin", StringComparison.OrdinalIgnoreCase));
          if (!isSystemAdmin && !await _context.InstitutionAdmins.AsNoTracking()
                  .AnyAsync(admin => admin.UserId == viewerUserId
                      && admin.InstitutionId == institutionId
                      && admin.IsActive && admin.Institution.IsActive,
                      cancellationToken))
          {
              return null;
          }

          var query = _context.TeacherProfiles.AsNoTracking()
              .Where(profile => profile.InstitutionId == institutionId
                  && profile.IsActive && profile.User.IsActive
                  && profile.Institution != null && profile.Institution.IsActive
                  && profile.User.Roles.Any(role => !role.Role.IsDeleted && role.Role.Name == "Teacher"));
          if (!string.IsNullOrWhiteSpace(search))
          {
              var term = search.Trim().ToLowerInvariant();
              query = Guid.TryParse(term, out var searchedUserId)
                  ? query.Where(profile => profile.UserId == searchedUserId)
                  : query.Where(profile =>
                      (profile.FirstName + " " + profile.LastName).ToLower().Contains(term)
                      || profile.User.Email.ToLower().Contains(term));
          }

          var count = await query.CountAsync(cancellationToken);
          var teachers = await query.OrderBy(profile => profile.UserId)
              .Skip((pageNumber - 1) * pageSize).Take(pageSize)
              .Select(profile => new CoachingReportTeacherItem(
                  profile.UserId, profile.FirstName, profile.LastName, profile.User.Email))
              .ToArrayAsync(cancellationToken);
          return new CoachingReportTeacherPage(teachers, count);
      }
}

public class UnitOfWork : IUnitOfWork
{
    private readonly IdentityDbContext _context;

    public UnitOfWork(IdentityDbContext context)
    {
        _context = context;
    }

    public async Task<int> SaveChangesAsync(CancellationToken cancellationToken)
    {
        try
        {
            return await _context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException exception)
        {
            throw new IdentityConcurrencyConflictException(
                "The record was changed by another request.",
                exception);
        }
    }

    public void ClearTracking() => _context.ChangeTracker.Clear();
}

public class TeacherRepository : ITeacherRepository
{
    public Task<TeacherProfile?> GetExistingForRegistrationAsync(Guid userId, CancellationToken cancellationToken) =>
        _context.TeacherProfiles.IgnoreQueryFilters().SingleOrDefaultAsync(profile => profile.UserId == userId, cancellationToken);
    private readonly IdentityDbContext _context;
    public TeacherRepository(IdentityDbContext context) => _context = context;

    public async Task AddAsync(TeacherProfile teacher, CancellationToken cancellationToken)
    {
        await _context.TeacherProfiles.AddAsync(teacher, cancellationToken);
    }
    
    public Task<TeacherProfile?> GetByUserIdAsync(Guid userId, CancellationToken cancellationToken)
    {
        return GetByUserIdAsync(userId, null, cancellationToken);
    }

    public async Task<SpeedReadingTeacherStudentScopeResponse?> GetSpeedReadingTeacherStudentScopeAsync(
        Guid viewerUserId,
        Guid? targetTeacherUserId,
        CancellationToken cancellationToken)
    {
        var viewer = await _context.Users
            .AsNoTracking()
            .Where(user => user.Id == viewerUserId && user.IsActive)
            .Select(user => new
            {
                Roles = user.Roles
                    .Where(userRole => !userRole.Role.IsDeleted)
                    .Select(userRole => userRole.Role.Name)
                    .ToList()
            })
            .FirstOrDefaultAsync(cancellationToken);

        if (viewer is null)
        {
            return null;
        }

        var isSystemAdministrator = viewer.Roles.Any(role =>
            string.Equals(role, "SystemAdmin", StringComparison.OrdinalIgnoreCase));
        var isInstitutionAdministrator = viewer.Roles.Any(role =>
            string.Equals(role, "InstitutionAdmin", StringComparison.OrdinalIgnoreCase)
            || string.Equals(role, "InstitutionOwner", StringComparison.OrdinalIgnoreCase));

        if (TeacherStudentScopeRules.ShouldUseInstitutionScope(viewer.Roles, targetTeacherUserId))
        {
            var institutionScopeIds = await _context.InstitutionAdmins
                .AsNoTracking()
                .Where(admin => admin.UserId == viewerUserId
                    && admin.IsActive
                    && admin.User.IsActive
                    && admin.Institution.IsActive)
                .Select(admin => admin.InstitutionId)
                .Distinct()
                .ToListAsync(cancellationToken);

            if (institutionScopeIds.Count == 0)
            {
                return null;
            }

            var institutionStudents = await _context.StudentProfiles
                .AsNoTracking()
                .Where(student => student.IsActive
                    && student.User.IsActive
                    && student.InstitutionId.HasValue
                    && Enumerable.Contains(institutionScopeIds, student.InstitutionId.Value)
                    && student.User.Roles.Any(userRole =>
                        !userRole.Role.IsDeleted
                        && userRole.Role.Name == "Student")
                    && (student.Institution == null || student.Institution.IsActive))
                .Select(student => new
                {
                    student.UserId,
                    student.ShareProgressWithTeachers
                })
                .Distinct()
                .ToListAsync(cancellationToken);

            var visibleStudentUserIds = institutionStudents
                .Where(student => student.ShareProgressWithTeachers)
                .Select(student => student.UserId)
                .Distinct()
                .ToList();
            var institutionRestrictedStudentUserIds = institutionStudents
                .Where(student => !student.ShareProgressWithTeachers)
                .Select(student => student.UserId)
                .Distinct()
                .ToList();

            return new SpeedReadingTeacherStudentScopeResponse(
                institutionScopeIds,
                visibleStudentUserIds,
                visibleStudentUserIds.Count,
                institutionRestrictedStudentUserIds);
        }

        var teacherUserId = targetTeacherUserId ?? viewerUserId;
        var teacher = await _context.TeacherProfiles
            .AsNoTracking()
            .Where(profile => profile.UserId == teacherUserId
                && profile.IsActive
                && profile.User.IsActive
                && profile.User.Roles.Any(userRole =>
                    !userRole.Role.IsDeleted
                    && userRole.Role.Name == "Teacher")
                && (!profile.InstitutionId.HasValue
                    || (profile.Institution != null && profile.Institution.IsActive)))
            .Select(profile => new
            {
                profile.Id,
                profile.InstitutionId,
                profile.CanViewAllInstitutionStudents
            })
            .FirstOrDefaultAsync(cancellationToken);

        if (teacher is null)
        {
            return null;
        }

        if (targetTeacherUserId.HasValue && targetTeacherUserId.Value != viewerUserId)
        {
            if (!isSystemAdministrator && !isInstitutionAdministrator)
            {
                return null;
            }

            if (!isSystemAdministrator)
            {
                var hasInstitutionScope = teacher.InstitutionId.HasValue
                    && await _context.InstitutionAdmins
                        .AsNoTracking()
                        .AnyAsync(admin => admin.UserId == viewerUserId
                            && admin.InstitutionId == teacher.InstitutionId.Value
                            && admin.IsActive
                            && admin.User.IsActive
                            && admin.Institution.IsActive,
                            cancellationToken);
                if (!hasInstitutionScope)
                {
                    return null;
                }
            }
        }

        var institutionIds = teacher.CanViewAllInstitutionStudents && teacher.InstitutionId.HasValue
            ? new[] { teacher.InstitutionId.Value }
            : Array.Empty<Guid>();
        var teacherIds = new[] { teacher.Id };
        var assignedStudents = await (
            from assignment in _context.TeacherStudentAssignments.AsNoTracking()
            join student in _context.StudentProfiles.AsNoTracking()
                on assignment.StudentId equals student.Id
            where assignment.IsActive
                && Enumerable.Contains(teacherIds, assignment.TeacherId)
                && student.IsActive
                && student.User.IsActive
                && (!teacher.InstitutionId.HasValue
                    || assignment.InstitutionId == teacher.InstitutionId)
                && student.InstitutionId == assignment.InstitutionId
                && (!student.InstitutionId.HasValue
                    || (student.Institution != null && student.Institution.IsActive))
                && (!assignment.InstitutionId.HasValue
                    || (assignment.Institution != null && assignment.Institution.IsActive))
                && student.User.Roles.Any(userRole =>
                    !userRole.Role.IsDeleted
                    && userRole.Role.Name == "Student")
            select new
            {
                student.UserId,
                student.ShareProgressWithTeachers
            })
            .Distinct()
            .ToListAsync(cancellationToken);

        var assignedStudentUserIds = assignedStudents
            .Where(student => student.ShareProgressWithTeachers)
            .Select(student => student.UserId)
            .Distinct()
            .ToList();
        var restrictedStudentUserIds = assignedStudents
            .Where(student => !student.ShareProgressWithTeachers)
            .Select(student => student.UserId)
            .Distinct()
            .ToList();

        if (institutionIds.Length > 0)
        {
            var restrictedInstitutionStudentUserIds = await _context.StudentProfiles
                .AsNoTracking()
                .Where(student => student.IsActive
                    && student.User.IsActive
                    && student.InstitutionId.HasValue
                    && Enumerable.Contains(institutionIds, student.InstitutionId.Value)
                    && !student.ShareProgressWithTeachers
                    && (student.Institution == null || student.Institution.IsActive)
                    && student.User.Roles.Any(userRole =>
                        !userRole.Role.IsDeleted
                        && userRole.Role.Name == "Student"))
                .Select(student => student.UserId)
                .Distinct()
                .ToListAsync(cancellationToken);

            restrictedStudentUserIds = restrictedStudentUserIds
                .Concat(restrictedInstitutionStudentUserIds)
                .Distinct()
                .ToList();
        }

        var studentQuery = _context.StudentProfiles
            .AsNoTracking()
            .Where(student => student.IsActive
                && student.User.IsActive
                && student.User.Roles.Any(userRole =>
                    !userRole.Role.IsDeleted
                    && userRole.Role.Name == "Student")
                && (!student.InstitutionId.HasValue
                    || (student.Institution != null && student.Institution.IsActive))
                && ((student.InstitutionId.HasValue
                        && Enumerable.Contains(institutionIds, student.InstitutionId.Value))
                    || Enumerable.Contains(assignedStudentUserIds, student.UserId))
                && student.ShareProgressWithTeachers);
        var totalStudents = await studentQuery.CountAsync(cancellationToken);

        return new SpeedReadingTeacherStudentScopeResponse(
            institutionIds,
            assignedStudentUserIds,
            totalStudents,
            restrictedStudentUserIds);
    }

    public async Task<TeacherProfile?> GetByUserIdAsync(Guid userId, Guid? institutionId, CancellationToken cancellationToken)
    {
        IQueryable<TeacherProfile> query = _context.TeacherProfiles
            .Include(t => t.Institution)
            .Where(t => t.UserId == userId
                && t.IsActive
                && t.User.IsActive
                && (!t.InstitutionId.HasValue
                    || (t.Institution != null && t.Institution.IsActive)));

        if (institutionId.HasValue)
        {
            query = query.Where(t => t.InstitutionId == institutionId.Value);
        }

        return await query.FirstOrDefaultAsync(cancellationToken);
    }

    public async Task<TeacherProfile?> GetByIdAsync(Guid id, CancellationToken cancellationToken)
    {
        return await _context.TeacherProfiles
            .Include(t => t.Institution)
            .FirstOrDefaultAsync(t => t.Id == id
                && t.IsActive
                && t.User.IsActive
                && (!t.InstitutionId.HasValue
                    || (t.Institution != null && t.Institution.IsActive)),
                cancellationToken);
    }

    public async Task<PagedList<TeacherStudentDto>> GetStudentsByTeacherUserIdAsync(
        Guid teacherUserId,
        int pageNumber,
        int pageSize,
        string? searchTerm,
        int? gradeLevel,
        bool? isActive,
        IReadOnlyCollection<Guid>? studentUserIds,
        CancellationToken cancellationToken)
    {
        var query =
            from assignment in _context.TeacherStudentAssignments.AsNoTracking()
            join teacher in _context.TeacherProfiles.AsNoTracking()
                on assignment.TeacherId equals teacher.Id
            join student in _context.StudentProfiles.AsNoTracking()
                on assignment.StudentId equals student.Id
            where assignment.IsActive
                && teacher.UserId == teacherUserId
                && teacher.IsActive
                && teacher.User.IsActive
                && assignment.InstitutionId == teacher.InstitutionId
                && (!teacher.InstitutionId.HasValue
                    || (teacher.Institution != null && teacher.Institution.IsActive))
                && student.IsActive
                && student.User.IsActive
                && student.InstitutionId == assignment.InstitutionId
                && (!student.InstitutionId.HasValue
                    || (student.Institution != null && student.Institution.IsActive))
                && (!gradeLevel.HasValue || student.GradeLevel == gradeLevel.Value)
                && (!isActive.HasValue
                    || (student.IsActive == isActive.Value && student.User.IsActive == isActive.Value))
                && (studentUserIds == null || studentUserIds.Contains(student.UserId))
            select new
            {
                student.UserId,
                student.FirstName,
                student.LastName,
                Email = student.User.Email,
                student.GradeLevel,
                student.InstitutionId,
                InstitutionName = student.Institution != null ? student.Institution.Name : null,
                student.AvatarUrl,
                IsActive = student.IsActive && student.User.IsActive,
                student.User.LastLoginAt,
                assignment.Subject,
                assignment.StartDate
            };

        if (!string.IsNullOrWhiteSpace(searchTerm))
        {
            var term = searchTerm.Trim();
            query = query.Where(student =>
                EF.Functions.ILike(student.FirstName, $"%{term}%")
                || EF.Functions.ILike(student.LastName, $"%{term}%")
                || EF.Functions.ILike(student.Email, $"%{term}%"));
        }

        var grouped = query
            .GroupBy(student => new
            {
                student.UserId,
                student.FirstName,
                student.LastName,
                student.Email,
                student.GradeLevel,
                student.InstitutionId,
                student.InstitutionName,
                student.AvatarUrl,
                student.IsActive,
                student.LastLoginAt
            });

        var totalCount = await grouped.CountAsync(cancellationToken);
        var rows = await grouped
            .OrderBy(group => group.Key.LastName)
            .ThenBy(group => group.Key.FirstName)
            .ThenBy(group => group.Key.UserId)
            .Skip((pageNumber - 1) * pageSize)
            .Take(pageSize)
            .Select(group => new
            {
                group.Key.UserId,
                group.Key.FirstName,
                group.Key.LastName,
                group.Key.Email,
                group.Key.GradeLevel,
                group.Key.InstitutionId,
                group.Key.InstitutionName,
                group.Key.AvatarUrl,
                group.Key.IsActive,
                group.Key.LastLoginAt,
                Subject = group
                    .Where(student => student.Subject != null)
                    .OrderBy(student => student.Subject)
                    .Select(student => student.Subject)
                    .FirstOrDefault(),
                AssignmentStartDate = group.Min(student => student.StartDate)
            })
            .ToListAsync(cancellationToken);

        var items = rows
            .Select(student => new TeacherStudentDto(
                student.UserId,
                student.FirstName,
                student.LastName,
                $"{student.FirstName} {student.LastName}".Trim(),
                student.GradeLevel,
                student.InstitutionId,
                student.InstitutionName,
                student.AvatarUrl,
                student.Subject,
                student.AssignmentStartDate,
                student.Email,
                student.IsActive,
                student.LastLoginAt))
            .ToList();

        return new PagedList<TeacherStudentDto>(items, totalCount, pageNumber, pageSize);
    }
    
    public async Task AddStudentAssignmentAsync(TeacherStudentAssignment assignment, CancellationToken cancellationToken)
    {
        await _context.TeacherStudentAssignments.AddAsync(assignment, cancellationToken);
    }

    public async Task<TeacherStudentAssignment?> GetAssignmentAsync(Guid teacherId, Guid studentId, CancellationToken cancellationToken)
    {
        return await _context.TeacherStudentAssignments
            .FirstOrDefaultAsync(a => a.TeacherId == teacherId && a.StudentId == studentId && a.IsActive, cancellationToken);
    }

    public async Task<IReadOnlyList<TeacherStudentAssignment>> GetActiveAssignmentsForStudentAsync(
        Guid studentId,
        Guid institutionId,
        CancellationToken cancellationToken)
    {
        return await _context.TeacherStudentAssignments
            .Where(assignment => assignment.StudentId == studentId
                && assignment.InstitutionId == institutionId
                && assignment.IsActive)
            .ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<TeacherStudentAssignment>> GetActiveAssignmentsForTeacherAsync(
        Guid teacherId,
        Guid institutionId,
        CancellationToken cancellationToken)
    {
        return await _context.TeacherStudentAssignments
            .Where(assignment => assignment.TeacherId == teacherId
                && assignment.InstitutionId == institutionId
                && assignment.IsActive)
            .ToListAsync(cancellationToken);
    }

}

public class StudentRepository : IStudentRepository
{
    private readonly IdentityDbContext _context;
    public StudentRepository(IdentityDbContext context) => _context = context;

    public Task<StudentProfile?> GetExistingForRegistrationAsync(Guid userId, CancellationToken cancellationToken) =>
        _context.StudentProfiles.IgnoreQueryFilters().SingleOrDefaultAsync(profile => profile.UserId == userId, cancellationToken);

    public async Task AddAsync(StudentProfile student, CancellationToken cancellationToken)
    {
        await _context.StudentProfiles.AddAsync(student, cancellationToken);
    }
    
    public Task<StudentProfile?> GetByUserIdAsync(Guid userId, CancellationToken cancellationToken)
    {
        return GetByUserIdAsync(userId, null, cancellationToken);
    }

    public async Task<StudentProfile?> GetByUserIdAsync(Guid userId, Guid? institutionId, CancellationToken cancellationToken)
    {
        IQueryable<StudentProfile> query = _context.StudentProfiles
            .Include(s => s.Institution)
            .Where(s => s.UserId == userId
                && s.IsActive
                && s.User.IsActive
                && (!s.InstitutionId.HasValue
                    || (s.Institution != null && s.Institution.IsActive)));

        if (institutionId.HasValue)
        {
            query = query.Where(s => s.InstitutionId == institutionId.Value);
        }

        return await query.FirstOrDefaultAsync(cancellationToken);
    }

    public async Task<StudentProfile?> GetByIdAsync(Guid id, CancellationToken cancellationToken)
    {
        return await _context.StudentProfiles
            .Include(s => s.Institution)
            .FirstOrDefaultAsync(s => s.Id == id
                && s.IsActive
                && s.User.IsActive
                && (!s.InstitutionId.HasValue
                    || (s.Institution != null && s.Institution.IsActive)),
                cancellationToken);
    }
}

public class ParentRepository : IParentRepository
{
    private readonly IdentityDbContext _context;
    public ParentRepository(IdentityDbContext context) => _context = context;

    public async Task AddAsync(ParentProfile parent, CancellationToken cancellationToken)
    {
        await _context.ParentProfiles.AddAsync(parent, cancellationToken);
    }

    public async Task<ParentProfile?> GetByUserIdAsync(Guid userId, CancellationToken cancellationToken)
    {
        return await _context.ParentProfiles
            .FirstOrDefaultAsync(p => p.UserId == userId, cancellationToken);
    }

    public async Task<ParentProfile?> GetByIdAsync(Guid id, CancellationToken cancellationToken)
    {
        return await _context.ParentProfiles
            .FirstOrDefaultAsync(p => p.Id == id, cancellationToken);
    }
}


public class InvitationRepository : IInvitationRepository
{
    private readonly IdentityDbContext _context;
    public InvitationRepository(IdentityDbContext context) => _context = context;

    public async Task AddAsync(Invitation invitation, CancellationToken cancellationToken)
    {
        await _context.Invitations.AddAsync(invitation, cancellationToken);
    }

    public async Task<Invitation?> GetByIdAsync(Guid id, CancellationToken cancellationToken)
    {
        return await _context.Invitations
            .FirstOrDefaultAsync(i => i.Id == id, cancellationToken);
    }

    public async Task<List<Invitation>> GetPendingByEmailAsync(string email, CancellationToken cancellationToken)
    {
        return await _context.Invitations
            .Where(i => i.InviteeEmail == email.ToLowerInvariant() 
                && i.Status == Identity.Domain.Enums.InvitationStatus.Pending
                && i.ExpiresAt > DateTime.UtcNow)
            .ToListAsync(cancellationToken);
    }

    public async Task<List<PendingInvitationReadModel>> GetPendingWithInviterEmailAsync(
        string email,
        CancellationToken cancellationToken)
    {
        var normalizedEmail = email.ToLowerInvariant();
        return await (
            from invitation in _context.Invitations.AsNoTracking()
            join user in _context.Users.AsNoTracking()
                on invitation.InviterId equals user.Id into inviterUsers
            from user in inviterUsers.DefaultIfEmpty()
            where invitation.InviteeEmail == normalizedEmail
                && invitation.Status == Identity.Domain.Enums.InvitationStatus.Pending
                && invitation.ExpiresAt > DateTime.UtcNow
            orderby invitation.CreatedAt descending
            select new PendingInvitationReadModel(
                invitation.Id,
                user != null && user.IsActive ? user.Email : "system",
                invitation.Type,
                invitation.Status,
                invitation.Message,
                invitation.CreatedAt,
                invitation.ExpiresAt)
        ).ToListAsync(cancellationToken);
    }

    public async Task<List<Invitation>> GetByInviterIdAsync(Guid inviterId, CancellationToken cancellationToken)
    {
        return await _context.Invitations
            .Where(i => i.InviterId == inviterId)
            .OrderByDescending(i => i.CreatedAt)
            .ToListAsync(cancellationToken);
    }

    public async Task<List<Invitation>> GetPendingByInviterIdAsync(
        Guid inviterId,
        DateTime now,
        CancellationToken cancellationToken)
    {
        return await _context.Invitations
            .AsNoTracking()
            .Where(i => i.InviterId == inviterId
                && i.Status == Identity.Domain.Enums.InvitationStatus.Pending
                && i.ExpiresAt > now)
            .OrderByDescending(i => i.CreatedAt)
            .ToListAsync(cancellationToken);
    }
}

public class RoleRepository : IRoleRepository
{
    private readonly IdentityDbContext _context;

    public RoleRepository(IdentityDbContext context)
    {
        _context = context;
    }

    public async Task<Role?> GetByNameAsync(string roleName, CancellationToken cancellationToken)
    {
        return await _context.Roles.FirstOrDefaultAsync(r => r.Name == roleName, cancellationToken);
    }

    public async Task<Role?> GetByIdAsync(Guid id, CancellationToken cancellationToken)
    {
        return await _context.Roles.FirstOrDefaultAsync(r => r.Id == id, cancellationToken);
    }

    public async Task<Role?> GetByIdWithPermissionsAsync(Guid id, CancellationToken cancellationToken)
    {
        return await _context.Roles
            .Include(r => r.Permissions)
            .FirstOrDefaultAsync(r => r.Id == id, cancellationToken);
    }

    public async Task<IEnumerable<Role>> GetAllAsync(CancellationToken cancellationToken)
    {
        return await _context.Roles
            .OrderBy(r => r.Name)
            .ToListAsync(cancellationToken);
    }

    public async Task AddAsync(Role role, CancellationToken cancellationToken)
    {
        await _context.Roles.AddAsync(role, cancellationToken);
    }

    public void Delete(Role role)
    {
        _context.Roles.Remove(role);
    }

    public void AddRolePermission(RolePermission permission)
    {
        _context.RolePermissions.Add(permission);
    }

    public void RemoveRolePermission(RolePermission permission)
    {
        _context.RolePermissions.Remove(permission);
    }

    public async Task RemovePermissionFromAllRolesAsync(
        string permissionKey,
        CancellationToken cancellationToken)
    {
        var assignments = await _context.RolePermissions
            .Where(permission => permission.Permission == permissionKey)
            .ToListAsync(cancellationToken);
        _context.RolePermissions.RemoveRange(assignments);
    }
}


/// <summary>E2 (#15): Turkish order and an ı/i-, İ/I- and mark-insensitive search for place names.</summary>
public static class TurkishPlaceNames
{
    private static readonly System.Globalization.CultureInfo Turkish = System.Globalization.CultureInfo.GetCultureInfo("tr-TR");
    public static readonly StringComparer Order = StringComparer.Create(Turkish, false);

    public static IReadOnlyList<T> Filter<T>(IEnumerable<T> places, Func<T, string> name, string? search)
    {
        var key = string.IsNullOrWhiteSpace(search) ? null : Fold(search);
        return places.Where(place => key is null || Fold(name(place)).Contains(key, StringComparison.Ordinal))
            .OrderBy(name, Order).ToList();
    }

    /// <summary>Turkish lower case, marks removed (ç → c, ş → s, the combining dot), ı → i: "IĞDIR", "ığdır" and "Igdir" fold alike.</summary>
    public static string Fold(string value)
    {
        var lower = value.Trim().ToLower(Turkish).Normalize(System.Text.NormalizationForm.FormD);
        var text = new System.Text.StringBuilder(lower.Length);
        foreach (var c in lower)
            if (System.Globalization.CharUnicodeInfo.GetUnicodeCategory(c) != System.Globalization.UnicodeCategory.NonSpacingMark)
                text.Append(c == 'ı' ? 'i' : c);
        return text.ToString();
    }
}
