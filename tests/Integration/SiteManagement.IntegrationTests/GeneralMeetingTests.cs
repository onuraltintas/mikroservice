using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SiteManagement.Infrastructure.GeneralMeetings;
using SiteManagement.Domain;

namespace SiteManagement.IntegrationTests;

/// <summary>19.12.2026: general assembly (genel kurul): meeting, attendance, votes, documents, the call and the decisions.</summary>
[Collection(SiteManagementCollection.Name)]
public sealed class GeneralMeetingTests(SiteManagementHost host)
{
    private sealed record Site(Guid Id, Guid[] Units, Guid Manager, HttpClient Client)
    {
        public string Url(string path) => $"/api/site-management/v1/properties/{Id}{path}";
    }

    private sealed record Person(int Unit, string Name, OccupancyRole Role = OccupancyRole.Owner, string? Phone = null, string? Email = null,
        bool NoContact = false, decimal? Share = null, bool CommonArea = false);

    private async Task<Site> NewSiteAsync(int units, params Person[] people)
    {
        var manager = Guid.NewGuid();
        var id = await host.SetupAsync(manager, $"Kurul {Guid.NewGuid():N}"[..14], units);
        await using var db = host.NewDb();
        var unitRows = await db.Units.Where(u => u.PropertyId == id).ToListAsync();
        var unitIds = unitRows.OrderBy(u => u.UnitNumber, SiteManagement.Application.NaturalComparer.Instance).Select(u => u.Id).ToArray();
        foreach (var p in people)
        {
            var unit = unitRows.First(u => u.Id == unitIds[p.Unit]);
            if (p.Share is { } share) unit.LandShareRatio = share;
            if (p.CommonArea) unit.UnitType = UnitType.CommonArea;
            db.UnitOccupancies.Add(new UnitOccupancy
            {
                Id = Guid.NewGuid(), PropertyId = id, UnitId = unit.Id, Role = p.Role, FullName = p.Name, PhoneNumber = p.Phone, Email = p.Email,
                NoContact = p.NoContact, StartDate = new DateOnly(2020, 1, 1), IsActive = true, CreatedAtUtc = DateTimeOffset.UtcNow
            });
        }
        await db.SaveChangesAsync();
        return new Site(id, unitIds, manager, host.Client(manager));
    }

    private async Task<HttpClient> MemberAsync(Site site, PropertyRole role, int? ownsUnit = null, string name = "Üye")
    {
        var user = Guid.NewGuid();
        await using var db = host.NewDb();
        db.PropertyMemberships.Add(new PropertyMembership { Id = Guid.NewGuid(), PropertyId = site.Id, IdentityUserId = user, Role = role, IsActive = true, CreatedAtUtc = DateTimeOffset.UtcNow });
        if (ownsUnit is { } u)
            db.UnitOccupancies.Add(new UnitOccupancy { Id = Guid.NewGuid(), PropertyId = site.Id, UnitId = site.Units[u], IdentityUserId = user, Role = OccupancyRole.Owner,
                FullName = name, StartDate = new DateOnly(2020, 1, 1), IsActive = true, CreatedAtUtc = DateTimeOffset.UtcNow });
        await db.SaveChangesAsync();
        return host.Client(user);
    }

