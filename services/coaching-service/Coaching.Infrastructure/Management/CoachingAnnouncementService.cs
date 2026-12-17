using Coaching.Application.Interfaces;
using Coaching.Application.Profiles;
using Coaching.Domain.Entities;
using Coaching.Domain.Profiles;
using Coaching.Infrastructure.Data;
using Coaching.Infrastructure.Profiles;
using EduPlatform.Shared.Contracts.Events.Coaching;
using EduPlatform.Shared.Kernel.Exceptions;
using Microsoft.EntityFrameworkCore;

namespace Coaching.Infrastructure.Management;

public sealed record CoachingAnnouncementPublish(Guid Id, string? Title, string? Body);
public sealed record CoachingSentAnnouncement(Guid Id, string Title, string Body, DateTime SentAt, string SentByName, int RecipientCount, int ReadCount);
public sealed record CoachingSentAnnouncementPage(IReadOnlyList<CoachingSentAnnouncement> Items, int TotalCount, int PageNumber, int PageSize);
public sealed record CoachingReceivedAnnouncement(Guid Id, string InstitutionName, string Title, string Body, DateTime SentAt, bool IsNew);
public sealed record CoachingReceivedAnnouncementPage(IReadOnlyList<CoachingReceivedAnnouncement> Items, int TotalCount, int PageNumber, int PageSize);

