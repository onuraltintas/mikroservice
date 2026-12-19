using Microsoft.EntityFrameworkCore;
using SiteManagement.Application.GeneralMeetings;
using SiteManagement.Domain;

namespace SiteManagement.Infrastructure.GeneralMeetings;

public sealed partial class GeneralMeetingOperations
{
    private async Task<(GeneralMeeting Meeting, MeetingDto Dto, string SiteName, string? Address)?> LoadAsync(Guid propertyId, Guid id, CancellationToken ct)
    {
        var m = await db.GeneralMeetings.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id && x.PropertyId == propertyId, ct);
        if (m is null) return null;
        var site = await db.Properties.AsNoTracking().Where(p => p.Id == propertyId).Select(p => new { p.Name, p.Address, p.District, p.City }).FirstAsync(ct);
        var address = string.Join(", ", new[] { site.Address, site.District, site.City }.Where(x => !string.IsNullOrWhiteSpace(x)));
        return (m, await ToDtoAsync(m, ct), site.Name, address.Length == 0 ? null : address);
    }

    /// <summary>The attendance rows if attendance was opened; otherwise today's owners, all absent, without saving anything.</summary>
    private async Task<List<MeetingAttendee>> AttendeesOrRosterAsync(GeneralMeeting m, CancellationToken ct)
    {
        var rows = await db.MeetingAttendees.AsNoTracking().Where(a => a.MeetingId == m.Id).ToListAsync(ct);
        if (rows.Any(a => a.Presence != Presence.Absent)) return Sort(rows); // frozen once attendance is marked
        return (await CurrentRosterAsync(m.PropertyId, ct)).Select(r => new MeetingAttendee
        {
            Id = Guid.Empty, MeetingId = m.Id, UnitId = r.UnitId, Block = r.Block, UnitNumber = r.UnitNumber, OwnerNames = r.OwnerNames, LandShare = r.LandShare,
            OccupancyIdsJson = System.Text.Json.JsonSerializer.Serialize(r.OccupancyIds), PersonKeysJson = System.Text.Json.JsonSerializer.Serialize(r.PersonKeys)
        }).ToList();
    }

    private static List<HazirunRow> HazirunRows(IEnumerable<MeetingAttendee> rows, bool show) =>
        rows.Select((a, n) => new HazirunRow(n + 1, a.UnitId, a.Block, a.UnitNumber, a.OwnerNames, show ? a.LandShare : null,
            a.Presence == Presence.ByProxy ? a.ProxyName : null)).ToList();

    public async Task<CallPack?> CallPackAsync(Guid propertyId, Guid id, CancellationToken ct)
    {
        if (await LoadAsync(propertyId, id, ct) is not { } x) return null;
        var managerName = await (from mem in db.PropertyMemberships.AsNoTracking()
                                 join p in db.UserProfiles.AsNoTracking() on mem.IdentityUserId equals p.IdentityUserId
                                 where mem.PropertyId == propertyId && mem.IsActive && mem.Role == PropertyRole.PropertyManager
                                 orderby mem.CreatedAtUtc
                                 select p.FullName).FirstOrDefaultAsync(ct);
        return new CallPack(x.SiteName, x.Address, x.Dto, string.IsNullOrWhiteSpace(managerName) ? null : managerName, Today);
    }

    public async Task<DeliveryPack?> DeliveryPackAsync(Guid propertyId, Guid id, CancellationToken ct)
    {
        if (await LoadAsync(propertyId, id, ct) is not { } x) return null;
        var roster = await CurrentRosterAsync(propertyId, ct);
        var sent = await db.MeetingRecipients.AsNoTracking().Where(r => r.MeetingId == id && r.Role == OccupancyRole.Owner).ToListAsync(ct);
        var hand = await db.MeetingDeliveries.AsNoTracking().Where(d => d.MeetingId == id).ToListAsync(ct);
        var rows = roster.Select((r, n) =>
        {
            // Only today's owners count: a call that reached a former owner does not cover the new one.
            var mine = sent.Where(s => r.OccupancyIds.Contains(s.OccupancyId)).ToList();
            var reached = mine.Where(s => s.SkipReason is null).ToList();
            var all = r.OccupancyIds.All(o => reached.Any(s => s.OccupancyId == o));
            var platform = reached.Count == 0 ? (mine.Count > 0 ? "Ulaşılamadı" : "—")
                : all ? "Gönderildi " + Local(reached.Min(s => s.SentAtUtc)).ToString("dd.MM") : "Kısmen";
            var d = hand.FirstOrDefault(h => h.UnitId == r.UnitId);
            return new DeliveryRow(n + 1, r.UnitId, r.Block, r.UnitNumber, r.OwnerNames, platform, d?.DeliveredOn?.ToString("dd.MM.yyyy"), d?.ReceivedBy);
        }).ToList();
        return new DeliveryPack(x.SiteName, x.Dto, rows);
    }

    public async Task<HazirunPack?> HazirunPackAsync(Guid propertyId, Guid id, CancellationToken ct)
    {
        if (await LoadAsync(propertyId, id, ct) is not { } x) return null;
        var rows = await AttendeesOrRosterAsync(x.Meeting, ct);
        var show = MeetingMath.ShowLandShare(rows.Select(AsRoster));
        return new HazirunPack(x.SiteName, x.Dto, HazirunRows(rows, show), show);
    }

    public async Task<MinutesPack?> MinutesPackAsync(Guid propertyId, Guid id, CancellationToken ct)
    {
        if (await LoadAsync(propertyId, id, ct) is not { } x) return null;
        var rows = await AttendeesOrRosterAsync(x.Meeting, ct);
        var attendance = Attendance(rows);
        var signers = attendance.Marked ? rows.Where(r => r.Presence != Presence.Absent) : rows;
        return new MinutesPack(x.SiteName, x.Dto, attendance, await DecisionsAsync(x.Meeting, ct), HazirunRows(signers, attendance.ShowLandShare));
    }

    /// <summary>The five documents; null when the meeting is not this site's. Unknown kinds are null too.</summary>
    public async Task<(byte[] Bytes, string FileName)?> PdfAsync(Guid propertyId, Guid id, string kind, Guid? unitId, CancellationToken ct)
    {
        switch (kind)
        {
            case "call":
                return await CallPackAsync(propertyId, id, ct) is { } call ? (GeneralMeetingPdf.Call(call), "genel-kurul-cagri.pdf") : null;
            case "delivery":
                return await DeliveryPackAsync(propertyId, id, ct) is { } delivery ? (GeneralMeetingPdf.DeliveryList(delivery), "cagri-teslim-listesi.pdf") : null;
            case "hazirun":
                return await HazirunPackAsync(propertyId, id, ct) is { } hazirun ? (GeneralMeetingPdf.Hazirun(hazirun), "hazirun-cetveli.pdf") : null;
            case "proxy":
                if (await HazirunPackAsync(propertyId, id, ct) is not { } pack) return null;
                return (GeneralMeetingPdf.Proxy(pack.SiteName, pack.Meeting, pack.Rows.FirstOrDefault(r => r.UnitId == unitId)), "vekaletname.pdf");
            case "minutes":
                return await MinutesPackAsync(propertyId, id, ct) is { } minutes ? (GeneralMeetingPdf.Minutes(minutes), "genel-kurul-tutanagi.pdf") : null;
            default:
                return null;
        }
    }
}
