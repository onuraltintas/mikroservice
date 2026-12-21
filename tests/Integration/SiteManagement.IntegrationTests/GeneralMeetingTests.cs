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
        // 19.12.2026 review: typed totals are not replaced by "everyone yes" just because attendance was marked.
        Assert.Equal((int)VoteMode.Totals, d.GetProperty("item").GetProperty("voteMode").GetInt32());
        Assert.Equal(4, d.GetProperty("result").GetProperty("yes").GetInt32());
        Assert.Equal(1, d.GetProperty("result").GetProperty("no").GetInt32());
        await Json(await site.Client.PutAsJsonAsync(site.Url($"/general-meetings/{id}/decisions/{item}"), new { decisionText = "İbra edildi.", votes = Array.Empty<object>() }));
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

    // ---- Task 6: sending the call, hand deliveries, the public link ----

    private static async Task<JsonElement> SendAsync(Site site, Guid id, bool tenants = false, bool onlyNew = false, bool push = true, bool email = true) =>
        await Json(await site.Client.PostAsJsonAsync(site.Url($"/general-meetings/{id}/send"), new { includeTenants = tenants, push, email, sms = false, onlyNew }));

    private static async Task<JsonElement[]> RecipientsAsync(Site site, Guid id) =>
        (await Json(await site.Client.GetAsync(site.Url($"/general-meetings/{id}/recipients")))).EnumerateArray().ToArray();

    private async Task<List<string>> OutboxAsync(string type)
    {
        await using var db = host.NewDb();
        return await db.Set<MassTransit.EntityFrameworkCoreIntegration.OutboxMessage>().AsNoTracking()
            .Where(m => m.MessageType.Contains(type)).Select(m => m.Body).ToListAsync();
    }

    /// <summary>The personal link's token, read from the e-mail that would have been sent to this address.</summary>
    private async Task<string> TokenFromEmailAsync(string address)
    {
        var body = (await OutboxAsync("SiteManagementEmailRequestedV1")).Last(b => b.Contains(address));
        var at = body.IndexOf("/gk/", StringComparison.Ordinal) + 4;
        return new string(body.Skip(at).TakeWhile(char.IsLetterOrDigit).ToArray());
    }

    [Fact]
    public async Task Send_OwnersOnlyByDefault_TenantsWhenAsked()
    {
        var site = await NewSiteAsync(2, new Person(0, "Malik Bir", Email: "malik1@example.com"), new Person(0, "Kiracı Bir", OccupancyRole.Tenant, Email: "kiraci1@example.com"));
        var id = await CreateAsync(site);
        await SendAsync(site, id);
        var rows = await RecipientsAsync(site, id);
        Assert.Equal(["Malik Bir"], rows.Select(r => r.GetProperty("name").GetString()));
        Assert.Equal((int)MeetingStatus.Called, (await Json(await site.Client.GetAsync(site.Url($"/general-meetings/{id}")))).GetProperty("status").GetInt32());
        await SendAsync(site, id, tenants: true, onlyNew: true);
        rows = await RecipientsAsync(site, id);
        Assert.Equal(2, rows.Length);
        Assert.Contains(rows, r => r.GetProperty("name").GetString() == "Kiracı Bir" && r.GetProperty("role").GetString() == "Kiracı");
    }

    [Fact]
    public async Task Send_IgnoresMutedAnnouncements()
    {
        var site = await NewSiteAsync(2);
        var owner = Guid.NewGuid();
        await using (var db = host.NewDb())
        {
            db.PropertyMemberships.Add(new PropertyMembership { Id = Guid.NewGuid(), PropertyId = site.Id, IdentityUserId = owner, Role = PropertyRole.ResidentOwner, IsActive = true, CreatedAtUtc = DateTimeOffset.UtcNow });
            db.UnitOccupancies.Add(new UnitOccupancy { Id = Guid.NewGuid(), PropertyId = site.Id, UnitId = site.Units[0], IdentityUserId = owner, Role = OccupancyRole.Owner,
                FullName = "Sessiz Malik", StartDate = new DateOnly(2020, 1, 1), IsActive = true, CreatedAtUtc = DateTimeOffset.UtcNow });
            db.NotificationPreferences.Add(new NotificationPreference { Id = Guid.NewGuid(), UserId = owner, PushOffJson = "[\"duyuru\"]", EmailOffJson = "[\"duyuru\"]", UpdatedAtUtc = DateTimeOffset.UtcNow });
            await db.SaveChangesAsync();
        }
        var id = await CreateAsync(site);
        var result = await SendAsync(site, id);
        Assert.Equal(1, result.GetProperty("app").GetInt32());
        Assert.Contains(await OutboxAsync("PushNotificationRequestedV1"), b => b.Contains(owner.ToString()));
    }

    [Fact]
    public async Task Send_NoContactOwner_IsSkippedAndShownOnList()
    {
        var site = await NewSiteAsync(2, new Person(0, "Aranmasın Kişi", Email: "yok@example.com", NoContact: true), new Person(1, "Adressiz Kişi"));
        var id = await CreateAsync(site);
        var result = await SendAsync(site, id);
        Assert.Equal(2, result.GetProperty("skipped").GetInt32());
        var rows = await RecipientsAsync(site, id);
        Assert.Equal(["no-contact", "no-address"], rows.OrderBy(r => r.GetProperty("unitNumber").GetString(), SiteManagement.Application.NaturalComparer.Instance)
            .Select(r => r.GetProperty("skipReason").GetString()));
        var pack = await WithOpsAsync(o => o.DeliveryPackAsync(site.Id, id, CancellationToken.None));
        Assert.All(pack!.Rows, r => Assert.Equal("Ulaşılamadı", r.Platform));
    }

    [Fact]
    public async Task Resend_AfterOwnerChange_ReachesOnlyTheNewOwner()
    {
        var site = await NewSiteAsync(2, new Person(0, "Eski Malik", Email: "eski@example.com"), new Person(1, "Komşu Malik", Email: "komsu@example.com"));
        var id = await CreateAsync(site);
        await SendAsync(site, id);
        await using (var db = host.NewDb())
        {
            var old = await db.UnitOccupancies.FirstAsync(o => o.UnitId == site.Units[0] && o.FullName == "Eski Malik");
            old.IsActive = false;
            old.EndDate = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(-1));
            db.UnitOccupancies.Add(new UnitOccupancy { Id = Guid.NewGuid(), PropertyId = site.Id, UnitId = site.Units[0], Role = OccupancyRole.Owner, FullName = "Yeni Malik",
                Email = "yeni@example.com", StartDate = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(-1)), IsActive = true, CreatedAtUtc = DateTimeOffset.UtcNow });
            await db.SaveChangesAsync();
        }
        var before = await WithOpsAsync(o => o.DeliveryPackAsync(site.Id, id, CancellationToken.None));
        Assert.Equal("—", before!.Rows.Single(r => r.OwnerNames == "Yeni Malik").Platform);
        var result = await SendAsync(site, id, onlyNew: true);
        Assert.Equal(1, result.GetProperty("email").GetInt32());
        var rows = await RecipientsAsync(site, id);
        Assert.Equal(3, rows.Length);
        Assert.Single(rows, r => r.GetProperty("name").GetString() == "Yeni Malik");
        Assert.Single(rows, r => r.GetProperty("name").GetString() == "Komşu Malik");
    }

    [Fact]
    public async Task PublicCall_TokenOpensCall_NoContactData()
    {
        var site = await NewSiteAsync(1, new Person(0, "Bağlantılı Malik", Phone: "05321112233", Email: "baglanti@example.com"));
        var id = await CreateAsync(site);
        await SendAsync(site, id);
        var token = await TokenFromEmailAsync("baglanti@example.com");
        Assert.Equal(12, token.Length);
        var anonymous = host.Client(null);
        var response = await anonymous.GetAsync($"/api/site-management/v1/public/meeting-call/{token}");
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, text);
        Assert.Contains("H Blok toplantı salonu", text);
        Assert.DoesNotContain("05321112233", text);
        Assert.DoesNotContain("baglanti@example.com", text);
        var pdf = await anonymous.GetByteArrayAsync($"/api/site-management/v1/public/meeting-call/{token}/pdf");
        Assert.Equal("%PDF", System.Text.Encoding.ASCII.GetString(pdf, 0, 4));
    }

    [Fact]
    public async Task PublicCall_ExpiredToken_IsNotFound()
    {
        var site = await NewSiteAsync(1, new Person(0, "Süresi Dolan", Email: "suresi@example.com"));
        var id = await CreateAsync(site);
        await SendAsync(site, id);
        var token = await TokenFromEmailAsync("suresi@example.com");
        await using (var db = host.NewDb())
        {
            var row = await db.MeetingRecipients.FirstAsync(r => r.MeetingId == id);
            row.TokenExpiresAtUtc = DateTimeOffset.UtcNow.AddDays(-1);
            await db.SaveChangesAsync();
        }
        var response = await host.Client(null).GetAsync($"/api/site-management/v1/public/meeting-call/{token}");
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Contains("MeetingCall.NotFound", await response.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.NotFound, (await host.Client(null).GetAsync("/api/site-management/v1/public/meeting-call/yanlisbelirtec")).StatusCode);
    }

    [Fact]
    public async Task Sending_IsOptional_DeliveryListStillPrints()
    {
        var site = await NewSiteAsync(2, new Person(0, "A Kişi"), new Person(1, "B Kişi"));
        var id = await CreateAsync(site);
        var pack = await WithOpsAsync(o => o.DeliveryPackAsync(site.Id, id, CancellationToken.None));
        Assert.All(pack!.Rows, r => Assert.Equal("—", r.Platform));
        await Json(await site.Client.PutAsJsonAsync(site.Url($"/general-meetings/{id}/deliveries"), new { unitId = site.Units[0], deliveredOn = "2026-12-20", receivedBy = "Eşi Ayşe" }));
        pack = await WithOpsAsync(o => o.DeliveryPackAsync(site.Id, id, CancellationToken.None));
        Assert.Equal("Eşi Ayşe", pack!.Rows[0].ReceivedBy);
        Assert.Equal("20.12.2026", pack.Rows[0].DeliveredOn);
        var rows = await Json(await site.Client.GetAsync(site.Url($"/general-meetings/{id}/delivery-rows")));
        Assert.Equal(site.Units[0], rows[0].GetProperty("unitId").GetGuid());
        Assert.Equal("Eşi Ayşe", rows[0].GetProperty("receivedBy").GetString());
        Assert.Equal(HttpStatusCode.OK, (await site.Client.GetAsync(site.Url($"/general-meetings/{id}/pdf/delivery"))).StatusCode);
    }

    // ---- Task 7: publishing the decisions, the resident view ----

    private static async Task PublishAsync(Site site, Guid id) =>
        await Json(await site.Client.PostAsync(site.Url($"/general-meetings/{id}/publish"), null));

    [Fact]
    public async Task Publish_Twice_KeepsOneAnnouncement()
    {
        var site = await NewSiteAsync(1, new Person(0, "Ali Veli"));
        var id = await CreateAsync(site, "İbra");
        await PublishAsync(site, id);
        await PublishAsync(site, id);
        await using var db = host.NewDb();
        Assert.Equal(1, await db.Announcements.CountAsync(a => a.GeneralMeetingId == id));
        Assert.Equal(MeetingStatus.Closed, (await db.GeneralMeetings.FirstAsync(m => m.Id == id)).Status);
    }

    [Fact]
    public async Task Announcement_CarriesMeetingId()
    {
        var site = await NewSiteAsync(1, new Person(0, "Ali Veli"));
        var id = await CreateAsync(site, "İbra");
        await PublishAsync(site, id);
        var resident = await MemberAsync(site, PropertyRole.ResidentOwner, 0, "Sakin Malik");
        var list = await Json(await resident.GetAsync(site.Url("/announcements")));
        Assert.Contains(list.EnumerateArray(), a => a.TryGetProperty("generalMeetingId", out var m) && m.ValueKind == JsonValueKind.String && m.GetGuid() == id);
    }

    [Fact]
    public async Task Resident_CannotSeeDraftMeeting()
    {
        var site = await NewSiteAsync(1, new Person(0, "Ali Veli", Email: "ali@example.com"));
        var id = await CreateAsync(site);
        var resident = await MemberAsync(site, PropertyRole.ResidentOwner, 0, "Sakin Malik");
        Assert.Equal(HttpStatusCode.NotFound, (await resident.GetAsync(site.Url($"/general-meetings/{id}/resident"))).StatusCode);
        await SendAsync(site, id);
        var view = await Json(await resident.GetAsync(site.Url($"/general-meetings/{id}/resident")));
        Assert.Equal("H Blok toplantı salonu", view.GetProperty("firstPlace").GetString());
        Assert.False(view.GetProperty("decisionsPublished").GetBoolean());
        var pdf = await resident.GetByteArrayAsync(site.Url($"/general-meetings/{id}/resident/pdf/call"));
        Assert.Equal("%PDF", System.Text.Encoding.ASCII.GetString(pdf, 0, 4));
    }

    [Fact]
    public async Task Resident_MinutesOnlyAfterPublish()
    {
        var site = await NewSiteAsync(1, new Person(0, "Ali Veli", Email: "ali2@example.com"));
        var id = await CreateAsync(site);
        await SendAsync(site, id);
        var resident = await MemberAsync(site, PropertyRole.ResidentOwner, 0, "Sakin Malik");
        Assert.Equal(HttpStatusCode.NotFound, (await resident.GetAsync(site.Url($"/general-meetings/{id}/resident/pdf/minutes"))).StatusCode);
        await PublishAsync(site, id);
        var pdf = await resident.GetByteArrayAsync(site.Url($"/general-meetings/{id}/resident/pdf/minutes"));
        Assert.Equal("%PDF", System.Text.Encoding.ASCII.GetString(pdf, 0, 4));
    }

    [Fact]
    public async Task PublishedText_HasNoPhoneNumbers()
    {
        var site = await NewSiteAsync(2, new Person(0, "Ali Veli", Phone: "05321112233", Email: "ali3@example.com"), new Person(1, "Banu Er", Phone: "05449998877"));
        var id = await CreateAsync(site, "Aidat artışı");
        var item = await FirstItemAsync(site, id);
        var rows = (await AttendanceAsync(site, id)).GetProperty("rows").EnumerateArray().Select(r => r.GetProperty("id").GetGuid()).ToArray();
        await MarkAsync(site, id, (rows[0], 1, null), (rows[1], 1, null));
        await Json(await site.Client.PutAsJsonAsync(site.Url($"/general-meetings/{id}/decisions/{item}"),
            new { decisionText = "Aidat 1.750 TL oldu.", votes = new[] { new { attendeeId = rows[1], choice = 2 } } }));
        await PublishAsync(site, id);
        await using var db = host.NewDb();
        var a = await db.Announcements.FirstAsync(x => x.GeneralMeetingId == id);
        Assert.Contains("Aidat 1.750 TL oldu.", a.Content);
        Assert.Contains("1 kabul, 1 ret, 0 çekimser", a.Content);
        Assert.DoesNotContain("0532", a.Content);
        Assert.DoesNotContain("0544", a.Content);
        Assert.DoesNotContain("@", a.Content);
        Assert.DoesNotContain("Banu Er", a.Content);
    }

    // ---- 19.12.2026: fixes from the whole-branch review ----

    [Fact]
    public async Task DeliveryList_CoOwnedWithNoContact_IsPartial()
    {
        var site = await NewSiteAsync(1, new Person(0, "Ulaşılan Ortak", Email: "ortak@example.com"), new Person(0, "Aranmasın Ortak", Email: "a@example.com", NoContact: true));
        var id = await CreateAsync(site);
        await SendAsync(site, id);
        var pack = await WithOpsAsync(o => o.DeliveryPackAsync(site.Id, id, CancellationToken.None));
        Assert.Equal("Kısmen", pack!.Rows.Single().Platform);
    }

    // 21.12.2026: KMK md. 31: one vote per unit (an owner of two flats votes twice, a co-owned flat once), capped at a third.
    [Fact]
    public async Task PerUnit_FollowsKmk31()
    {
        var site = await NewSiteAsync(6, new Person(0, "Çok Daireli", Phone: "05321234567"), new Person(1, "Çok Daireli", Phone: "05321234567"),
            new Person(2, "Ortak Bir"), new Person(2, "Ortak İki"), new Person(3, "Üç"), new Person(4, "Dört"), new Person(5, "Beş"));
        var id = await CreateAsync(site, "Bütçe");
        var item = await FirstItemAsync(site, id);
        var rows = (await AttendanceAsync(site, id)).GetProperty("rows").EnumerateArray().Select(r => r.GetProperty("id").GetGuid()).ToArray();
        await MarkAsync(site, id, (rows[0], 1, null), (rows[1], 1, null), (rows[2], 1, null));
        await Json(await site.Client.PutAsJsonAsync(site.Url($"/general-meetings/{id}/decisions/{item}"),
            new { decisionText = "Kabul.", votes = new[] { new { attendeeId = rows[2], choice = 2 } } }));
        var r = (await DecisionsAsync(site, id))[0].GetProperty("result");
        Assert.Equal(2, r.GetProperty("yes").GetInt32()); // the two-flat owner votes for each flat (cap: 6 / 3 = 2)
        Assert.Equal(1, r.GetProperty("no").GetInt32());  // the co-owned flat votes once
    }

    [Fact]
    public async Task Attendance_WarnsWhenAProxyStandsForMoreThanTwo()
    {
        var site = await NewSiteAsync(4, new Person(0, "A"), new Person(1, "B"), new Person(2, "C"), new Person(3, "D"));
        var id = await CreateAsync(site);
        var rows = (await AttendanceAsync(site, id)).GetProperty("rows").EnumerateArray().Select(r => r.GetProperty("id").GetGuid()).ToArray();
        await MarkAsync(site, id, (rows[0], 2, "Vekil Kişi"), (rows[1], 2, "vekil kişi"), (rows[2], 2, "Vekil Kişi"), (rows[3], 1, null));
        var w = (await AttendanceAsync(site, id)).GetProperty("proxyWarnings").EnumerateArray().Single();
        Assert.Equal(("Vekil Kişi", 3, 2), (w.GetProperty("name").GetString(), w.GetProperty("count").GetInt32(), w.GetProperty("limit").GetInt32()));
    }

    [Fact]
    public async Task Attendance_BeforeMarking_FollowsOwnerChange()
    {
        var site = await NewSiteAsync(1, new Person(0, "Eski Malik"));
        var id = await CreateAsync(site);
        var first = (await AttendanceAsync(site, id)).GetProperty("rows")[0];
        await using (var db = host.NewDb())
        {
            var old = await db.UnitOccupancies.FirstAsync(o => o.UnitId == site.Units[0]);
            old.IsActive = false;
            db.UnitOccupancies.Add(new UnitOccupancy { Id = Guid.NewGuid(), PropertyId = site.Id, UnitId = site.Units[0], Role = OccupancyRole.Owner, FullName = "Yeni Malik",
                StartDate = new DateOnly(2020, 1, 1), IsActive = true, CreatedAtUtc = DateTimeOffset.UtcNow });
            await db.SaveChangesAsync();
        }
        var again = (await AttendanceAsync(site, id)).GetProperty("rows")[0];
        Assert.Equal("Yeni Malik", again.GetProperty("ownerNames").GetString());
        Assert.Equal(first.GetProperty("id").GetGuid(), again.GetProperty("id").GetGuid()); // the row keeps its id
    }

    [Fact]
    public async Task Send_SmsBeyondMonthlyLimit_IsNotRecordedAsSent()
    {
        var site = await NewSiteAsync(2, new Person(0, "Bir Telefon", Phone: "05321110001"), new Person(1, "İki Telefon", Phone: "05321110002"));
        await using (var db = host.NewDb())
        {
            var p = await db.Properties.FirstAsync(x => x.Id == site.Id);
            p.SmsMonthlyLimit = 1; p.SmsBroadcast = true;
            await db.SaveChangesAsync();
        }
        var id = await CreateAsync(site);
        var result = await Json(await site.Client.PostAsJsonAsync(site.Url($"/general-meetings/{id}/send"), new { push = false, email = false, sms = true }));
        Assert.Equal(1, result.GetProperty("sms").GetInt32());
        var rows = await RecipientsAsync(site, id);
        Assert.Single(rows, r => r.GetProperty("skipReason").GetString() == "sms-limit");
    }

    [Fact]
    public async Task Send_EmptyUserId_IsTreatedAsContact()
    {
        var site = await NewSiteAsync(1);
        await using (var db = host.NewDb())
        {
            db.UnitOccupancies.Add(new UnitOccupancy { Id = Guid.NewGuid(), PropertyId = site.Id, UnitId = site.Units[0], Role = OccupancyRole.Owner, FullName = "Boş Kimlik",
                IdentityUserId = Guid.Empty, Email = "bos@example.com", StartDate = new DateOnly(2020, 1, 1), IsActive = true, CreatedAtUtc = DateTimeOffset.UtcNow });
            await db.SaveChangesAsync();
        }
        var id = await CreateAsync(site);
        await SendAsync(site, id);
        Assert.Contains(await OutboxAsync("SiteManagementEmailRequestedV1"), b => b.Contains("bos@example.com"));
    }
}
