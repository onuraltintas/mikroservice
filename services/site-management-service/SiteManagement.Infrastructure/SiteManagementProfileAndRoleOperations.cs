using Microsoft.EntityFrameworkCore;
using SiteManagement.Application;
using SiteManagement.Domain;

namespace SiteManagement.Infrastructure;

public interface ISiteManagementProfileAndRoleOperations
{
    Task<UserProfileDto> GetMyProfileAsync(Guid identityUserId, string? emailFromToken, CancellationToken ct);
    Task<UserProfileDto> CompleteMyProfileAsync(Guid identityUserId, string? emailFromToken, CompleteUserProfileRequest req, CancellationToken ct);
    Task<PropertyMembersAndInvitationsDto> GetMembersAndInvitationsAsync(Guid propertyId, CancellationToken ct);
    Task<(bool Succeeded, string? Error, PropertyMemberItemDto? Member)> AssignRoleAsync(
        Guid propertyId, AssignPropertyRoleRequest req, Guid actorUserId, bool isSystemAdmin, CancellationToken ct);
    Task<(bool Succeeded, string? Error)> RevokeMembershipAsync(
        Guid propertyId, Guid membershipId, Guid actorUserId, bool isSystemAdmin, CancellationToken ct);
    Task<(bool Succeeded, string? Error, PropertyInvitationDto? Invitation)> CreateInvitationAsync(
        Guid propertyId, CreatePropertyInvitationRequest req, Guid actorUserId, bool isSystemAdmin, CancellationToken ct);
    Task<(bool Succeeded, string? Error, Guid? PropertyId, PropertyRole? Role)> AcceptInvitationByTokenAsync(
        string token, Guid identityUserId, string? emailFromToken, CancellationToken ct);

    Task<PublicInvitationPreviewDto> GetPublicInvitationPreviewAsync(string token, CancellationToken ct);
    Task<bool> VerifyInvitationEmailAsync(string token, string email, CancellationToken ct);
    Task<MyOnboardingStateDto> GetMyOnboardingStateAsync(Guid identityUserId, string? emailFromToken, CancellationToken ct);
    Task<IReadOnlyList<PropertyDirectoryItemDto>> SearchPropertiesDirectoryAsync(string? query, string? joinCode, CancellationToken ct);
    Task<(bool Succeeded, string? Error, PropertyJoinRequestDto? Request)> CreateJoinRequestAsync(
        Guid identityUserId, string? emailFromToken, CreateJoinRequestDto req, CancellationToken ct);
    Task<(bool Succeeded, string? Error, IReadOnlyList<PropertyJoinRequestDto> Requests)> GetPropertyJoinRequestsAsync(
        Guid propertyId, Guid actorUserId, bool isSystemAdmin, CancellationToken ct);
    Task<(bool Succeeded, string? Error, PropertyJoinRequestDto? Request)> ReviewJoinRequestAsync(
        Guid propertyId, Guid requestId, ReviewJoinRequestDto req, Guid actorUserId, bool isSystemAdmin, CancellationToken ct);
}

