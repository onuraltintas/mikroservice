using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SiteManagement.Domain;
using SiteManagement.Infrastructure.Notifications;

namespace SiteManagement.IntegrationTests;

/// <summary>15.12.2026 (mobile): a request's messages and photos, and who hears of them.</summary>
[Collection(SiteManagementCollection.Name)]
public sealed class TicketThreadTests(SiteManagementHost host)
{
    private static readonly byte[] Jpeg = [0xFF, 0xD8, 0xFF, 0xE0, 0, 0x10, (byte)'J', (byte)'F', (byte)'I', (byte)'F', 0, 1, 0xFF, 0xD9];

    private static async Task<JsonElement> Json(HttpResponseMessage response)
    {
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, $"{(int)response.StatusCode}: {text}");
        return JsonDocument.Parse(text).RootElement.Clone();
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
    public async Task The_resident_and_the_manager_talk_on_a_request_with_photos_and_each_hears_of_the_other()
    {
        var manager = Guid.NewGuid();
        var id = await host.SetupAsync(manager, $"Talep {Guid.NewGuid():N}"[..14], units: 2);
        Guid tenant = Guid.NewGuid(), neighbour = Guid.NewGuid();
        Guid[] units;
        await using (var db = host.NewDb())
        {
            units = await db.Units.Where(u => u.PropertyId == id).OrderBy(u => u.UnitNumber).Select(u => u.Id).ToArrayAsync();
            var now = DateTimeOffset.UtcNow;
            foreach (var (user, unit) in new[] { (tenant, units[0]), (neighbour, units[1]) })
            {
                db.PropertyMemberships.Add(new PropertyMembership { Id = Guid.NewGuid(), PropertyId = id, IdentityUserId = user, Role = PropertyRole.ResidentTenant, IsActive = true, CreatedAtUtc = now });
                db.UnitOccupancies.Add(new UnitOccupancy { Id = Guid.NewGuid(), PropertyId = id, UnitId = unit, IdentityUserId = user, Role = OccupancyRole.Tenant,
                    FullName = "Kiracı", StartDate = new DateOnly(2026, 1, 1), IsActive = true, CreatedAtUtc = now });
            }
            await db.SaveChangesAsync();
        }
        string Url(string path) => $"/api/site-management/v1/properties/{id}{path}";
        var resident = host.Client(tenant);
        var managerClient = host.Client(manager);

        var ticket = await Json(await resident.PostAsJsonAsync(Url("/tickets"), new
        {
            unitId = units[0], category = "Arıza", title = "Musluk damlatıyor", description = "Mutfak", hasPhotoAttachment = false
        }));
        var ticketId = ticket.GetProperty("id").GetGuid();
        Assert.Contains("Yeni talep: Musluk damlatıyor", await InboxTitlesAsync(manager));

        using (var form = new MultipartFormDataContent())
        {
            var file = new ByteArrayContent(Jpeg);
            file.Headers.ContentType = new MediaTypeHeaderValue("image/jpeg");
            form.Add(file, "file", "musluk.jpg");
            await Json(await resident.PostAsync(Url($"/tickets/{ticketId}/photos"), form));
        }
        using (var form = new MultipartFormDataContent())
        {
            form.Add(new ByteArrayContent("%PDF-1.4"u8.ToArray()), "file", "x.pdf");
            Assert.Equal(HttpStatusCode.BadRequest, (await resident.PostAsync(Url($"/tickets/{ticketId}/photos"), form)).StatusCode);
        }

        var reply = await Json(await managerClient.PostAsJsonAsync(Url($"/tickets/{ticketId}/comments"), new { body = "Yarın usta gelecek." }));
        Assert.True(reply.GetProperty("fromManagement").GetBoolean());
        Assert.Contains("Talebinize yanıt: Musluk damlatıyor", await InboxTitlesAsync(tenant));
        await Json(await resident.PostAsJsonAsync(Url($"/tickets/{ticketId}/comments"), new { body = "Teşekkürler, evdeyim." }));
        Assert.Contains("Talebe mesaj: Musluk damlatıyor", await InboxTitlesAsync(manager));

        var thread = await Json(await resident.GetAsync(Url($"/tickets/{ticketId}/thread")));
        Assert.Equal(2, thread.GetProperty("ticket").GetProperty("status").GetInt32()); // the reply took it in hand
        Assert.True(thread.GetProperty("ticket").GetProperty("hasPhotoAttachment").GetBoolean());
        Assert.False(thread.GetProperty("canUpdateStatus").GetBoolean());
        var comments = thread.GetProperty("comments").EnumerateArray().ToArray();
        Assert.Equal(["Yarın usta gelecek.", "Teşekkürler, evdeyim."], comments.Select(c => c.GetProperty("body").GetString()));
        Assert.Equal([false, true], comments.Select(c => c.GetProperty("mine").GetBoolean()));
        var photo = thread.GetProperty("photos")[0].GetGuid();
        var image = await resident.GetAsync(Url($"/tickets/{ticketId}/photos/{photo}"));
        Assert.Equal("image/jpeg", image.Content.Headers.ContentType!.MediaType);
        Assert.Equal(Jpeg, await image.Content.ReadAsByteArrayAsync());

        // A neighbour sees none of it.
        var other = host.Client(neighbour);
        Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync(Url($"/tickets/{ticketId}/thread"))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await other.PostAsJsonAsync(Url($"/tickets/{ticketId}/comments"), new { body = "x" })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync(Url($"/tickets/{ticketId}/photos/{photo}"))).StatusCode);

        await Json(await managerClient.PatchAsJsonAsync(Url($"/tickets/{ticketId}/status"), new { status = 3, managerNote = "Conta değişti" }));
        Assert.Contains("Talebiniz: çözüldü", await InboxTitlesAsync(tenant));
    }
}
