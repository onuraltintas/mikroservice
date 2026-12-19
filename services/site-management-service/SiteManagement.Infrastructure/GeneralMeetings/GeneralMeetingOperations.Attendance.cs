using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SiteManagement.Application.Charges;
using SiteManagement.Application.GeneralMeetings;
using SiteManagement.Domain;

namespace SiteManagement.Infrastructure.GeneralMeetings;

public sealed partial class GeneralMeetingOperations
{
    /// <summary>The site's owners today, one row per unit, common areas left out.</summary>
    public async Task<IReadOnlyList<RosterRow>> CurrentRosterAsync(Guid propertyId, CancellationToken ct)
    {
        var today = Today;
        var owners = await (from o in db.UnitOccupancies.AsNoTracking()
                            join u in db.Units.AsNoTracking() on o.UnitId equals u.Id
                            join b in db.Blocks.AsNoTracking() on u.BlockId equals b.Id
                            where o.PropertyId == propertyId && o.IsActive && o.Role == OccupancyRole.Owner && u.IsActive
                                  && o.StartDate <= today && (o.EndDate == null || o.EndDate >= today)
                            orderby o.StartDate
                            select new OwnerInput(u.Id, b.Name, u.UnitNumber, u.UnitType, u.LandShareRatio, o.Id, o.FullName, o.PhoneNumber, o.IdentityUserId))
            .ToListAsync(ct);
        return MeetingMath.Roster(owners);
    }