public sealed class SiteManagementProfileAndRoleOperations(
    SiteManagementDbContext db,
    TimeProvider timeProvider) : ISiteManagementProfileAndRoleOperations
{
    public async Task<UserProfileDto> GetMyProfileAsync(Guid identityUserId, string? emailFromToken, CancellationToken ct)
    {
        var profile = await db.UserProfiles.AsNoTracking()
            .FirstOrDefaultAsync(x => x.IdentityUserId == identityUserId, ct);

        var normalizedEmail = (profile?.Email ?? emailFromToken)?.Trim().ToLowerInvariant();
        var now = timeProvider.GetUtcNow();
        var pendingInvites = string.IsNullOrWhiteSpace(normalizedEmail)
            ? 0
            : await db.PropertyInvitations.CountAsync(
                x => x.Email == normalizedEmail && !x.IsRevoked && x.AcceptedAtUtc == null && x.ExpiresAtUtc > now, ct);

        if (profile is null)
        {
            return new UserProfileDto(
                identityUserId, "", emailFromToken, null, "light",
                IsProfileCompleted: false, KvkkAcceptedAtUtc: null, pendingInvites);
        }

        return new UserProfileDto(
            profile.IdentityUserId,
            profile.FullName,
            profile.Email ?? emailFromToken,
            profile.PhoneNumber,
            profile.PreferredTheme,
            profile.ProfileCompletedAtUtc.HasValue,
            profile.KvkkAcceptedAtUtc,
            pendingInvites);
    }

    public async Task<UserProfileDto> CompleteMyProfileAsync(
        Guid identityUserId, string? emailFromToken, CompleteUserProfileRequest req, CancellationToken ct)
    {
        var now = timeProvider.GetUtcNow();
        var normalizedEmail = emailFromToken?.Trim().ToLowerInvariant();
        var profile = await db.UserProfiles.FirstOrDefaultAsync(x => x.IdentityUserId == identityUserId, ct);

        if (profile is null)
        {
            profile = new SiteUserProfile
            {
                Id = Guid.NewGuid(),
                IdentityUserId = identityUserId,
                FullName = req.FullName.Trim(),
                Email = normalizedEmail,
                PhoneNumber = req.PhoneNumber?.Trim(),
                PreferredTheme = string.IsNullOrWhiteSpace(req.PreferredTheme) ? "light" : req.PreferredTheme.Trim(),
                KvkkAcceptedAtUtc = req.AcceptKvkk ? now : null,
                ProfileCompletedAtUtc = req.AcceptKvkk ? now : null,
                CreatedAtUtc = now,
                UpdatedAtUtc = now
            };
            db.UserProfiles.Add(profile);
        }
        else
        {
            profile.FullName = req.FullName.Trim();
            if (!string.IsNullOrWhiteSpace(normalizedEmail)) profile.Email = normalizedEmail;
            profile.PhoneNumber = req.PhoneNumber?.Trim();
            if (!string.IsNullOrWhiteSpace(req.PreferredTheme)) profile.PreferredTheme = req.PreferredTheme.Trim();
            if (req.AcceptKvkk && profile.KvkkAcceptedAtUtc is null) profile.KvkkAcceptedAtUtc = now;
            if (req.AcceptKvkk && profile.ProfileCompletedAtUtc is null) profile.ProfileCompletedAtUtc = now;
            profile.UpdatedAtUtc = now;
        }

        // Bekleyen davetleri otomatik kabul et (ör. Yönetici bu e-postayı Denetmen olarak davet ettiyse)
        if (req.AutoAcceptPendingInvitations && !string.IsNullOrWhiteSpace(profile.Email))
        {
            var pending = await db.PropertyInvitations
                .Where(x => x.Email == profile.Email && !x.IsRevoked && x.AcceptedAtUtc == null && x.ExpiresAtUtc > now)
                .ToListAsync(ct);

            foreach (var inv in pending)
            {
                await AcceptCoreAsync(inv, identityUserId, profile, now, ct);

                db.AuditLogEntries.Add(new AuditLogEntry
                {
                    Id = Guid.NewGuid(),
                    PropertyId = inv.PropertyId,
                    ActorUserId = identityUserId,
                    Action = $"InvitationAutoAccepted:{inv.Role}",
                    EntityType = nameof(PropertyInvitation),
                    EntityId = inv.Id.ToString(),
                    CreatedAtUtc = now
                });
            }
        }

        await db.SaveChangesAsync(ct);
        return await GetMyProfileAsync(identityUserId, emailFromToken, ct);
    }

    public async Task<PropertyMembersAndInvitationsDto> GetMembersAndInvitationsAsync(Guid propertyId, CancellationToken ct)
    {
        var memberships = await db.PropertyMemberships.AsNoTracking()
            .Where(x => x.PropertyId == propertyId && x.IsActive)
            .OrderBy(x => x.Role)
            .ThenBy(x => x.CreatedAtUtc)
            .ToListAsync(ct);

        var userIds = memberships.Select(m => m.IdentityUserId).Distinct().ToList();
        var profiles = await db.UserProfiles.AsNoTracking()
            .Where(p => userIds.Contains(p.IdentityUserId))
            .ToDictionaryAsync(p => p.IdentityUserId, ct);

        var memberDtos = memberships.Select(m =>
        {
            var p = profiles.GetValueOrDefault(m.IdentityUserId);
            return new PropertyMemberItemDto(
                m.Id, m.IdentityUserId,
                p?.FullName ?? "Profil Bekleniyor",
                p?.Email, p?.PhoneNumber, m.Role, m.CreatedAtUtc);
        }).ToList();

        var now = timeProvider.GetUtcNow();
        var invDtos = await db.PropertyInvitations.AsNoTracking()
            .Where(x => x.PropertyId == propertyId && !x.IsRevoked && x.AcceptedAtUtc == null && x.ExpiresAtUtc > now)
            .OrderByDescending(x => x.CreatedAtUtc)
            .Select(x => new PropertyInvitationDto(
                // Review K2: the token is shown once, in the create response; never in a list.
                x.Id, x.PropertyId, x.Email, x.Role, x.UnitId, string.Empty, x.ExpiresAtUtc, false, x.IsRevoked))
            .ToListAsync(ct);

        return new PropertyMembersAndInvitationsDto(memberDtos, invDtos);
    }

    public async Task<(bool Succeeded, string? Error, PropertyMemberItemDto? Member)> AssignRoleAsync(
        Guid propertyId, AssignPropertyRoleRequest req, Guid actorUserId, bool isSystemAdmin, CancellationToken ct)
    {
        if (!await CanManageRolesAsync(propertyId, actorUserId, isSystemAdmin, ct))
            return (false, "Yetki atama işlemi yalnızca Site Yöneticisi tarafından yapılabilir.", null);

        var now = timeProvider.GetUtcNow();
        var membership = await EnsureMembershipAsync(propertyId, req.TargetIdentityUserId, req.Role, now, ct);

        db.AuditLogEntries.Add(new AuditLogEntry
        {
            Id = Guid.NewGuid(),
            PropertyId = propertyId,
            ActorUserId = actorUserId,
            Action = $"MemberRoleAssigned:{req.Role}",
            EntityType = nameof(PropertyMembership),
            EntityId = membership.Id.ToString(),
            CreatedAtUtc = now
        });

        await db.SaveChangesAsync(ct);
        var p = await db.UserProfiles.AsNoTracking().FirstOrDefaultAsync(x => x.IdentityUserId == req.TargetIdentityUserId, ct);
        return (true, null, new PropertyMemberItemDto(
            membership.Id, membership.IdentityUserId, p?.FullName ?? "Profil Bekleniyor", p?.Email, p?.PhoneNumber, membership.Role, membership.CreatedAtUtc));
    }

    public async Task<(bool Succeeded, string? Error)> RevokeMembershipAsync(
        Guid propertyId, Guid membershipId, Guid actorUserId, bool isSystemAdmin, CancellationToken ct)
    {
        if (!await CanManageRolesAsync(propertyId, actorUserId, isSystemAdmin, ct))
            return (false, "Yetki kaldırma işlemi yalnızca Site Yöneticisi tarafından yapılabilir.");

        var membership = await db.PropertyMemberships
            .FirstOrDefaultAsync(x => x.Id == membershipId && x.PropertyId == propertyId && x.IsActive, ct);
        if (membership is null) return (false, "Üyelik kaydı bulunamadı.");

        if (membership.Role == PropertyRole.PropertyManager)
        {
            var managerCount = await db.PropertyMemberships.CountAsync(
                x => x.PropertyId == propertyId && x.Role == PropertyRole.PropertyManager && x.IsActive, ct);
            if (managerCount <= 1)
                return (false, "Sitenin son aktif yöneticisinin yetkisi kaldırılamaz.");
        }

        var now = timeProvider.GetUtcNow();
        membership.IsActive = false;

        db.AuditLogEntries.Add(new AuditLogEntry
        {
            Id = Guid.NewGuid(),
            PropertyId = propertyId,
            ActorUserId = actorUserId,
            Action = $"MemberRoleRevoked:{membership.Role}",
            EntityType = nameof(PropertyMembership),
            EntityId = membership.Id.ToString(),
            CreatedAtUtc = now
        });

        await db.SaveChangesAsync(ct);
        return (true, null);
    }

    public async Task<(bool Succeeded, string? Error, PropertyInvitationDto? Invitation)> CreateInvitationAsync(
        Guid propertyId, CreatePropertyInvitationRequest req, Guid actorUserId, bool isSystemAdmin, CancellationToken ct)
    {
        if (!await CanManageRolesAsync(propertyId, actorUserId, isSystemAdmin, ct))
            return (false, "Davet oluşturma yetkisi yalnızca Site Yöneticisine aittir.", null);

        var now = timeProvider.GetUtcNow();
        var inv = new PropertyInvitation
        {
            Id = Guid.NewGuid(),
            PropertyId = propertyId,
            Email = req.Email.Trim().ToLowerInvariant(),
            Role = req.Role,
            UnitId = req.UnitId,
            InviteToken = $"SMINV-{Guid.NewGuid():N}"[..24].ToUpperInvariant(),
            InvitedByUserId = actorUserId,
            CreatedAtUtc = now,
            ExpiresAtUtc = now.AddDays(Math.Clamp(req.ValidDays, 1, 60)),
            IsRevoked = false
        };
        db.PropertyInvitations.Add(inv);
        db.NotificationOutbox.Add(new NotificationOutboxItem { Id = Guid.NewGuid(), PropertyId = propertyId, Kind = NotificationEventKind.InvitationCreated, RefId = inv.Id, CreatedAtUtc = now });

        db.AuditLogEntries.Add(new AuditLogEntry
        {
            Id = Guid.NewGuid(),
            PropertyId = propertyId,
            ActorUserId = actorUserId,
            Action = $"PropertyInvitationCreated:{req.Role}",
            EntityType = nameof(PropertyInvitation),
            EntityId = inv.Id.ToString(),
            CreatedAtUtc = now
        });

        await db.SaveChangesAsync(ct);
        return (true, null, new PropertyInvitationDto(
            inv.Id, inv.PropertyId, inv.Email, inv.Role, inv.UnitId, inv.InviteToken, inv.ExpiresAtUtc, false, inv.IsRevoked));
    }

    public async Task<(bool Succeeded, string? Error, Guid? PropertyId, PropertyRole? Role)> AcceptInvitationByTokenAsync(
        string token, Guid identityUserId, string? emailFromToken, CancellationToken ct)
    {
        var normalized = token.Trim().ToUpperInvariant();
        var now = timeProvider.GetUtcNow();
        var inv = await db.PropertyInvitations.FirstOrDefaultAsync(x => x.InviteToken == normalized, ct);
        if (inv is null || inv.IsRevoked) return (false, "Davet linki geçersiz veya iptal edilmiş.", null, null);
        if (inv.AcceptedAtUtc.HasValue) return (false, "Bu davet daha önce kullanılmış.", null, null);
        if (inv.ExpiresAtUtc <= now) return (false, "Davet linkinin süresi dolmuş.", null, null);

        // Review K2: an invitation is accepted only by the account of the invited e-mail address.
        var email = emailFromToken?.Trim().ToLowerInvariant();
        if (string.IsNullOrWhiteSpace(email) || !string.Equals(email, inv.Email, StringComparison.Ordinal))
            return (false, "Bu davet başka bir e-posta adresine gönderilmiş. Davet edilen adresle giriş yapın.", null, null);

        var profile = await db.UserProfiles.AsNoTracking().FirstOrDefaultAsync(x => x.IdentityUserId == identityUserId, ct);
        await AcceptCoreAsync(inv, identityUserId, profile, now, ct);

        db.AuditLogEntries.Add(new AuditLogEntry
        {
            Id = Guid.NewGuid(),
            PropertyId = inv.PropertyId,
            ActorUserId = identityUserId,
            Action = $"InvitationAccepted:{inv.Role}",
            EntityType = nameof(PropertyInvitation),
            EntityId = inv.Id.ToString(),
            CreatedAtUtc = now
        });

        await db.SaveChangesAsync(ct);
        return (true, null, inv.PropertyId, inv.Role);
    }

    /// <summary>
    /// Membership for the invited role; a resident invited to a unit also gets the unit's occupancy (a new tenant
    /// closes the previous active tenant of that unit).
    /// </summary>
    private async Task AcceptCoreAsync(PropertyInvitation inv, Guid identityUserId, SiteUserProfile? profile, DateTimeOffset now, CancellationToken ct)
    {
        await EnsureMembershipAsync(inv.PropertyId, identityUserId, inv.Role, now, ct);
        inv.AcceptedByUserId = identityUserId;
        inv.AcceptedAtUtc = now;

        if (inv.UnitId is { } unitId && inv.Role is PropertyRole.ResidentOwner or PropertyRole.ResidentTenant
            && await db.Units.AnyAsync(u => u.Id == unitId && u.PropertyId == inv.PropertyId, ct))
        {
            await AddOccupancyAsync(inv.PropertyId, unitId, identityUserId,
                inv.Role == PropertyRole.ResidentOwner ? OccupancyRole.Owner : OccupancyRole.Tenant,
                profile?.FullName ?? inv.Email, inv.Email, profile?.PhoneNumber, now, ct);
        }
    }

    private async Task AddOccupancyAsync(Guid propertyId, Guid unitId, Guid identityUserId, OccupancyRole role,
        string fullName, string? email, string? phone, DateTimeOffset now, CancellationToken ct)
    {
        var active = await db.UnitOccupancies
            .Where(x => x.PropertyId == propertyId && x.UnitId == unitId && x.Role == role && x.IsActive)
            .ToListAsync(ct);
        if (active.Any(x => x.IdentityUserId == identityUserId))
            return;

        var today = DateOnly.FromDateTime(now.UtcDateTime);
        if (role == OccupancyRole.Tenant)
        {
            // One tenant per unit: the new tenant ends the previous tenancy.
            foreach (var previous in active)
            {
                previous.IsActive = false;
                previous.EndDate = today;
            }
        }

        db.UnitOccupancies.Add(new UnitOccupancy
        {
            Id = Guid.NewGuid(),
            PropertyId = propertyId,
            UnitId = unitId,
            IdentityUserId = identityUserId,
            Role = role,
            FullName = fullName,
            Email = email,
            PhoneNumber = phone,
            StartDate = today,
            IsActive = true,
            CreatedAtUtc = now
        });
    }

    private async Task<bool> CanManageRolesAsync(Guid propertyId, Guid actorUserId, bool isSystemAdmin, CancellationToken ct)
    {
        if (isSystemAdmin) return true;
        return await db.PropertyMemberships.AnyAsync(
            x => x.PropertyId == propertyId && x.IdentityUserId == actorUserId && x.Role == PropertyRole.PropertyManager && x.IsActive, ct);
    }

    private async Task<PropertyMembership> EnsureMembershipAsync(
        Guid propertyId, Guid identityUserId, PropertyRole role, DateTimeOffset now, CancellationToken ct)
    {
        var existing = await db.PropertyMemberships.FirstOrDefaultAsync(
            x => x.PropertyId == propertyId && x.IdentityUserId == identityUserId && x.Role == role, ct);
        if (existing is not null)
        {
            existing.IsActive = true;
            return existing;
        }

        var created = new PropertyMembership
        {
            Id = Guid.NewGuid(),
            PropertyId = propertyId,
            IdentityUserId = identityUserId,
            Role = role,
            IsActive = true,
            CreatedAtUtc = now
        };
        db.PropertyMemberships.Add(created);
        return created;
    }

    public async Task<PublicInvitationPreviewDto> GetPublicInvitationPreviewAsync(string token, CancellationToken ct)
    {
        var normalized = token.Trim().ToUpperInvariant();
        var now = timeProvider.GetUtcNow();
        var inv = await db.PropertyInvitations.AsNoTracking().FirstOrDefaultAsync(x => x.InviteToken == normalized, ct);
        if (inv is null || inv.IsRevoked)
            return new PublicInvitationPreviewDto(false, "Davet linki geçersiz veya iptal edilmiş.", null, null, null, null);
        if (inv.AcceptedAtUtc.HasValue)
            return new PublicInvitationPreviewDto(false, "Bu davet daha önce kullanılmış.", null, null, null, null);
        if (inv.ExpiresAtUtc <= now)
            return new PublicInvitationPreviewDto(false, "Davet linkinin süresi dolmuş.", null, null, null, inv.ExpiresAtUtc);

        var propertyName = await db.Properties.AsNoTracking()
            .Where(x => x.Id == inv.PropertyId)
            .Select(x => x.Name)
            .FirstOrDefaultAsync(ct) ?? "Site Yönetimi";

        return new PublicInvitationPreviewDto(true, null, propertyName, MaskEmail(inv.Email), inv.Role, inv.ExpiresAtUtc);
    }

    public async Task<bool> VerifyInvitationEmailAsync(string token, string email, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(token) || string.IsNullOrWhiteSpace(email))
            return false;

        var normalizedToken = token.Trim().ToUpperInvariant();
        var normalizedEmail = email.Trim().ToLowerInvariant();
        var now = timeProvider.GetUtcNow();

        return await db.PropertyInvitations.AsNoTracking().AnyAsync(
            x => x.InviteToken == normalizedToken
                && x.Email == normalizedEmail
                && !x.IsRevoked
                && x.AcceptedAtUtc == null
                && x.ExpiresAtUtc > now,
            ct);
    }

    public async Task<MyOnboardingStateDto> GetMyOnboardingStateAsync(Guid identityUserId, string? emailFromToken, CancellationToken ct)
    {
        var profile = await GetMyProfileAsync(identityUserId, emailFromToken, ct);

        var activeMemberships = await (
            from m in db.PropertyMemberships.AsNoTracking()
            join p in db.Properties.AsNoTracking() on m.PropertyId equals p.Id
            where m.IdentityUserId == identityUserId && m.IsActive && p.Status == PropertyStatus.Active
            orderby p.Name
            select new MyActiveMembershipDto(p.Id, p.Name, p.JoinCode, m.Role)
        ).ToListAsync(ct);

        var pendingRequests = await (
            from r in db.PropertyJoinRequests.AsNoTracking()
            join p in db.Properties.AsNoTracking() on r.PropertyId equals p.Id
            where r.RequesterIdentityUserId == identityUserId
            orderby r.CreatedAtUtc descending
            select new PropertyJoinRequestDto(
                r.Id, r.PropertyId, p.Name, r.RequesterIdentityUserId, r.FullName, r.Email, r.PhoneNumber,
                r.RequestedRole, r.BlockName, r.UnitNumber, r.UnitId, r.Note, r.Status, r.RejectionReason,
                r.CreatedAtUtc, r.ReviewedAtUtc)
        ).ToListAsync(ct);

        return new MyOnboardingStateDto(profile, activeMemberships, pendingRequests);
    }

    public async Task<IReadOnlyList<PropertyDirectoryItemDto>> SearchPropertiesDirectoryAsync(string? query, string? joinCode, CancellationToken ct)
    {
        var propsQuery = db.Properties.AsNoTracking()
            .Include(x => x.Blocks)
            .Where(x => x.Status == PropertyStatus.Active);

        if (!string.IsNullOrWhiteSpace(joinCode))
        {
            var code = joinCode.Trim().ToUpperInvariant();
            propsQuery = propsQuery.Where(x => x.JoinCode.ToUpper() == code);
        }
        else if (!string.IsNullOrWhiteSpace(query) && query.Trim().Length >= 3)
        {
            // Review: the join code is matched only exactly (above); a name search never reveals it.
            var term = query.Trim().ToLowerInvariant();
            propsQuery = propsQuery.Where(x =>
                x.Name.ToLower().Contains(term)
                || (x.City != null && x.City.ToLower().Contains(term))
                || (x.District != null && x.District.ToLower().Contains(term)));
        }
        else
        {
            return [];
        }

        var list = await propsQuery.OrderBy(x => x.Name).Take(20).ToListAsync(ct);
        return list.Select(p => new PropertyDirectoryItemDto(
            p.Id, p.Name, p.City, p.District, string.Empty, p.PropertyType,
            p.Blocks.OrderBy(b => b.Name).Select(b => b.Name).ToList())).ToList();
    }

    public async Task<(bool Succeeded, string? Error, PropertyJoinRequestDto? Request)> CreateJoinRequestAsync(
        Guid identityUserId, string? emailFromToken, CreateJoinRequestDto req, CancellationToken ct)
    {
        if (req.RequestedRole is not (PropertyRole.ResidentTenant or PropertyRole.ResidentOwner))
            return (false, "Katılım talebi yalnızca Kiracı veya Mülk Sahibi rolü için gönderilebilir.", null);
        if (string.IsNullOrWhiteSpace(req.UnitNumber))
            return (false, "Daire numarası zorunludur.", null);

        Property? property = null;
        if (req.PropertyId.HasValue && req.PropertyId.Value != Guid.Empty)
        {
            property = await db.Properties.Include(p => p.Blocks)
                .FirstOrDefaultAsync(x => x.Id == req.PropertyId.Value && x.Status == PropertyStatus.Active, ct);
        }
        else if (!string.IsNullOrWhiteSpace(req.JoinCode))
        {
            var code = req.JoinCode.Trim().ToUpperInvariant();
            property = await db.Properties.Include(p => p.Blocks)
                .FirstOrDefaultAsync(x => x.JoinCode.ToUpper() == code && x.Status == PropertyStatus.Active, ct);
        }

        if (property is null)
            return (false, "Belirtilen bina veya site bulunamadı. Site kodunu kontrol edin.", null);

        var alreadyMember = await db.PropertyMemberships.AnyAsync(
            x => x.PropertyId == property.Id && x.IdentityUserId == identityUserId && x.IsActive, ct);
        if (alreadyMember)
            return (false, "Bu bina/sitede zaten aktif bir üyeliğiniz bulunuyor.", null);

        var hasPending = await db.PropertyJoinRequests.AnyAsync(
            x => x.PropertyId == property.Id && x.RequesterIdentityUserId == identityUserId && x.Status == JoinRequestStatus.Pending, ct);
        if (hasPending)
            return (false, "Bu bina/site için zaten onay bekleyen bir katılım talebiniz var.", null);

        var profile = await db.UserProfiles.AsNoTracking().FirstOrDefaultAsync(x => x.IdentityUserId == identityUserId, ct);
        if (profile is null || !profile.ProfileCompletedAtUtc.HasValue)
            return (false, "Katılım talebi göndermeden önce profil ve KVKK bilgilerinizi tamamlamalısınız.", null);

        // Blok + Daire numarasından otomatik Unit eşleştirmesi dene
        var normalizedUnitNo = req.UnitNumber.Trim().ToLowerInvariant();
        Guid? matchedUnitId = null;
        var unitsQuery = db.Units.AsNoTracking().Where(u => u.PropertyId == property.Id && u.IsActive);
        if (!string.IsNullOrWhiteSpace(req.BlockName))
        {
            var normalizedBlock = req.BlockName.Trim().ToLowerInvariant();
            var blockId = property.Blocks.FirstOrDefault(b => b.Name.ToLowerInvariant() == normalizedBlock)?.Id;
            if (blockId.HasValue) unitsQuery = unitsQuery.Where(u => u.BlockId == blockId.Value);
        }
        matchedUnitId = await unitsQuery
            .Where(u => u.UnitNumber.ToLower() == normalizedUnitNo)
            .Select(u => (Guid?)u.Id)
            .FirstOrDefaultAsync(ct);

        var now = timeProvider.GetUtcNow();
        var entity = new PropertyJoinRequest
        {
            Id = Guid.NewGuid(),
            PropertyId = property.Id,
            RequesterIdentityUserId = identityUserId,
            FullName = profile.FullName,
            Email = profile.Email ?? emailFromToken?.Trim().ToLowerInvariant(),
            PhoneNumber = profile.PhoneNumber,
            RequestedRole = req.RequestedRole,
            BlockName = req.BlockName?.Trim(),
            UnitNumber = req.UnitNumber.Trim(),
            UnitId = matchedUnitId,
            Note = req.Note?.Trim(),
            Status = JoinRequestStatus.Pending,
            CreatedAtUtc = now
        };
        db.PropertyJoinRequests.Add(entity);

        db.AuditLogEntries.Add(new AuditLogEntry
        {
            Id = Guid.NewGuid(),
            PropertyId = property.Id,
            ActorUserId = identityUserId,
            Action = $"JoinRequestCreated:{req.RequestedRole}",
            EntityType = nameof(PropertyJoinRequest),
            EntityId = entity.Id.ToString(),
            CreatedAtUtc = now
        });

        await db.SaveChangesAsync(ct);

        return (true, null, new PropertyJoinRequestDto(
            entity.Id, entity.PropertyId, property.Name, entity.RequesterIdentityUserId,
            entity.FullName, entity.Email, entity.PhoneNumber, entity.RequestedRole,
            entity.BlockName, entity.UnitNumber, entity.UnitId, entity.Note,
            entity.Status, entity.RejectionReason, entity.CreatedAtUtc, entity.ReviewedAtUtc));
    }

    public async Task<(bool Succeeded, string? Error, IReadOnlyList<PropertyJoinRequestDto> Requests)> GetPropertyJoinRequestsAsync(
        Guid propertyId, Guid actorUserId, bool isSystemAdmin, CancellationToken ct)
    {
        if (!await CanManageRolesAsync(propertyId, actorUserId, isSystemAdmin, ct))
            return (false, "Katılım taleplerini görüntüleme yetkisi yalnızca Site Yöneticisine aittir.", []);

        var propertyName = await db.Properties.AsNoTracking()
            .Where(x => x.Id == propertyId)
            .Select(x => x.Name)
            .FirstOrDefaultAsync(ct) ?? string.Empty;

        var items = await db.PropertyJoinRequests.AsNoTracking()
            .Where(x => x.PropertyId == propertyId)
            .OrderBy(x => x.Status)
            .ThenByDescending(x => x.CreatedAtUtc)
            .Select(r => new PropertyJoinRequestDto(
                r.Id, r.PropertyId, propertyName, r.RequesterIdentityUserId, r.FullName, r.Email, r.PhoneNumber,
                r.RequestedRole, r.BlockName, r.UnitNumber, r.UnitId, r.Note, r.Status, r.RejectionReason,
                r.CreatedAtUtc, r.ReviewedAtUtc))
            .ToListAsync(ct);

        return (true, null, items);
    }

    public async Task<(bool Succeeded, string? Error, PropertyJoinRequestDto? Request)> ReviewJoinRequestAsync(
        Guid propertyId, Guid requestId, ReviewJoinRequestDto req, Guid actorUserId, bool isSystemAdmin, CancellationToken ct)
    {
        if (!await CanManageRolesAsync(propertyId, actorUserId, isSystemAdmin, ct))
            return (false, "Katılım talebini onaylama/reddetme yetkisi yalnızca Site Yöneticisine aittir.", null);

        var entity = await db.PropertyJoinRequests
            .FirstOrDefaultAsync(x => x.Id == requestId && x.PropertyId == propertyId, ct);
        if (entity is null) return (false, "Katılım talebi bulunamadı.", null);
        if (entity.Status != JoinRequestStatus.Pending)
            return (false, "Bu katılım talebi daha önce sonuçlandırılmış.", null);

        var now = timeProvider.GetUtcNow();
        entity.ReviewedByUserId = actorUserId;
        entity.ReviewedAtUtc = now;

        if (req.Approve)
        {
            if (req.AssignedUnitId.HasValue && req.AssignedUnitId.Value != Guid.Empty)
            {
                if (!await db.Units.AnyAsync(u => u.Id == req.AssignedUnitId.Value && u.PropertyId == propertyId, ct))
                    return (false, "Seçilen daire bu siteye ait değil.", null);
                entity.UnitId = req.AssignedUnitId.Value;
            }
            entity.Status = JoinRequestStatus.Approved;

            await EnsureMembershipAsync(propertyId, entity.RequesterIdentityUserId, entity.RequestedRole, now, ct);

            // Eğer daire eşleşmişse aktif oturan/malik kaydını da oluştur
            if (entity.UnitId.HasValue)
            {
                var occRole = entity.RequestedRole == PropertyRole.ResidentOwner
                    ? OccupancyRole.Owner
                    : OccupancyRole.Tenant;
                await AddOccupancyAsync(propertyId, entity.UnitId.Value, entity.RequesterIdentityUserId, occRole,
                    entity.FullName, entity.Email, entity.PhoneNumber, now, ct);
            }

            db.AuditLogEntries.Add(new AuditLogEntry
            {
                Id = Guid.NewGuid(),
                PropertyId = propertyId,
                ActorUserId = actorUserId,
                Action = $"JoinRequestApproved:{entity.RequestedRole}",
                EntityType = nameof(PropertyJoinRequest),
                EntityId = entity.Id.ToString(),
                CreatedAtUtc = now
            });
        }
        else
        {
            entity.Status = JoinRequestStatus.Rejected;
            entity.RejectionReason = string.IsNullOrWhiteSpace(req.RejectionReason)
                ? "Site yöneticisi tarafından reddedildi."
                : req.RejectionReason.Trim();

            db.AuditLogEntries.Add(new AuditLogEntry
            {
                Id = Guid.NewGuid(),
                PropertyId = propertyId,
                ActorUserId = actorUserId,
                Action = "JoinRequestRejected",
                EntityType = nameof(PropertyJoinRequest),
                EntityId = entity.Id.ToString(),
                DetailsJson = System.Text.Json.JsonSerializer.Serialize(new { reason = entity.RejectionReason }),
                CreatedAtUtc = now
            });
        }

        await db.SaveChangesAsync(ct);

        var propertyName = await db.Properties.AsNoTracking()
            .Where(x => x.Id == propertyId)
            .Select(x => x.Name)
            .FirstOrDefaultAsync(ct) ?? string.Empty;

        return (true, null, new PropertyJoinRequestDto(
            entity.Id, entity.PropertyId, propertyName, entity.RequesterIdentityUserId,
            entity.FullName, entity.Email, entity.PhoneNumber, entity.RequestedRole,
            entity.BlockName, entity.UnitNumber, entity.UnitId, entity.Note,
            entity.Status, entity.RejectionReason, entity.CreatedAtUtc, entity.ReviewedAtUtc));
    }

    private static string MaskEmail(string email)
    {
        var at = email.IndexOf('@');
        return at <= 1 ? "***" : $"{email[0]}***{email[at..]}";
    }
}
