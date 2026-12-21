using Xunit;
using SiteManagement.Application.GeneralMeetings;
using SiteManagement.Domain;

namespace SiteManagement.Application.UnitTests;

/// <summary>19.12.2026: the general assembly roster, quorum and vote result.</summary>
public sealed class GeneralMeetingMathTests
{
    private static OwnerInput Owner(string unit, string name, decimal share = 0, UnitType type = UnitType.Residential, Guid? unitId = null,
        string? phone = null, Guid? user = null, string block = "G Blok") =>
        new(unitId ?? Guid.NewGuid(), block, unit, type, share, Guid.NewGuid(), name, phone, user);

    [Fact]
    public void Roster_DropsCommonAreaAndSortsNaturally()
    {
        var rows = MeetingMath.Roster([Owner("G-10", "C"), Owner("G-0", "Görevli Dairesi", type: UnitType.CommonArea), Owner("G-2", "B"), Owner("G-1", "A")]);
        Assert.Equal(["G-1", "G-2", "G-10"], rows.Select(r => r.UnitNumber));
    }

    [Fact]
    public void Roster_CoOwnedUnit_IsOneRowTwoPeople()
    {
        var unit = Guid.NewGuid();
        var rows = MeetingMath.Roster([Owner("G-3", "Ali Öz", unitId: unit), Owner("G-3", "Ayşe Öz", unitId: unit)]);
        var row = Assert.Single(rows);
        Assert.Equal("Ali Öz / Ayşe Öz", row.OwnerNames);
        Assert.Equal(2, row.PersonKeys.Count);
        Assert.Equal(2, row.OccupancyIds.Count);
    }

    [Fact]
    public void PersonKey_SameNameAndPhone_IsSamePerson()
    {
        Assert.Equal(MeetingMath.PersonKey(null, "Fatma İçen", "0532 111 22 33"), MeetingMath.PersonKey(null, "fatma içen ", "05321112233"));
        var user = Guid.NewGuid();
        Assert.Equal("u:" + user, MeetingMath.PersonKey(user, "Fatma İçen", null));
    }

    [Fact]
    public void Quorum_OwnerOfTwoUnits_CountsOnce()
    {
        var a1 = Owner("G-1", "Ahmet Kaya", phone: "05001112233");
        var a2 = Owner("G-2", "Ahmet Kaya", phone: "05001112233");
        var b = Owner("G-3", "Banu Er");
        var rows = MeetingMath.Roster([a1, a2, b]);
        var q = MeetingMath.Quorum(rows, new HashSet<Guid> { a1.UnitId, a2.UnitId });
        Assert.Equal(1, q.People);
        Assert.Equal(2, q.PeopleTotal);
        Assert.False(q.PeopleMet);
    }

    [Fact]
    public void Quorum_NoLandShares_HidesShare()
    {
        var a = Owner("G-1", "A");
        var rows = MeetingMath.Roster([a, Owner("G-2", "B")]);
        var q = MeetingMath.Quorum(rows, new HashSet<Guid> { a.UnitId });
        Assert.False(MeetingMath.ShowLandShare(rows));
        Assert.Null(q.Share);
        Assert.Null(q.ShareTotal);
        Assert.Null(q.ShareMet);
    }

    [Fact]
    public void Quorum_SomeSharesMissing_ReportsCount()
    {
        var a = Owner("G-1", "A", 10);
        var rows = MeetingMath.Roster([a, Owner("G-2", "B", 0), Owner("G-3", "C", 20)]);
        var q = MeetingMath.Quorum(rows, new HashSet<Guid> { a.UnitId });
        Assert.Equal(1, q.UnitsMissingShare);
        Assert.Equal(30m, q.ShareTotal);
        Assert.Equal(10m, q.Share);
        Assert.False(q.ShareMet);
    }

    [Fact]
    public void Result_YesMustExceedNo()
    {
        Assert.False(MeetingMath.Result(5, 5, 1, null, null).Accepted);
        Assert.True(MeetingMath.Result(6, 5, 0, null, null).Accepted);
        Assert.Equal(60m, MeetingMath.Result(3, 1, 0, 60, 100).YesSharePercent);
        Assert.Null(MeetingMath.Result(3, 1, 0, null, null).YesSharePercent);
    }

    // 21.12.2026: KMK md. 31: one vote per unit, a co-owned unit votes once, one owner's votes are capped at a third of all
    // votes (fractions dropped); a proxy may stand for at most two owners in a site of 40 units or fewer, else for 5 %.
    private static VotingUnit V(VoteChoice c, params string[] keys) => new(keys, c);

    [Fact]
    public void Votes_OwnerOfTwoUnits_VotesForEachUnit()
    {
        var t = MeetingMath.CountVotes([V(VoteChoice.Yes, "a"), V(VoteChoice.Yes, "a"), V(VoteChoice.No, "b")], totalUnits: 9);
        Assert.Equal((2, 1, 0, 0), (t.Yes, t.No, t.Abstain, t.Dropped));
    }

    [Fact]
    public void Votes_CoOwnedUnit_VotesOnce()
    {
        var t = MeetingMath.CountVotes([V(VoteChoice.Yes, "a", "b"), V(VoteChoice.No, "c")], totalUnits: 9);
        Assert.Equal((1, 1, 0), (t.Yes, t.No, t.Abstain));
    }

    [Fact]
    public void Votes_OneOwner_IsCappedAtAThirdOfAllVotes()
    {
        var t = MeetingMath.CountVotes([V(VoteChoice.Yes, "a"), V(VoteChoice.Yes, "a"), V(VoteChoice.Yes, "a"), V(VoteChoice.No, "b"), V(VoteChoice.No, "c")], totalUnits: 6);
        Assert.Equal((2, 2, 0, 1), (t.Yes, t.No, t.Abstain, t.Dropped));
        // 7 units: a third is 2.33, the fraction is dropped.
        Assert.Equal(2, MeetingMath.CountVotes([V(VoteChoice.Yes, "a"), V(VoteChoice.Yes, "a"), V(VoteChoice.Yes, "a")], totalUnits: 7).Yes);
        // A tiny site still lets an owner vote once.
        Assert.Equal(1, MeetingMath.CountVotes([V(VoteChoice.Yes, "a"), V(VoteChoice.Yes, "a")], totalUnits: 2).Yes);
    }

    [Fact]
    public void Proxies_AtMostTwoInSmallSites_FivePercentInLargeOnes()
    {
        var w = Assert.Single(MeetingMath.ProxyWarnings(["Ali Veli", "ALİ VELİ ", "Ali Veli", "Ayşe Kaya", null, ""], totalUnits: 32));
        Assert.Equal(("Ali Veli", 3, 2), (w.Name, w.Count, w.Limit));
        Assert.Empty(MeetingMath.ProxyWarnings(["Ali", "Ali"], totalUnits: 40));
        Assert.Empty(MeetingMath.ProxyWarnings(Enumerable.Repeat<string?>("Ali", 5).ToList(), totalUnits: 100));
        Assert.Equal(5, Assert.Single(MeetingMath.ProxyWarnings(Enumerable.Repeat<string?>("Ali", 6).ToList(), totalUnits: 100)).Limit);
    }
}
