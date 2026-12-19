using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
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
}