    private static async Task<JsonElement> Json(HttpResponseMessage response)
    {
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, $"{(int)response.StatusCode}: {text}");
        return text.Length == 0 ? default : JsonDocument.Parse(text).RootElement.Clone();
    }

    private static object MeetingBody(params string[] agenda) => new
    {
        kind = 1, title = "2027 Olağan Genel Kurul", firstAt = "2027-01-04T19:00:00+03:00", firstPlace = "H Blok toplantı salonu",
        secondAt = "2027-01-11T19:00:00+03:00", secondPlace = "H Blok toplantı salonu", callText = (string?)null,
        agenda = agenda.Length == 0 ? new[] { "Açılış ve yoklama", "Yöneticinin ibrası", "Dilek ve temenniler" } : agenda
    };

    private static async Task<Guid> CreateAsync(Site site, params string[] agenda) =>
        (await Json(await site.Client.PostAsJsonAsync(site.Url("/general-meetings"), MeetingBody(agenda)))).GetProperty("id").GetGuid();

    private async Task SetStatusAsync(Guid meeting, MeetingStatus status)
    {
        await using var db = host.NewDb();
        var m = await db.GeneralMeetings.FirstAsync(x => x.Id == meeting);
        m.Status = status;
        await db.SaveChangesAsync();
    }

    // ---- Task 3: meeting and agenda ----

    [Fact]
    public async Task Create_ThenGet_ReturnsAgendaInOrder()
    {
        var site = await NewSiteAsync(2, new Person(0, "Ali Veli"));
        var id = await CreateAsync(site, "Açılış", "İbra", "Dilekler");
        var m = await Json(await site.Client.GetAsync(site.Url($"/general-meetings/{id}")));
        Assert.Equal([1, 2, 3], m.GetProperty("agenda").EnumerateArray().Select(a => a.GetProperty("order").GetInt32()));
        Assert.Equal(["Açılış", "İbra", "Dilekler"], m.GetProperty("agenda").EnumerateArray().Select(a => a.GetProperty("title").GetString()));
        Assert.Equal((int)MeetingStatus.Draft, m.GetProperty("status").GetInt32());
        Assert.False(m.GetProperty("showLandShare").GetBoolean());
        var list = await Json(await site.Client.GetAsync(site.Url("/general-meetings")));
        Assert.Equal(id, Assert.Single(list.EnumerateArray()).GetProperty("id").GetGuid());
    }

    [Fact]
    public async Task Board_CanRead_ButNotCreate()
    {
        var site = await NewSiteAsync(2);
        var id = await CreateAsync(site);
        var board = await MemberAsync(site, PropertyRole.BoardMember);
        Assert.Equal(HttpStatusCode.OK, (await board.GetAsync(site.Url($"/general-meetings/{id}"))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await board.PostAsJsonAsync(site.Url("/general-meetings"), MeetingBody())).StatusCode);
    }

    [Fact]
    public async Task Resident_CannotListManagerEndpoints() // the access filter answers 404 for a role it does not allow
    {
        var site = await NewSiteAsync(2);
        await CreateAsync(site);
        var resident = await MemberAsync(site, PropertyRole.ResidentOwner, 0);
        Assert.Equal(HttpStatusCode.NotFound, (await resident.GetAsync(site.Url("/general-meetings"))).StatusCode);
    }

    [Fact]
    public async Task Delete_OnlyWhileDraft()
    {
        var site = await NewSiteAsync(2);
        var id = await CreateAsync(site);
        await SetStatusAsync(id, MeetingStatus.Called);
        var response = await site.Client.DeleteAsync(site.Url($"/general-meetings/{id}"));
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("Meeting.NotDraft", await response.Content.ReadAsStringAsync());
        var draft = await CreateAsync(site);
        Assert.Equal(HttpStatusCode.NoContent, (await site.Client.DeleteAsync(site.Url($"/general-meetings/{draft}"))).StatusCode);
    }

    // ---- Task 4: attendance, votes, decisions ----

    private static async Task<JsonElement> AttendanceAsync(Site site, Guid id) =>
        await Json(await site.Client.GetAsync(site.Url($"/general-meetings/{id}/attendance")));

    private static async Task MarkAsync(Site site, Guid id, params (Guid Attendee, int Presence, string? Proxy)[] items) =>
        await Json(await site.Client.PutAsJsonAsync(site.Url($"/general-meetings/{id}/attendance"),
            new { items = items.Select(i => new { attendeeId = i.Attendee, presence = i.Presence, proxyName = i.Proxy }).ToArray() }));

    private static async Task<JsonElement[]> DecisionsAsync(Site site, Guid id) =>
        (await Json(await site.Client.GetAsync(site.Url($"/general-meetings/{id}/decisions")))).EnumerateArray().ToArray();

    private static async Task<Guid> FirstItemAsync(Site site, Guid id) =>
        (await Json(await site.Client.GetAsync(site.Url($"/general-meetings/{id}")))).GetProperty("agenda")[0].GetProperty("id").GetGuid();

    [Fact]
    public async Task Attendance_FirstOpen_SnapshotsOwnersWithoutCommonArea()
    {
        var site = await NewSiteAsync(3, new Person(0, "Görevli Dairesi", CommonArea: true), new Person(1, "Ali Veli"), new Person(2, "Banu Er"),
            new Person(2, "Kiracı Kişi", OccupancyRole.Tenant));
        var id = await CreateAsync(site);
        var a = await AttendanceAsync(site, id);
        var rows = a.GetProperty("rows").EnumerateArray().ToArray();
        Assert.Equal(["Ali Veli", "Banu Er"], rows.Select(r => r.GetProperty("ownerNames").GetString()));
        Assert.All(rows, r => Assert.Equal(0, r.GetProperty("presence").GetInt32()));
        Assert.False(a.GetProperty("marked").GetBoolean());
        Assert.Equal(2, a.GetProperty("quorum").GetProperty("peopleTotal").GetInt32());
    }

    [Fact]
    public async Task VoteMode_FollowsAttendance()
    {
        var site = await NewSiteAsync(3, new Person(0, "A Kişi"), new Person(1, "B Kişi"), new Person(2, "C Kişi"));
        var id = await CreateAsync(site, "İbra");
        var item = await FirstItemAsync(site, id);
        await Json(await site.Client.PutAsJsonAsync(site.Url($"/general-meetings/{id}/decisions/{item}"), new { decisionText = "İbra edildi.", yes = 4, no = 1, abstain = 0 }));
        var d = (await DecisionsAsync(site, id))[0];
        Assert.Equal((int)VoteMode.Totals, d.GetProperty("item").GetProperty("voteMode").GetInt32());
        Assert.Equal(4, d.GetProperty("result").GetProperty("yes").GetInt32());

        var rows = (await AttendanceAsync(site, id)).GetProperty("rows").EnumerateArray().Select(r => r.GetProperty("id").GetGuid()).ToArray();
        await MarkAsync(site, id, (rows[0], 1, null), (rows[1], 2, "Vekil Kişi"));
        d = (await DecisionsAsync(site, id))[0];
        Assert.Equal((int)VoteMode.PerPerson, d.GetProperty("item").GetProperty("voteMode").GetInt32());
        Assert.Equal(2, d.GetProperty("result").GetProperty("yes").GetInt32());
        Assert.Equal(0, d.GetProperty("result").GetProperty("no").GetInt32());

        await MarkAsync(site, id, (rows[0], 0, null), (rows[1], 0, null));
        d = (await DecisionsAsync(site, id))[0];
        Assert.Equal((int)VoteMode.Totals, d.GetProperty("item").GetProperty("voteMode").GetInt32());
        Assert.Equal(4, d.GetProperty("result").GetProperty("yes").GetInt32());
        Assert.Equal(1, d.GetProperty("result").GetProperty("no").GetInt32());
        Assert.Equal("İbra edildi.", d.GetProperty("item").GetProperty("decisionText").GetString());
    }

    [Fact]
    public async Task PerPerson_NoVote_IsNamed()
    {
        var site = await NewSiteAsync(2, new Person(0, "Ali Veli"), new Person(1, "Banu Er"));
        var id = await CreateAsync(site, "Aidat artışı");
        var item = await FirstItemAsync(site, id);
        var rows = (await AttendanceAsync(site, id)).GetProperty("rows").EnumerateArray().Select(r => r.GetProperty("id").GetGuid()).ToArray();
        await MarkAsync(site, id, (rows[0], 1, null), (rows[1], 1, null));
        await Json(await site.Client.PutAsJsonAsync(site.Url($"/general-meetings/{id}/decisions/{item}"),
            new { decisionText = "Aidat 1.750 TL oldu.", votes = new[] { new { attendeeId = rows[1], choice = 2 } } }));
        var d = (await DecisionsAsync(site, id))[0];
        Assert.Equal(1, d.GetProperty("result").GetProperty("yes").GetInt32());
        Assert.Equal(1, d.GetProperty("result").GetProperty("no").GetInt32());
        Assert.False(d.GetProperty("result").GetProperty("accepted").GetBoolean());
        Assert.Equal(["Banu Er"], d.GetProperty("noNames").EnumerateArray().Select(n => n.GetString()));
    }

    [Fact]
    public async Task Decisions_WorkWithoutAttendance()
    {
        var site = await NewSiteAsync(2, new Person(0, "Ali Veli"));
        var id = await CreateAsync(site, "Bütçe");
        var item = await FirstItemAsync(site, id);
        await Json(await site.Client.PutAsJsonAsync(site.Url($"/general-meetings/{id}/decisions/{item}"), new { yes = 7, no = 2, abstain = 1 }));
        var d = (await DecisionsAsync(site, id))[0];
        Assert.True(d.GetProperty("result").GetProperty("accepted").GetBoolean());
        Assert.Equal(1, d.GetProperty("result").GetProperty("abstain").GetInt32());
    }

    [Fact]
    public async Task ItemsNeverVoted_ShowNoVoteEvenWithAttendance()
    {
        var site = await NewSiteAsync(2, new Person(0, "Ali Veli"), new Person(1, "Banu Er"));
        var id = await CreateAsync(site, "Açılış", "İbra");
        var rows = (await AttendanceAsync(site, id)).GetProperty("rows").EnumerateArray().Select(r => r.GetProperty("id").GetGuid()).ToArray();
        await MarkAsync(site, id, (rows[0], 1, null), (rows[1], 1, null));
        var ibra = (await Json(await site.Client.GetAsync(site.Url($"/general-meetings/{id}")))).GetProperty("agenda")[1].GetProperty("id").GetGuid();
        await Json(await site.Client.PutAsJsonAsync(site.Url($"/general-meetings/{id}/decisions/{ibra}"), new { votes = Array.Empty<object>() }));
        var d = await DecisionsAsync(site, id);
        Assert.Equal((int)VoteMode.None, d[0].GetProperty("item").GetProperty("voteMode").GetInt32());
        Assert.Equal((int)VoteMode.PerPerson, d[1].GetProperty("item").GetProperty("voteMode").GetInt32());
        Assert.Equal(2, d[1].GetProperty("result").GetProperty("yes").GetInt32());
    }

    // ---- Task 5: documents ----

    private async Task<T> WithOpsAsync<T>(Func<GeneralMeetingOperations, Task<T>> work)
    {
        using var scope = host.Factory.Services.CreateScope();
        return await work(scope.ServiceProvider.GetRequiredService<GeneralMeetingOperations>());
    }

    [Fact]
    public async Task Minutes_WithPartialAttendance_SignsOnlyPresent()
    {
        var site = await NewSiteAsync(3, new Person(0, "A Kişi"), new Person(1, "B Kişi"), new Person(2, "C Kişi"));
        var id = await CreateAsync(site);
        var rows = (await AttendanceAsync(site, id)).GetProperty("rows").EnumerateArray().Select(r => r.GetProperty("id").GetGuid()).ToArray();
        await MarkAsync(site, id, (rows[0], 1, null), (rows[2], 2, "Vekil Kişi"));
        var pack = await WithOpsAsync(o => o.MinutesPackAsync(site.Id, id, CancellationToken.None));
        Assert.Equal(["A Kişi", "C Kişi"], pack!.Signers.Select(s => s.OwnerNames));
        Assert.Equal("Vekil Kişi", pack.Signers[1].ProxyName);
    }

    [Fact]
    public async Task Minutes_WithoutAttendance_SignsEveryOwner()
    {
        var site = await NewSiteAsync(3, new Person(0, "A Kişi"), new Person(1, "B Kişi"), new Person(2, "C Kişi"));
        var id = await CreateAsync(site);
        var pack = await WithOpsAsync(o => o.MinutesPackAsync(site.Id, id, CancellationToken.None));
        Assert.Equal(3, pack!.Signers.Count);
    }

    [Fact]
    public async Task Hazirun_NoLandShares_HasNoShareValues()
    {
        var site = await NewSiteAsync(2, new Person(0, "A Kişi"), new Person(1, "B Kişi"));
        var id = await CreateAsync(site);
        var pack = await WithOpsAsync(o => o.HazirunPackAsync(site.Id, id, CancellationToken.None));
        Assert.False(pack!.ShowLandShare);
        Assert.All(pack.Rows, r => Assert.Null(r.LandShare));
        var shared = await NewSiteAsync(2, new Person(0, "A Kişi", Share: 40), new Person(1, "B Kişi", Share: 60));
        var other = await CreateAsync(shared);
        var withShares = await WithOpsAsync(o => o.HazirunPackAsync(shared.Id, other, CancellationToken.None));
        Assert.True(withShares!.ShowLandShare);
        Assert.Equal([40m, 60m], withShares.Rows.Select(r => r.LandShare!.Value));
    }

    [Fact]
    public async Task AllPdfs_ReturnPdfBytes()
    {
        var site = await NewSiteAsync(2, new Person(0, "Ayşe Çağlar"), new Person(1, "İsmail Öztürk"));
        var id = await CreateAsync(site);
        foreach (var kind in new[] { "call", "delivery", "hazirun", "proxy", $"proxy?unitId={site.Units[0]}", "minutes" })
        {
            var response = await site.Client.GetAsync(site.Url($"/general-meetings/{id}/pdf/{kind}"));
            Assert.True(response.IsSuccessStatusCode, $"{kind}: {(int)response.StatusCode}");
            Assert.Equal("application/pdf", response.Content.Headers.ContentType?.MediaType);
            var bytes = await response.Content.ReadAsByteArrayAsync();
            Assert.Equal("%PDF", System.Text.Encoding.ASCII.GetString(bytes, 0, 4));
        }
    }
}
