using Identity.Domain.Enums;
using Identity.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Identity.Infrastructure.Services;

/// <summary>The same rule as the Coaching admin authorization, asked from the institution's side.</summary>
public sealed class CoachingInstitutionAdministrators(IdentityDbContext db)
{
    public async Task<IReadOnlyList<Guid>> GetAsync(Guid institutionId, CancellationToken ct) =>
        await db.InstitutionAdmins.AsNoTracking()
            .Where(admin => admin.InstitutionId == institutionId && admin.Product == PlatformProduct.Coaching && admin.IsActive
                && admin.User.IsActive && admin.Institution.IsActive
                && admin.User.ProductAccesses.Any(access => access.Product == PlatformProduct.Coaching && access.IsActive)
                && admin.User.Roles.Any(role => role.Product == PlatformProduct.Coaching && !role.Role.IsDeleted
                    && (role.Role.Name == nameof(UserRole.InstitutionAdmin) || role.Role.Name == nameof(UserRole.InstitutionOwner))))
            .Select(admin => admin.UserId).Distinct().ToListAsync(ct);
}
