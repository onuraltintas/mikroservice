using Microsoft.EntityFrameworkCore;
using SiteManagement.Application;
using SiteManagement.Application.Charges;
using SiteManagement.Application.GeneralMeetings;
using SiteManagement.Domain;
using SiteManagement.Infrastructure.Notifications;

namespace SiteManagement.Infrastructure.GeneralMeetings;

public sealed partial class GeneralMeetingOperations
{
    private const string TokenAlphabet = "abcdefghijkmnopqrstuvwxyzABCDEFGHJKLMNPQRSTUVWXYZ23456789";

    public static string ResidentLink(Guid meetingId) => $"/panel/genel-kurul/{meetingId}";

    /// <summary>
    /// Sends the call to today's owners (and tenants when asked). It is mandatory: a muted "duyuru" setting does not stop it.
    /// "No contact" people and people with no address are recorded as skipped, so the delivery list shows them for hand delivery.
    /// People without an account get a personal link (only its hash is kept) valid for three months after the meeting.
    /// </summary>
    public async Task<SendCallResult?> SendCallAsync(Guid propertyId, Guid id, SendCallRequest request, CancellationToken ct)
    {
        var m = await db.GeneralMeetings.FirstOrDefaultAsync(x => x.Id == id && x.PropertyId == propertyId, ct);
        if (m is null) return null;
        if (!request.Push && !request.Email && !request.Sms)
            throw new FinanceRuleException("Meeting.Channels", "En az bir gönderim yolu seçin: bildirim, e-posta ya da SMS.");
        var today = Today;
        var people = await (from o in db.UnitOccupancies.AsNoTracking()
                            join u in db.Units.AsNoTracking() on o.UnitId equals u.Id
                            where o.PropertyId == propertyId && o.IsActive && u.IsActive && u.UnitType != UnitType.CommonArea
                                  && o.StartDate <= today && (o.EndDate == null || o.EndDate >= today)
                                  && (o.Role == OccupancyRole.Owner || (request.IncludeTenants && o.Role == OccupancyRole.Tenant))
                            select o).ToListAsync(ct);
        if (request.OnlyNew)
        {
            var reached = await db.MeetingRecipients.Where(r => r.MeetingId == id && r.SkipReason == null).Select(r => r.OccupancyId).ToListAsync(ct);
            people = people.Where(p => !reached.Contains(p.Id)).ToList();
        }
        var property = await db.Properties.AsNoTracking().FirstAsync(p => p.Id == propertyId, ct);
        var smsOn = request.Sms && NotificationOperations.SmsAllowed(property, SmsKinds.Broadcast);
        // Only as many texts as the month's allowance leaves are recorded as sent; the rest show for hand delivery.
        var smsLeft = smsOn ? property.SmsMonthlyLimit - await notifications.SmsUsedThisMonthAsync(propertyId, ct) : 0;
        var userIds = people.Where(p => p.IdentityUserId is { } u && u != Guid.Empty).Select(p => p.IdentityUserId!.Value).ToList();
        var userPhones = smsOn
            ? await db.UserProfiles.AsNoTracking().Where(p => userIds.Contains(p.IdentityUserId)).ToDictionaryAsync(p => p.IdentityUserId, p => p.PhoneNumber, ct)
            : [];
        var expires = (m.SecondAt ?? m.FirstAt).AddMonths(3);
        var users = new List<Guid>();
        var contacts = new List<Guid>();
        var links = new Dictionary<Guid, string>();
        int app = 0, email = 0, sms = 0, skipped = 0;
        foreach (var o in people)
        {
            var row = new MeetingRecipient
            {
                Id = Guid.NewGuid(), MeetingId = id, UnitId = o.UnitId, OccupancyId = o.Id, UserId = o.IdentityUserId, Role = o.Role,
                Name = o.FullName.Length > 300 ? o.FullName[..300] : o.FullName, SentAtUtc = Now
            };
            var channels = new List<string>();
            if (o.NoContact) row.SkipReason = "no-contact";
            else if (o.IdentityUserId is { } user && user != Guid.Empty)
            {
                users.Add(user);
                if (request.Push) channels.Add("app");
                if (request.Email) channels.Add("email");
                if (smsOn && smsLeft > 0 && NotificationOperations.SmsPhone(userPhones.GetValueOrDefault(user)) is not null) { channels.Add("sms"); smsLeft--; }
            }
            else
            {
                var hasEmail = (request.Email || request.Push) && o.Email is { Length: > 3 } e && e.Contains('@');
                var phone = smsOn && NotificationOperations.SmsPhone(o.PhoneNumber) is not null;
                var hasPhone = phone && smsLeft > 0;
                if (hasPhone) smsLeft--;
                if (!hasEmail && !hasPhone) row.SkipReason = phone ? "sms-limit" : "no-address";
                else
                {
                    var token = new string(System.Security.Cryptography.RandomNumberGenerator.GetItems<char>(TokenAlphabet, 12));
                    row.TokenHash = NotificationOperations.HashToken(token);
                    row.TokenExpiresAtUtc = expires;
                    links[o.Id] = "/gk/" + token;
                    contacts.Add(o.Id);
                    if (hasEmail) channels.Add("email");
                    if (hasPhone) channels.Add("sms");
                }
            }
            row.Channels = string.Join(",", channels);
            if (row.SkipReason is not null) skipped++;
            if (channels.Contains("app")) app++;
            if (channels.Contains("email")) email++;
            if (channels.Contains("sms")) sms++;
            db.MeetingRecipients.Add(row);
        }
        if (m.Status == MeetingStatus.Draft) m.Status = MeetingStatus.Called;
        m.CalledAtUtc ??= Now;
        m.UpdatedAtUtc = Now;
        await db.SaveChangesAsync(ct);
        if (users.Count > 0 || contacts.Count > 0)
            await notifications.NotifyAsync(new NotificationRequest(propertyId, users, NotificationCategories.Announcement, "Genel kurul çağrısı", CallMessage(m),
                ResidentLink(id), Push: request.Push, Email: request.Email, Mandatory: true, ActionText: "Çağrıyı gör",
                SmsKind: request.Sms ? SmsKinds.Broadcast : null, Contacts: contacts, ContactLinks: links), ct);
        return new SendCallResult(app, email, sms, skipped);
    }

