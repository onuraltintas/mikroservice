using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Notification.Domain.Entities;
using Notification.Infrastructure.Persistence;
using Notification.Infrastructure.Services;

namespace Identity.API.IntegrationTests;

// 28.11.2026: every product's in-app inbox lives in notification-service. Products publish InboxNotificationsRequestedV1;
// the platform's own inbox (App null) is left as it was.
public sealed class InboxTests
{
    private static ServiceProvider Services()
    {
        var name = Guid.NewGuid().ToString();
        var services = new ServiceCollection();
        services.AddDbContext<NotificationDbContext>(o => o.UseInMemoryDatabase(name));
        services.AddSingleton(TimeProvider.System);
        services.AddScoped<InboxOperations>();
        return services.BuildServiceProvider();
    }

    [Fact]
    public async Task A_redelivered_request_adds_nothing_and_erased_users_get_nothing()
    {
        await using var provider = Services();
        await using var scope = provider.CreateAsyncScope();
        var inbox = scope.ServiceProvider.GetRequiredService<InboxOperations>();
        var db = scope.ServiceProvider.GetRequiredService<NotificationDbContext>();
        var (a, b, erased) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        db.ErasedRecipients.Add(NotificationErasedRecipient.Create(erased, DateTime.UtcNow));
        await db.SaveChangesAsync();
        var batch = Guid.NewGuid();

        (await inbox.AddAsync(batch, "site-takip", [a, b, erased, a], "finans", "Yeni borç", "1.000,00 TL", "/panel/odemeler", "site-1", null, default)).Should().Be(2);
        (await inbox.AddAsync(batch, "site-takip", [a, b], "finans", "Yeni borç", "1.000,00 TL", "/panel/odemeler", "site-1", null, default)).Should().Be(0);
        (await inbox.AddAsync(Guid.NewGuid(), "Site Takip!", [a], "finans", "x", "y", null, null, null, default)).Should().Be(0, "the app key is checked");
        InboxOperations.ItemId(batch, a).Should().Be(InboxOperations.ItemId(batch, a)).And.NotBe(InboxOperations.ItemId(batch, b));
        (await db.Notifications.CountAsync()).Should().Be(2);
    }

    [Fact]
    public async Task A_user_sees_and_reads_only_their_own_items_of_that_app_and_scope()
    {
        await using var provider = Services();
        await using var scope = provider.CreateAsyncScope();
        var inbox = scope.ServiceProvider.GetRequiredService<InboxOperations>();
        var db = scope.ServiceProvider.GetRequiredService<NotificationDbContext>();
        var (me, other) = (Guid.NewGuid(), Guid.NewGuid());
        await inbox.AddAsync(Guid.NewGuid(), "site-takip", [me, other], "duyuru", "Su kesintisi", "Yarın", "/panel/duyurular", "site-1", null, default);
        await inbox.AddAsync(Guid.NewGuid(), "site-takip", [me], "finans", "Yeni borç", "500 TL", null, "site-2", null, default);
        await inbox.AddAsync(Guid.NewGuid(), "kurs", [me], "genel", "Ders", "Pazartesi", null, null, null, default);
        db.Notifications.Add(NotificationItem.Create(me, "Platform", "Davet", "Invitation"));
        await db.SaveChangesAsync();

        var all = await inbox.ListAsync(me, "site-takip", null, default);
        all.UnreadCount.Should().Be(2);
        all.Items.Select(i => i.Title).Should().BeEquivalentTo(["Su kesintisi", "Yeni borç"]);
        (await inbox.ListAsync(me, "site-takip", "site-2", default)).Items.Should().ContainSingle(i => i.Title == "Yeni borç" && i.Category == "finans");

        (await inbox.MarkReadAsync(me, "site-takip", all.Items.First(i => i.Title == "Yeni borç").Id, null, default)).Should().Be(1);
        (await inbox.MarkReadAsync(other, "site-takip", all.Items.First(i => i.Title == "Su kesintisi").Id, null, default)).Should().Be(0, "an item of someone else is not theirs to read");
        (await inbox.ListAsync(me, "site-takip", null, default)).UnreadCount.Should().Be(1);
        (await inbox.MarkReadAsync(me, "site-takip", null, null, default)).Should().Be(1);
        (await inbox.ListAsync(me, "site-takip", null, default)).UnreadCount.Should().Be(0);
        (await inbox.ListAsync(me, "kurs", null, default)).UnreadCount.Should().Be(1, "marking all is per app");
        (await db.Notifications.SingleAsync(n => n.App == null)).IsRead.Should().BeFalse("the platform inbox is untouched");
        (await db.Notifications.Where(n => n.App == "site-takip" && n.UserId == me).AllAsync(n => n.ReadAt != null)).Should().BeTrue();
    }

    [Fact]
    public async Task The_sender_gets_recipients_and_reads_per_broadcast()
    {
        await using var provider = Services();
        await using var scope = provider.CreateAsyncScope();
        var inbox = scope.ServiceProvider.GetRequiredService<InboxOperations>();
        var (broadcast, other) = (Guid.NewGuid(), Guid.NewGuid());
        var (a, b, c) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        await inbox.AddAsync(Guid.NewGuid(), "site-takip", [a, b, c], "duyuru", "Genel kurul", "15 Aralık", null, "site-1", broadcast, default);
        await inbox.AddAsync(Guid.NewGuid(), "kurs", [a], "duyuru", "Başka ürün", "x", null, null, other, default);
        await inbox.MarkReadAsync(a, "site-takip", null, null, default);
        await inbox.MarkReadAsync(b, "site-takip", null, null, default);

        var reads = await inbox.GroupReadsAsync("site-takip", [broadcast, other], default);
        reads.Should().ContainSingle().Which.Should().Be(new InboxGroupReads(broadcast, 3, 2));
    }
}
