using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SiteManagement.Domain;
using SiteManagement.Infrastructure.Notifications;

namespace SiteManagement.IntegrationTests;

/// <summary>15.12.2026 (mobile and web, Faz 5): visitors, parcels and bookings — who sees what, and who hears.</summary>
[Collection(SiteManagementCollection.Name)]
public sealed class StaffScreensTests(SiteManagementHost host)
{
    private static async Task<JsonElement> Json(HttpResponseMessage response)
    {
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, $"{(int)response.StatusCode}: {text}");
        return text.Length == 0 ? default : JsonDocument.Parse(text).RootElement.Clone();
    }

    private async Task<List<string>> InboxTitlesAsync(Guid user)
    {
        await using (var scope = host.Factory.Services.CreateAsyncScope())
            await scope.ServiceProvider.GetRequiredService<NotificationOperations>().FlushOutboxAsync(CancellationToken.None);
        await using var db = host.NewDb();
        var bodies = await db.Set<MassTransit.EntityFrameworkCoreIntegration.OutboxMessage>().AsNoTracking()
            .Where(m => m.MessageType.Contains("InboxNotificationsRequestedV1")).Select(m => m.Body).ToListAsync();
        return bodies.Select(b => JsonDocument.Parse(b).RootElement.GetProperty("message"))
            .Where(m => m.GetProperty("userIds").EnumerateArray().Any(u => u.GetGuid() == user))
            .Select(m => m.GetProperty("title").GetString()!).ToList();
    }

    [Fact]
    public async Task The_gate_lets_visitors_in_and_hands_parcels_over_and_residents_book_the_hall()
    {
        var manager = Guid.NewGuid();
        var id = await host.SetupAsync(manager, $"Kapı {Guid.NewGuid():N}"[..14], units: 2);
        Guid resident = Guid.NewGuid(), neighbour = Guid.NewGuid(), guard = Guid.NewGuid();
        Guid[] units;
        await using (var db = host.NewDb())
        {
            units = await db.Units.Where(u => u.PropertyId == id).OrderBy(u => u.UnitNumber).Select(u => u.Id).ToArrayAsync();
            var now = DateTimeOffset.UtcNow;
            foreach (var (user, unit) in new[] { (resident, units[0]), (neighbour, units[1]) })
            {
                db.PropertyMemberships.Add(new PropertyMembership { Id = Guid.NewGuid(), PropertyId = id, IdentityUserId = user, Role = PropertyRole.ResidentOwner, IsActive = true, CreatedAtUtc = now });
                db.UnitOccupancies.Add(new UnitOccupancy { Id = Guid.NewGuid(), PropertyId = id, UnitId = unit, IdentityUserId = user, Role = OccupancyRole.Owner,
                    FullName = "Malik", StartDate = new DateOnly(2020, 1, 1), IsActive = true, CreatedAtUtc = now });
            }
            db.PropertyMemberships.Add(new PropertyMembership { Id = Guid.NewGuid(), PropertyId = id, IdentityUserId = guard, Role = PropertyRole.Staff, IsActive = true, CreatedAtUtc = now });
            await db.SaveChangesAsync();
        }
        string Url(string path) => $"/api/site-management/v1/properties/{id}{path}";
        HttpClient me = host.Client(resident), other = host.Client(neighbour), gate = host.Client(guard), boss = host.Client(manager);

        // Visitors
        var pass = await Json(await me.PostAsJsonAsync(Url("/visitors/passes"), new
        {
            unitId = units[0], visitorName = "Kemal Usta", vehiclePlate = "34 ABC 123", validFromUtc = DateTimeOffset.UtcNow.AddMinutes(-5), validUntilUtc = DateTimeOffset.UtcNow.AddHours(4)
        }));
        Assert.Single((await Json(await me.GetAsync(Url("/visitors/passes")))).EnumerateArray());
        Assert.Empty((await Json(await other.GetAsync(Url("/visitors/passes")))).EnumerateArray());
        var atGate = Assert.Single((await Json(await gate.GetAsync(Url("/visitors/passes")))).EnumerateArray());
        Assert.Contains(" / ", atGate.GetProperty("unit").GetString());
        await Json(await gate.PostAsync(Url($"/visitors/passes/{pass.GetProperty("id").GetGuid()}/check-in"), null));
        Assert.Contains("Ziyaretçiniz geldi", await InboxTitlesAsync(resident));
        Assert.Equal(2, (await Json(await me.GetAsync(Url("/visitors/passes")))).EnumerateArray().Single().GetProperty("status").GetInt32());
        Assert.Equal(HttpStatusCode.NotFound, (await other.PostAsync(Url($"/visitors/passes/{pass.GetProperty("id").GetGuid()}/revoke"), null)).StatusCode);

        // Parcels
        var parcel = await Json(await gate.PostAsJsonAsync(Url("/parcels"), new { unitId = units[0], carrierName = "Yurtiçi", trackingCode = "YK123" }));
        Assert.Contains("Kargonuz geldi", await InboxTitlesAsync(resident));
        Assert.Single((await Json(await me.GetAsync(Url("/parcels")))).EnumerateArray());
        Assert.Empty((await Json(await other.GetAsync(Url("/parcels")))).EnumerateArray());
        Assert.Single((await Json(await gate.GetAsync(Url("/parcels?status=1")))).EnumerateArray());
        await Json(await gate.PostAsync(Url($"/parcels/{parcel.GetProperty("id").GetGuid()}/deliver"), null));
        Assert.Empty((await Json(await gate.GetAsync(Url("/parcels?status=1")))).EnumerateArray());

        // Bookings
        var hall = await Json(await boss.PostAsJsonAsync(Url("/facilities"), new { name = "Toplantı salonu", maxConcurrentCapacity = 1 }));
        var hallId = hall.GetProperty("id").GetGuid();
        Assert.Single((await Json(await me.GetAsync(Url("/facilities")))).EnumerateArray());
        var start = new DateTimeOffset(DateTime.SpecifyKind(DateTime.UtcNow.Date.AddDays(2).AddHours(12), DateTimeKind.Unspecified), TimeSpan.FromHours(3)); // a local time: stored as UTC
        var booking = await Json(await me.PostAsJsonAsync(Url("/facilities/reservations"), new { facilityId = hallId, unitId = units[0], startsAtUtc = start, endsAtUtc = start.AddHours(2) }));
        var seen = Assert.Single((await Json(await other.GetAsync(Url($"/facilities/reservations?facilityId={hallId}")))).EnumerateArray());
        Assert.Equal(JsonValueKind.Null, seen.GetProperty("unit").ValueKind);
        Assert.False(seen.GetProperty("mine").GetBoolean());
        Assert.NotNull(Assert.Single((await Json(await boss.GetAsync(Url($"/facilities/reservations?facilityId={hallId}")))).EnumerateArray()).GetProperty("unit").GetString());
        Assert.Equal(HttpStatusCode.NotFound, (await other.PostAsync(Url($"/facilities/reservations/{booking.GetProperty("id").GetGuid()}/cancel"), null)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await me.PostAsync(Url($"/facilities/reservations/{booking.GetProperty("id").GetGuid()}/cancel"), null)).StatusCode);
        Assert.Empty((await Json(await me.GetAsync(Url($"/facilities/reservations?facilityId={hallId}")))).EnumerateArray());
    }
}