    public static string CallMessage(GeneralMeeting m)
    {
        var text = $"{MeetingTexts.KindText(m.Kind)} genel kurul {Local(m.FirstAt):dd.MM.yyyy HH:mm}, {m.FirstPlace}.";
        if (m.SecondAt is { } second)
            text += $"\nÇoğunluk sağlanamazsa: {Local(second):dd.MM.yyyy HH:mm}, {m.SecondPlace ?? m.FirstPlace}.";
        return text;
    }

    public async Task<IReadOnlyList<RecipientDto>?> RecipientsAsync(Guid propertyId, Guid id, CancellationToken ct)
    {
        if (!await db.GeneralMeetings.AnyAsync(x => x.Id == id && x.PropertyId == propertyId, ct)) return null;
        var rows = await (from r in db.MeetingRecipients.AsNoTracking()
                          join u in db.Units.AsNoTracking() on r.UnitId equals u.Id
                          join b in db.Blocks.AsNoTracking() on u.BlockId equals b.Id
                          where r.MeetingId == id
                          select new { r, Block = b.Name, u.UnitNumber }).ToListAsync(ct);
        return rows.OrderBy(x => x.Block, NaturalComparer.Instance).ThenBy(x => x.UnitNumber, NaturalComparer.Instance).ThenBy(x => x.r.SentAtUtc)
            .Select(x => new RecipientDto(x.r.UnitId, x.Block, x.UnitNumber, x.r.Name, x.r.Role == OccupancyRole.Tenant ? "Kiracı" : "Kat maliki",
                x.r.Channels, x.r.SkipReason, x.r.SentAtUtc)).ToList();
    }

    public async Task<IReadOnlyList<DeliveryDto>?> DeliveriesAsync(Guid propertyId, Guid id, CancellationToken ct)
    {
        if (!await db.GeneralMeetings.AnyAsync(x => x.Id == id && x.PropertyId == propertyId, ct)) return null;
        return await db.MeetingDeliveries.AsNoTracking().Where(d => d.MeetingId == id).Select(d => new DeliveryDto(d.UnitId, d.DeliveredOn, d.ReceivedBy)).ToListAsync(ct);
    }

    /// <summary>Records (or with both fields empty, removes) a call handed over in person.</summary>
    public async Task<IReadOnlyList<DeliveryDto>?> SaveDeliveryAsync(Guid propertyId, Guid id, SaveDeliveryRequest request, CancellationToken ct)
    {
        if (!await db.GeneralMeetings.AnyAsync(x => x.Id == id && x.PropertyId == propertyId, ct)) return null;
        if (!await db.Units.AnyAsync(u => u.Id == request.UnitId && u.PropertyId == propertyId, ct))
            throw new FinanceRuleException("Meeting.Unit", "Daire bu sitede bulunamadı.");
        var row = await db.MeetingDeliveries.FirstOrDefaultAsync(d => d.MeetingId == id && d.UnitId == request.UnitId, ct);
        var receivedBy = Trim(request.ReceivedBy, 300);
        if (request.DeliveredOn is null && receivedBy is null)
        {
            if (row is not null) db.MeetingDeliveries.Remove(row);
        }
        else
        {
            if (row is null)
                db.MeetingDeliveries.Add(row = new MeetingDelivery { Id = Guid.NewGuid(), MeetingId = id, UnitId = request.UnitId });
            row.DeliveredOn = request.DeliveredOn;
            row.ReceivedBy = receivedBy;
        }
        await db.SaveChangesAsync(ct);
        return await DeliveriesAsync(propertyId, id, ct);
    }

    private async Task<GeneralMeeting?> ByTokenAsync(string token, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(token) || token.Length > 40) return null;
        var hash = NotificationOperations.HashToken(token.Trim());
        var row = await db.MeetingRecipients.AsNoTracking().FirstOrDefaultAsync(r => r.TokenHash == hash, ct);
        if (row is null || row.TokenExpiresAtUtc is not { } until || until < Now) return null;
        return await db.GeneralMeetings.AsNoTracking().FirstOrDefaultAsync(m => m.Id == row.MeetingId, ct);
    }

    /// <summary>What the personal link shows: the meeting and its agenda, nothing about any person.</summary>
    public async Task<PublicCallDto?> PublicCallAsync(string token, CancellationToken ct)
    {
        if (await ByTokenAsync(token, ct) is not { } m) return null;
        var siteName = await db.Properties.AsNoTracking().Where(p => p.Id == m.PropertyId).Select(p => p.Name).FirstAsync(ct);
        var agenda = await db.MeetingAgendaItems.AsNoTracking().Where(i => i.MeetingId == m.Id).OrderBy(i => i.Order).Select(i => i.Title).ToListAsync(ct);
        return new PublicCallDto(siteName, m.Kind, m.FirstAt, m.FirstPlace, m.SecondAt, m.SecondPlace, agenda);
    }

    public async Task<byte[]?> PublicCallPdfAsync(string token, CancellationToken ct) =>
        await ByTokenAsync(token, ct) is { } m && await CallPackAsync(m.PropertyId, m.Id, ct) is { } pack ? GeneralMeetingPdf.Call(pack) : null;
}
