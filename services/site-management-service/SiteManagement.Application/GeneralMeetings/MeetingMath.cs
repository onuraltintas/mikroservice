using SiteManagement.Domain;

namespace SiteManagement.Application.GeneralMeetings;

/// <summary>One active owner occupancy of a unit, as read for a general assembly.</summary>
public sealed record OwnerInput(Guid UnitId, string Block, string UnitNumber, UnitType Type, decimal LandShare, Guid OccupancyId,
    string FullName, string? Phone, Guid? UserId);

/// <summary>A unit on the owners' list; a co-owned unit is one row with every owner's name and person key.</summary>
public sealed record RosterRow(Guid UnitId, string Block, string UnitNumber, decimal LandShare, IReadOnlyList<Guid> OccupancyIds,
    string OwnerNames, IReadOnlyList<string> PersonKeys);

/// <summary>Share fields are null when the site has no land shares at all.</summary>
public sealed record Quorum(int People, int PeopleTotal, decimal? Share, decimal? ShareTotal, bool PeopleMet, bool? ShareMet, int UnitsMissingShare);

public sealed record ItemResult(int Yes, int No, int Abstain, bool Accepted, decimal? YesSharePercent);

/// <summary>A present unit's vote: its owners' person keys and the choice.</summary>
public sealed record VotingUnit(IReadOnlyList<string> PersonKeys, VoteChoice Choice);

/// <summary>Dropped: votes over one owner's one-third cap.</summary>
public sealed record VoteTally(int Yes, int No, int Abstain, int Dropped);

/// <summary>A proxy who stands for more owners than the law allows.</summary>
public sealed record ProxyWarning(string Name, int Count, int Limit);

/// <summary>
/// 19.12.2026: the general assembly maths. Common areas are not owners; for the quorum a person who owns several units
/// counts once; land shares are summed per unit. Nothing here blocks a decision, it only reports.
/// 21.12.2026: votes follow KMK md. 31 (see <see cref="CountVotes"/> and <see cref="ProxyWarnings"/>).
/// </summary>
public static class MeetingMath
{
    public static IReadOnlyList<RosterRow> Roster(IEnumerable<OwnerInput> owners) =>
        owners.Where(o => o.Type != UnitType.CommonArea && !string.IsNullOrWhiteSpace(o.FullName))
            .GroupBy(o => o.UnitId)
            .Select(g =>
            {
                var first = g.First();
                return new RosterRow(first.UnitId, first.Block, first.UnitNumber, first.LandShare,
                    g.Select(o => o.OccupancyId).ToList(),
                    string.Join(" / ", g.Select(o => o.FullName.Trim())),
                    g.Select(o => PersonKey(o.UserId, o.FullName, o.Phone)).Distinct().ToList());
            })
            .OrderBy(r => r.Block, NaturalComparer.Instance)
            .ThenBy(r => r.UnitNumber, NaturalComparer.Instance)
            .ToList();

    public static string PersonKey(Guid? userId, string fullName, string? phone) =>
        userId is { } u && u != Guid.Empty
            ? "u:" + u
            : "p:" + fullName.Trim().ToLower(System.Globalization.CultureInfo.GetCultureInfo("tr-TR")) + "|" + new string((phone ?? "").Where(char.IsDigit).ToArray());

    public static bool ShowLandShare(IEnumerable<RosterRow> rows) => rows.Any(r => r.LandShare > 0);

    public static Quorum Quorum(IReadOnlyList<RosterRow> rows, IReadOnlySet<Guid> presentUnitIds)
    {
        var total = rows.SelectMany(r => r.PersonKeys).Distinct().Count();
        var present = rows.Where(r => presentUnitIds.Contains(r.UnitId)).SelectMany(r => r.PersonKeys).Distinct().Count();
        if (!ShowLandShare(rows))
            return new Quorum(present, total, null, null, present * 2 > total, null, 0);
        var shareTotal = rows.Sum(r => r.LandShare);
        var share = rows.Where(r => presentUnitIds.Contains(r.UnitId)).Sum(r => r.LandShare);
        return new Quorum(present, total, share, shareTotal, present * 2 > total, share * 2 > shareTotal, rows.Count(r => r.LandShare <= 0));
    }

    /// <summary>
    /// KMK md. 31: every unit has one vote, a co-owned unit votes once, and an owner of several units has one vote per unit
    /// but never more than a third of all votes (fractions dropped; at least one). Votes over the cap are dropped in roster order.
    /// </summary>
    public static VoteTally CountVotes(IReadOnlyList<VotingUnit> present, int totalUnits)
    {
        var cap = Math.Max(1, totalUnits / 3);
        var used = new Dictionary<string, int>();
        int yes = 0, no = 0, abstain = 0, dropped = 0;
        foreach (var u in present)
        {
            if (u.PersonKeys.Count == 1)
            {
                var key = u.PersonKeys[0];
                var n = used.GetValueOrDefault(key);
                if (n >= cap) { dropped++; continue; }
                used[key] = n + 1;
            }
            switch (u.Choice)
            {
                case VoteChoice.Yes: yes++; break;
                case VoteChoice.No: no++; break;
                default: abstain++; break;
            }
        }
        return new VoteTally(yes, no, abstain, dropped);
    }

    /// <summary>
    /// KMK md. 31: one proxy may not use more than 5 % of the votes; in a site of 40 units or fewer, at most two owners.
    /// Names are compared without case or extra spaces.
    /// </summary>
    public static IReadOnlyList<ProxyWarning> ProxyWarnings(IEnumerable<string?> proxyNames, int totalUnits)
    {
        var limit = totalUnits <= 40 ? 2 : Math.Max(1, totalUnits * 5 / 100);
        var tr = System.Globalization.CultureInfo.GetCultureInfo("tr-TR");
        return proxyNames
            .Where(n => !string.IsNullOrWhiteSpace(n))
            .Select(n => string.Join(' ', n!.Split(' ', StringSplitOptions.RemoveEmptyEntries)))
            .GroupBy(n => n.ToLower(tr))
            .Where(g => g.Count() > limit)
            .Select(g => new ProxyWarning(g.First(), g.Count(), limit))
            .ToList();
    }

    public static ItemResult Result(int yes, int no, int abstain, decimal? yesShare, decimal? shareTotal) =>
        new(yes, no, abstain, yes > no, yesShare is { } s && shareTotal is > 0 ? Math.Round(s * 100 / shareTotal.Value, 2) : null);
}