/// <summary>
/// User decision 17.12.2026: an institution announces something to all parents of its students. Each parent gets one copy,
/// also with several children there. Announcements are removed after the same period as messages.
/// </summary>
public sealed class CoachingAnnouncementService(CoachingDbContext db, ICoachingAccountDirectory accounts, ICoachingParentDirectory parents,
    CoachingProfileStore profiles, TimeProvider clock, ICoachingEventPublisher? events = null)
{
    // One event per this many parents keeps a message, and the work of one consumer run, small.
    internal const int RecipientsPerEvent = 200;
    private const int ExcerptLength = 280;
    private const int PageLimit = 50;

    private DateTime Now => clock.GetUtcNow().UtcDateTime;

    public async Task<int> AudienceCountAsync(Guid actor, Guid institutionId, CancellationToken ct)
    {
        await profiles.RequireInstitutionManagerAsync(actor, institutionId, ct);
        return (await AudienceAsync(institutionId, ct)).Length;
    }

    public async Task<CoachingSentAnnouncement> PublishAsync(Guid actor, Guid institutionId, CoachingAnnouncementPublish request, CancellationToken ct)
    {
        await profiles.RequireInstitutionManagerAsync(actor, institutionId, ct);
        if (request.Id == Guid.Empty) throw new ArgumentException("Geçersiz duyuru.");
        if (await FindAsync(institutionId, request.Id, ct) is { } sent) return sent;
        var audience = await AudienceAsync(institutionId, ct);
        if (audience.Length == 0) throw new ArgumentException("Henüz bağlı veli yok; duyuru gönderilmedi.");
        var announcement = CoachingAnnouncement.Create(request.Id, institutionId, actor, request.Title, request.Body, audience.Length, Now);
        db.Add(announcement);
        db.AddRange(audience.Select(x => CoachingAnnouncementRecipient.Create(announcement.Id, x)));
        if (events is not null)
        {
            var institution = await InstitutionNameAsync(institutionId, ct);
            var excerpt = announcement.Body.Length <= ExcerptLength ? announcement.Body : announcement.Body[..(ExcerptLength - 3)].TrimEnd() + "...";
            foreach (var batch in audience.Chunk(RecipientsPerEvent))
                await events.PublishAsync(new CoachingAnnouncementPublishedEvent(Guid.NewGuid(), announcement.Id, institution, announcement.Title, excerpt, batch), ct);
        }
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateException)
        {
            // The same request arrived twice at once: the key keeps one, and its events were rolled back with the other.
            db.ChangeTracker.Clear();
            if (await FindAsync(institutionId, request.Id, ct) is { } existing) return existing;
            throw;
        }
        return (await FindAsync(institutionId, request.Id, ct))!;
    }

    public async Task<CoachingSentAnnouncementPage> ListSentAsync(Guid actor, Guid institutionId, int pageNumber, int pageSize, CancellationToken ct)
    {
        await profiles.RequireInstitutionManagerAsync(actor, institutionId, ct);
        (pageNumber, pageSize) = (Math.Max(1, pageNumber), Math.Clamp(pageSize, 1, PageLimit));
        var query = db.Set<CoachingAnnouncement>().AsNoTracking().Where(x => x.InstitutionId == institutionId);
        var total = await query.CountAsync(ct);
        var page = await query.OrderByDescending(x => x.SentAt).ThenBy(x => x.Id).Skip((pageNumber - 1) * pageSize).Take(pageSize).ToListAsync(ct);
        return new(await SentAsync(page, ct), total, pageNumber, pageSize);
    }

    /// <summary>The announcements this parent received, newest first. Seeing a page of them reads them.</summary>
    public async Task<CoachingReceivedAnnouncementPage> ListReceivedAsync(Guid actor, int pageNumber, int pageSize, CancellationToken ct)
    {
        if ((await accounts.GetAccountsAsync([actor], ct)).SingleOrDefault(x => x.UserId == actor)?.IsEligible("Parent") != true)
            throw new BusinessRuleException("Authorization.Forbidden", "Duyurular için aktif bir veli hesabı gereklidir.");
        (pageNumber, pageSize) = (Math.Max(1, pageNumber), Math.Clamp(pageSize, 1, PageLimit));
        var query = from receipt in db.Set<CoachingAnnouncementRecipient>()
                    join announcement in db.Set<CoachingAnnouncement>() on receipt.AnnouncementId equals announcement.Id
                    where receipt.ParentUserId == actor
                    select new { Receipt = receipt, Announcement = announcement };
        var total = await query.CountAsync(ct);
        var rows = await query.OrderByDescending(x => x.Announcement.SentAt).ThenBy(x => x.Announcement.Id)
            .Skip((pageNumber - 1) * pageSize).Take(pageSize).ToListAsync(ct);
        var names = new Dictionary<Guid, string>();
        foreach (var id in rows.Select(x => x.Announcement.InstitutionId).Distinct()) names[id] = await InstitutionNameAsync(id, ct);
        var items = rows.Select(x => new CoachingReceivedAnnouncement(x.Announcement.Id, names[x.Announcement.InstitutionId], x.Announcement.Title,
            x.Announcement.Body, x.Announcement.SentAt, x.Receipt.ReadAt is null)).ToArray();
        foreach (var row in rows) row.Receipt.MarkRead(Now);
        await db.SaveChangesAsync(ct);
        return new(items, total, pageNumber, pageSize);
    }

    public async Task<int> CleanupAsync(CancellationToken ct)
    {
        var before = Now.AddDays(-CoachingMessagingService.RetentionDays);
        var expired = await db.Set<CoachingAnnouncement>().Where(x => x.SentAt < before).OrderBy(x => x.SentAt).Take(50).ToListAsync(ct);
        if (expired.Count == 0) return 0;
        var ids = expired.Select(x => x.Id).ToList();
        db.RemoveRange(await db.Set<CoachingAnnouncementRecipient>().Where(x => ids.Contains(x.AnnouncementId)).ToListAsync(ct));
        db.RemoveRange(expired);
        await db.SaveChangesAsync(ct);
        return expired.Count;
    }

    private async Task<Guid[]> AudienceAsync(Guid institutionId, CancellationToken ct)
    {
        var students = await db.CoachingInstitutionMemberships.AsNoTracking()
            .Where(x => x.InstitutionId == institutionId && x.Role == CoachingMemberRole.Student && x.IsActive).Select(x => x.UserId).ToListAsync(ct);
        if (students.Count == 0) return [];
        var linked = (await parents.GetParentLinksAsync(students, null, ct)).Select(x => x.ParentUserId).Distinct().ToArray();
        return linked.Length == 0 ? [] : (await accounts.GetAccountsAsync(linked, ct)).Where(x => x.IsEligible("Parent")).Select(x => x.UserId).Distinct().ToArray();
    }

    private async Task<CoachingSentAnnouncement?> FindAsync(Guid institutionId, Guid id, CancellationToken ct) =>
        (await SentAsync(await db.Set<CoachingAnnouncement>().AsNoTracking().Where(x => x.Id == id && x.InstitutionId == institutionId).ToListAsync(ct), ct)).SingleOrDefault();

    private async Task<CoachingSentAnnouncement[]> SentAsync(IReadOnlyList<CoachingAnnouncement> rows, CancellationToken ct)
    {
        if (rows.Count == 0) return [];
        var ids = rows.Select(x => x.Id).ToList();
        var read = await db.Set<CoachingAnnouncementRecipient>().AsNoTracking().Where(x => ids.Contains(x.AnnouncementId) && x.ReadAt != null)
            .GroupBy(x => x.AnnouncementId).Select(x => new { x.Key, Count = x.Count() }).ToDictionaryAsync(x => x.Key, x => x.Count, ct);
        var senders = (await accounts.GetAccountsAsync(rows.Select(x => x.SentByUserId).Distinct().ToArray(), ct))
            .ToDictionary(x => x.UserId, x => $"{x.FirstName} {x.LastName}".Trim());
        return rows.Select(x => new CoachingSentAnnouncement(x.Id, x.Title, x.Body, x.SentAt, senders.GetValueOrDefault(x.SentByUserId) ?? "Kurum yönetimi",
            x.RecipientCount, read.GetValueOrDefault(x.Id))).ToArray();
    }

    private async Task<string> InstitutionNameAsync(Guid id, CancellationToken ct) =>
        await accounts.InstitutionNameAsync(id, ct) is { Length: > 0 } name ? name : "Kurum yönetimi";
}
