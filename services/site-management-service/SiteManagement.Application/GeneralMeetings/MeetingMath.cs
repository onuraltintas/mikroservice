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

/// <summary>
/// 19.12.2026: the general assembly maths. Common areas are not owners; a person who owns several units counts once;
/// land shares are summed per unit. Nothing here blocks a decision, it only reports.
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

    public static ItemResult Result(int yes, int no, int abstain, decimal? yesShare, decimal? shareTotal) =>
        new(yes, no, abstain, yes > no, yesShare is { } s && shareTotal is > 0 ? Math.Round(s * 100 / shareTotal.Value, 2) : null);
}
