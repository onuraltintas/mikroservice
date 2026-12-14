using Microsoft.EntityFrameworkCore;
using SiteManagement.Domain;

namespace SiteManagement.Infrastructure;

public sealed record AccountErasureResult(
    bool ProfileAnonymized,
    int AnonymizedOccupancies,
    int DeactivatedMemberships,
    int PreservedLedgerEntries);

public interface ISiteManagementAccountErasureService
{
    /// <summary>
    /// KVKK Unutulma Hakkı: Kullanıcının kişisel verilerini (ad, telefon, e-posta) anonimleştirir,
    /// üyeliklerini kapatır; ancak KMK ve vergi mevzuatı gereği değiştirilemez finansal defter
    /// (LedgerEntry) tutar bütünlüğünü korur.
    /// </summary>
    Task<AccountErasureResult> AnonymizeUserAsync(Guid identityUserId, CancellationToken ct);
}

public sealed class SiteManagementAccountErasureService(
    SiteManagementDbContext db,
    TimeProvider timeProvider) : ISiteManagementAccountErasureService
{
    public async Task<AccountErasureResult> AnonymizeUserAsync(Guid identityUserId, CancellationToken ct)
    {
        var now = timeProvider.GetUtcNow();
        var profile = await db.UserProfiles.FirstOrDefaultAsync(x => x.IdentityUserId == identityUserId, ct);
        var profileAnonymized = false;
        if (profile is not null)
        {
            profile.FullName = "Anonim Kullanıcı";
            profile.Email = null;
            profile.PhoneNumber = null;
            profile.UpdatedAtUtc = now;
            profileAnonymized = true;
        }

        var occupancies = await db.UnitOccupancies.Where(x => x.IdentityUserId == identityUserId).ToListAsync(ct);
        foreach (var occ in occupancies)
        {
            occ.FullName = "Anonim Sakin";
            occ.Email = null;
            occ.PhoneNumber = null;
            occ.IdentityUserId = null;
            occ.IsActive = false;
            occ.EndDate ??= DateOnly.FromDateTime(now.UtcDateTime);
        }

        // 14.12.2026: the masked addresses in the message log and the person's payment links go too.
        var occIds = occupancies.Select(o => o.Id).ToList();
        foreach (var log in await db.MessageLogs.Where(m => m.UserId == identityUserId || (m.OccupancyId != null && occIds.Contains(m.OccupancyId.Value))).ToListAsync(ct))
            log.Recipient = "";
        db.PaymentLinks.RemoveRange(await db.PaymentLinks.Where(l => occIds.Contains(l.OccupancyId)).ToListAsync(ct));

        var memberships = await db.PropertyMemberships.Where(x => x.IdentityUserId == identityUserId && x.IsActive).ToListAsync(ct);
        foreach (var m in memberships)
            m.IsActive = false;

        var preservedLedger = await db.LedgerEntries.CountAsync(x => x.CreatedByUserId == identityUserId, ct);

        db.AuditLogEntries.Add(new AuditLogEntry
        {
            Id = Guid.NewGuid(),
            ActorUserId = identityUserId,
            Action = "KvkkAccountAnonymized",
            EntityType = nameof(SiteUserProfile),
            EntityId = identityUserId.ToString(),
            CreatedAtUtc = now
        });

        await db.SaveChangesAsync(ct);
        return new AccountErasureResult(profileAnonymized, occupancies.Count, memberships.Count, preservedLedger);
    }
}