    /// <summary>
    /// The attendance rows, one per unit. Until someone is marked present they follow today's owners (a row keeps its id),
    /// so opening the screen early does not freeze a list that a sale later changes; once attendance is marked they are a snapshot.
    /// </summary>
    private async Task<List<MeetingAttendee>> AttendeesAsync(GeneralMeeting m, CancellationToken ct)
    {
        var rows = await db.MeetingAttendees.Where(a => a.MeetingId == m.Id).ToListAsync(ct);
        if (rows.Any(r => r.Presence != Presence.Absent)) return Sort(rows);
        var roster = await CurrentRosterAsync(m.PropertyId, ct);
        var byUnit = rows.ToDictionary(r => r.UnitId);
        foreach (var r in roster)
        {
            if (!byUnit.TryGetValue(r.UnitId, out var a))
            {
                a = new MeetingAttendee { Id = Guid.NewGuid(), MeetingId = m.Id, UnitId = r.UnitId };
                db.MeetingAttendees.Add(a);
                rows.Add(a);
            }
            (a.Block, a.UnitNumber, a.OwnerNames, a.LandShare) = (r.Block, r.UnitNumber, r.OwnerNames, r.LandShare);
            a.OccupancyIdsJson = JsonSerializer.Serialize(r.OccupancyIds);
            a.PersonKeysJson = JsonSerializer.Serialize(r.PersonKeys);
        }
        var keep = roster.Select(r => r.UnitId).ToHashSet();
        var gone = rows.Where(a => !keep.Contains(a.UnitId)).ToList();
        if (gone.Count > 0)
        {
            var goneIds = gone.Select(a => a.Id).ToList();
            var voted = await db.MeetingVotes.Where(v => goneIds.Contains(v.AttendeeId)).Select(v => v.AttendeeId).Distinct().ToListAsync(ct);
            foreach (var a in gone.Where(a => !voted.Contains(a.Id))) { db.MeetingAttendees.Remove(a); rows.Remove(a); }
        }
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateException)
        {
            // Two screens opened the list at the same moment; the other one saved it first.
            db.ChangeTracker.Clear();
            db.Attach(m);
            rows = await db.MeetingAttendees.Where(a => a.MeetingId == m.Id).ToListAsync(ct);
        }
        return Sort(rows);
    }

    private static List<MeetingAttendee> Sort(List<MeetingAttendee> rows) =>
        rows.OrderBy(r => r.Block, Application.NaturalComparer.Instance).ThenBy(r => r.UnitNumber, Application.NaturalComparer.Instance).ToList();

    private static RosterRow AsRoster(MeetingAttendee a) =>
        new(a.UnitId, a.Block, a.UnitNumber, a.LandShare, FromJson<Guid>(a.OccupancyIdsJson), a.OwnerNames, FromJson<string>(a.PersonKeysJson));

    private static AttendanceDto Attendance(List<MeetingAttendee> rows)
    {
        var roster = rows.Select(AsRoster).ToList();
        var show = MeetingMath.ShowLandShare(roster);
        var present = rows.Where(r => r.Presence != Presence.Absent).Select(r => r.UnitId).ToHashSet();
        return new AttendanceDto(
            rows.Select(r => new AttendeeDto(r.Id, r.UnitId, r.Block, r.UnitNumber, r.OwnerNames, show ? r.LandShare : null, r.Presence, r.ProxyName)).ToList(),
            MeetingMath.Quorum(roster, present), show, present.Count > 0);
    }

    public async Task<AttendanceDto?> GetAttendanceAsync(Guid propertyId, Guid id, CancellationToken ct)
    {
        var m = await db.GeneralMeetings.FirstOrDefaultAsync(x => x.Id == id && x.PropertyId == propertyId, ct);
        return m is null ? null : Attendance(await AttendeesAsync(m, ct));
    }

    public async Task<AttendanceDto?> SetPresenceAsync(Guid propertyId, Guid id, SetPresenceRequest request, CancellationToken ct)
    {
        var m = await db.GeneralMeetings.FirstOrDefaultAsync(x => x.Id == id && x.PropertyId == propertyId, ct);
        if (m is null) return null;
        var rows = await AttendeesAsync(m, ct);
        foreach (var item in request.Items ?? [])
        {
            var row = rows.FirstOrDefault(r => r.Id == item.AttendeeId)
                ?? throw new FinanceRuleException("Meeting.Attendee", "Katılım listesinde olmayan bir daire seçildi.");
            row.Presence = Enum.IsDefined(item.Presence) ? item.Presence : Presence.Absent;
            row.ProxyName = row.Presence == Presence.ByProxy ? Trim(item.ProxyName, 300) : null;
        }
        m.UpdatedAtUtc = Now;
        await db.SaveChangesAsync(ct);
        return Attendance(rows);
    }

    public async Task<IReadOnlyList<DecisionDto>?> GetDecisionsAsync(Guid propertyId, Guid id, CancellationToken ct)
    {
        var m = await db.GeneralMeetings.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id && x.PropertyId == propertyId, ct);
        return m is null ? null : await DecisionsAsync(m, ct);
    }

    /// <summary>
    /// With attendance marked, each item that was voted is voted per person: every present unit is "yes" unless a vote says
    /// otherwise; an item saved with no votes at all (opening, closing) shows no result.
    /// Without attendance the typed totals are used. The typed totals are kept, so clearing attendance brings them back.
    /// </summary>
    private async Task<IReadOnlyList<DecisionDto>> DecisionsAsync(GeneralMeeting m, CancellationToken ct)
    {
        var items = await db.MeetingAgendaItems.AsNoTracking().Where(i => i.MeetingId == m.Id).OrderBy(i => i.Order).ToListAsync(ct);
        var attendees = Sort(await db.MeetingAttendees.AsNoTracking().Where(a => a.MeetingId == m.Id).ToListAsync(ct));
        var present = attendees.Where(a => a.Presence != Presence.Absent).ToList();
        var votes = await db.MeetingVotes.AsNoTracking().Where(v => v.MeetingId == m.Id).ToListAsync(ct);
        var show = MeetingMath.ShowLandShare(attendees.Select(AsRoster));
        var shareTotal = show ? attendees.Sum(a => a.LandShare) : (decimal?)null;
        var result = new List<DecisionDto>();
        foreach (var i in items)
        {
            if (present.Count == 0)
            {
                var mode = i.YesCount + i.NoCount + i.AbstainCount > 0 ? VoteMode.Totals : VoteMode.None;
                result.Add(new DecisionDto(new AgendaItemDto(i.Id, i.Order, i.Title, i.DecisionText, mode, i.YesCount, i.NoCount, i.AbstainCount),
                    MeetingMath.Result(i.YesCount, i.NoCount, i.AbstainCount, null, null), [], [], new Dictionary<Guid, VoteChoice>()));
                continue;
            }
            if (i.VoteMode == VoteMode.Totals)
            {
                // Typed totals stay until a per-person vote is saved for the item.
                result.Add(new DecisionDto(new AgendaItemDto(i.Id, i.Order, i.Title, i.DecisionText, VoteMode.Totals, i.YesCount, i.NoCount, i.AbstainCount),
                    MeetingMath.Result(i.YesCount, i.NoCount, i.AbstainCount, null, null), [], [], new Dictionary<Guid, VoteChoice>()));
                continue;
            }
            if (i.VoteMode == VoteMode.None)
            {
                // Not voted yet (opening, wishes, closing): no result is printed for it.
                result.Add(new DecisionDto(new AgendaItemDto(i.Id, i.Order, i.Title, i.DecisionText, VoteMode.None, 0, 0, 0),
                    MeetingMath.Result(0, 0, 0, null, null), [], [], new Dictionary<Guid, VoteChoice>()));
                continue;
            }
            var choices = present.ToDictionary(a => a.Id, a => votes.FirstOrDefault(v => v.AgendaItemId == i.Id && v.AttendeeId == a.Id)?.Choice ?? VoteChoice.Yes);
            // A person counts once (an owner of two flats votes once, each co-owner of one flat counts); their first flat's choice is used.
            var byPerson = new Dictionary<string, VoteChoice>();
            foreach (var a in present)
                foreach (var key in FromJson<string>(a.PersonKeysJson)) byPerson.TryAdd(key, choices[a.Id]);
            int Count(VoteChoice c) => byPerson.Count(x => x.Value == c);
            var yesShare = show ? present.Where(a => choices[a.Id] == VoteChoice.Yes).Sum(a => a.LandShare) : (decimal?)null;
            var names = (VoteChoice c) => present.Where(a => choices[a.Id] == c).Select(a => a.OwnerNames).ToList();
            var (yes, no, abstain) = (Count(VoteChoice.Yes), Count(VoteChoice.No), Count(VoteChoice.Abstain));
            result.Add(new DecisionDto(new AgendaItemDto(i.Id, i.Order, i.Title, i.DecisionText, VoteMode.PerPerson, yes, no, abstain),
                MeetingMath.Result(yes, no, abstain, yesShare, shareTotal), names(VoteChoice.No), names(VoteChoice.Abstain), choices));
        }
        return result;
    }

    public async Task<IReadOnlyList<DecisionDto>?> SaveDecisionAsync(Guid propertyId, Guid id, Guid itemId, SaveDecisionRequest request, CancellationToken ct)
    {
        var m = await db.GeneralMeetings.FirstOrDefaultAsync(x => x.Id == id && x.PropertyId == propertyId, ct);
        var item = m is null ? null : await db.MeetingAgendaItems.FirstOrDefaultAsync(i => i.Id == itemId && i.MeetingId == id, ct);
        if (m is null || item is null) return null;
        item.DecisionText = Trim(request.DecisionText, 4000);
        if (request.Yes is { } || request.No is { } || request.Abstain is { })
        {
            if (request.Yes < 0 || request.No < 0 || request.Abstain < 0)
                throw new FinanceRuleException("Meeting.Votes", "Oy sayıları sıfırdan küçük olamaz.");
            (item.YesCount, item.NoCount, item.AbstainCount) = (request.Yes ?? 0, request.No ?? 0, request.Abstain ?? 0);
            item.VoteMode = VoteMode.Totals;
        }
        if (request.Votes is { } list)
        {
            var attendeeIds = await db.MeetingAttendees.Where(a => a.MeetingId == id && a.Presence != Presence.Absent).Select(a => a.Id).ToListAsync(ct);
            var existing = await db.MeetingVotes.Where(v => v.AgendaItemId == itemId).ToListAsync(ct);
            foreach (var v in list)
            {
                if (!attendeeIds.Contains(v.AttendeeId))
                    throw new FinanceRuleException("Meeting.Voter", "Yalnızca toplantıda bulunan ya da vekille temsil edilen daireler oy kullanabilir.");
                var row = existing.FirstOrDefault(x => x.AttendeeId == v.AttendeeId);
                if (row is null)
                    db.MeetingVotes.Add(new MeetingVote { Id = Guid.NewGuid(), MeetingId = id, AgendaItemId = itemId, AttendeeId = v.AttendeeId, Choice = v.Choice });
                else row.Choice = v.Choice;
            }
            item.VoteMode = VoteMode.PerPerson;
        }
        m.UpdatedAtUtc = Now;
        await db.SaveChangesAsync(ct);
        return await DecisionsAsync(m, ct);
    }
}
