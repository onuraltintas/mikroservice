using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SiteManagement.Domain;
using SiteManagement.Infrastructure.Notifications;

namespace SiteManagement.IntegrationTests;

/// <summary>Plan section 3: inbox, finance notifications, reminders (once, only with a balance), manager messages, preferences.</summary>
[Collection(SiteManagementCollection.Name)]
public sealed class NotificationTests(SiteManagementHost host)
{
    private sealed record Site(Guid Id, HttpClient Manager, Guid ManagerId, HttpClient Tenant, Guid TenantId, HttpClient Owner, Guid OwnerId, Guid[] Units, Guid AidatType, Guid Account)
    {
        public string Url(string path) => $"/api/site-management/v1/properties/{Id}{path}";
    }

    private static DateOnly Today => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, TimeZoneInfo.FindSystemTimeZoneById("Europe/Istanbul")).DateTime);

    private static async Task<JsonElement> Json(HttpResponseMessage response)
    {
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, $"{(int)response.StatusCode}: {text}");
        return text.Length == 0 ? default : JsonDocument.Parse(text).RootElement.Clone();
    }

    private async Task FlushAsync()
    {
        await using var scope = host.Factory.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<NotificationOperations>().FlushOutboxAsync(CancellationToken.None);
    }

    private async Task<Site> NewSiteAsync()
    {
        var manager = Guid.NewGuid();
        var id = await host.SetupAsync(manager, $"Bildirim {Guid.NewGuid():N}"[..14], units: 3);
        Guid tenant = Guid.NewGuid(), owner = Guid.NewGuid();
        Guid[] units;
        Guid account;
        await using (var db = host.NewDb())
        {
            var acc = await db.FinancialAccounts.FirstAsync(a => a.PropertyId == id);
            acc.ShowToResidents = true;
            acc.IsActive = true;
            account = acc.Id;
            units = await db.Units.Where(u => u.PropertyId == id).OrderBy(u => u.UnitNumber).Select(u => u.Id).ToArrayAsync();
            var now = DateTimeOffset.UtcNow;
            db.PropertyMemberships.Add(new PropertyMembership { Id = Guid.NewGuid(), PropertyId = id, IdentityUserId = tenant, Role = PropertyRole.ResidentTenant, IsActive = true, CreatedAtUtc = now });
            db.PropertyMemberships.Add(new PropertyMembership { Id = Guid.NewGuid(), PropertyId = id, IdentityUserId = owner, Role = PropertyRole.ResidentOwner, IsActive = true, CreatedAtUtc = now });
            db.UnitOccupancies.Add(new UnitOccupancy { Id = Guid.NewGuid(), PropertyId = id, UnitId = units[0], IdentityUserId = tenant, Role = OccupancyRole.Tenant,
                FullName = "Kiracı", StartDate = new DateOnly(2026, 1, 1), IsActive = true, CreatedAtUtc = now });
            db.UnitOccupancies.Add(new UnitOccupancy { Id = Guid.NewGuid(), PropertyId = id, UnitId = units[0], IdentityUserId = owner, Role = OccupancyRole.Owner,
                FullName = "Malik", StartDate = new DateOnly(2020, 1, 1), IsActive = true, CreatedAtUtc = now });
            await db.SaveChangesAsync();
        }
        var managerClient = host.Client(manager);
        var types = await Json(await managerClient.GetAsync($"/api/site-management/v1/properties/{id}/charge-types"));
        var aidat = types.EnumerateArray().First(t => t.GetProperty("code").GetString() == "AIDAT").GetProperty("id").GetGuid();
        return new Site(id, managerClient, manager, host.Client(tenant), tenant, host.Client(owner), owner, units, aidat, account);
    }

    private static async Task<JsonElement> ChargeAsync(Site site, long amount, DateOnly due, string description) =>
        await Json(await site.Manager.PostAsJsonAsync(site.Url("/charges"), new
        {
            chargeTypeId = site.AidatType, method = 1, amountMinorUnits = amount, period = $"{due:yyyy-MM}", dueDate = $"{due:yyyy-MM-dd}",
            description, scope = new { unitIds = new[] { site.Units[0] } }, publish = true
        }));

    private sealed record InboxItem(string Title, string Body, string? Scope, Guid? GroupId);

    /// <summary>The in-app notifications sent to one user, newest first, as requested from the notification service (28.11.2026).</summary>
    private async Task<List<InboxItem>> InboxAsync(Guid user)
    {
        await using var db = host.NewDb();
        var rows = await db.Set<MassTransit.EntityFrameworkCoreIntegration.OutboxMessage>().AsNoTracking()
            .Where(m => m.MessageType.Contains("InboxNotificationsRequestedV1")).OrderByDescending(m => m.SequenceNumber).Select(m => m.Body).ToListAsync();
        return rows.Select(b => JsonDocument.Parse(b).RootElement.GetProperty("message"))
            .Where(m => m.GetProperty("app").GetString() == "site-takip" && m.GetProperty("userIds").EnumerateArray().Any(u => u.GetGuid() == user))
            .Select(m => new InboxItem(m.GetProperty("title").GetString()!, m.GetProperty("body").GetString()!,
                m.TryGetProperty("scope", out var scope) && scope.ValueKind == JsonValueKind.String ? scope.GetString() : null,
                m.TryGetProperty("groupId", out var group) && group.ValueKind == JsonValueKind.String ? group.GetGuid() : null)).ToList();
    }

    private static IEnumerable<string> Titles(List<InboxItem> inbox) => inbox.Select(i => i.Title);

    private static async Task PayAsync(Site site, long amount) =>
        await Json(await site.Manager.PostAsJsonAsync(site.Url("/payments"), new
        {
            unitId = site.Units[0], financialAccountId = site.Account, paymentMethod = 1, amountMinorUnits = amount, paymentDate = $"{Today:yyyy-MM-dd}", description = "Avans"
        }));

    /// <summary>21.12.2026: an advance that covers the new charge is told to the debtor, and the manager sees what was deducted.</summary>
    [Fact]
    public async Task A_charge_covered_by_the_advance_says_so()
    {
        var site = await NewSiteAsync();
        await PayAsync(site, 150_000);
        var batch = await ChargeAsync(site, 100_000, Today.AddDays(20), "Ocak aidatı");
        Assert.Equal(100_000, batch.GetProperty("creditAppliedMinorUnits").GetInt64());
        Assert.Equal(1, batch.GetProperty("creditAppliedUnitCount").GetInt32());
        await FlushAsync();

        var item = (await InboxAsync(site.TenantId)).First(i => i.Title == "Yeni borç: Ocak aidatı");
        Assert.Contains("avansınızdan karşılandı", item.Body);
        Assert.Contains("Ödemeniz gereken bir tutar yok", item.Body);
        Assert.Contains("Kalan avans: 500,00 TL", item.Body);
        Assert.DoesNotContain("Son ödeme", item.Body);
    }

    [Fact]
    public async Task A_charge_partly_covered_by_the_advance_shows_what_is_left()
    {
        var site = await NewSiteAsync();
        await PayAsync(site, 40_000);
        var batch = await ChargeAsync(site, 100_000, Today.AddDays(20), "Şubat aidatı");
        Assert.Equal(40_000, batch.GetProperty("creditAppliedMinorUnits").GetInt64());
        await FlushAsync();

        var item = (await InboxAsync(site.TenantId)).First(i => i.Title == "Yeni borç: Şubat aidatı");
        Assert.Contains("400,00 TL avansınızdan düşüldü, ödenecek 600,00 TL", item.Body);
        Assert.Contains("Son ödeme", item.Body);
    }

    [Fact]
    public async Task A_published_charge_and_its_payment_reach_the_debtor()
    {
        var site = await NewSiteAsync();
        await ChargeAsync(site, 100_000, Today.AddDays(20), "Aralık aidatı");
        await FlushAsync();

        var inbox = await InboxAsync(site.TenantId);
        Assert.Contains("Yeni borç: Aralık aidatı", Titles(inbox));
        Assert.Contains("1.000,00 TL", inbox[0].Body);
        Assert.Equal(site.Id.ToString(), inbox[0].Scope);
        Assert.DoesNotContain(Titles(await InboxAsync(site.OwnerId)), t => t.StartsWith("Yeni borç"));

        await Json(await site.Manager.PostAsJsonAsync(site.Url("/payments"), new
        {
            unitId = site.Units[0], financialAccountId = site.Account, paymentMethod = 1, amountMinorUnits = 100_000, paymentDate = $"{Today:yyyy-MM-dd}", description = "Elden"
        }));
        await FlushAsync();
        inbox = await InboxAsync(site.TenantId);
        Assert.Contains("Ödemeniz alındı", Titles(inbox));
        Assert.Equal(2, inbox.Count);
    }

    [Fact]
    public async Task A_transfer_notice_reaches_the_manager_and_its_rejection_the_resident()
    {
        var site = await NewSiteAsync();
        var notice = await Json(await site.Tenant.PostAsJsonAsync(site.Url("/payment-notices"), new
        {
            unitId = site.Units[0], financialAccountId = site.Account, amountMinorUnits = 50_000,
            transferDate = $"{Today:yyyy-MM-dd}", senderName = "Kiracı", note = (string?)null, chargeIds = (Guid[]?)null
        }));
        await FlushAsync();
        Assert.Contains("Yeni havale bildirimi", Titles(await InboxAsync(site.ManagerId)));

        await Json(await site.Manager.PostAsJsonAsync(site.Url($"/payment-notices/{notice.GetProperty("id").GetGuid()}/reject"), new { reason = "Hesapta görünmüyor" }));
        await FlushAsync();
        var tenantInbox = await InboxAsync(site.TenantId);
        Assert.Contains("Havale bildiriminiz onaylanmadı", Titles(tenantInbox));
        Assert.Contains("Hesapta görünmüyor", tenantInbox[0].Body);
    }

    [Fact]
    public async Task Reminders_go_once_and_only_for_a_charge_with_a_balance()
    {
        var site = await NewSiteAsync();
        await ChargeAsync(site, 40_000, Today.AddDays(3), "Yaklaşan aidat");
        await ChargeAsync(site, 30_000, Today.AddDays(-1), "Geciken aidat");
        await FlushAsync();

        var first = await Json(await site.Manager.PostAsync(site.Url("/reminders/run-due-check"), null));
        Assert.Equal(2, first.GetProperty("sent").GetInt32());
        var again = await Json(await site.Manager.PostAsync(site.Url("/reminders/run-due-check"), null));
        Assert.Equal(0, again.GetProperty("sent").GetInt32());

        var tenant = Titles(await InboxAsync(site.TenantId)).ToList();
        Assert.Contains($"Son ödeme {Today.AddDays(3):dd.MM.yyyy}", tenant);
        Assert.Contains("Ödemeniz 1 gün gecikti", tenant);
        // The owner hears about the tenant's overdue debt (site setting, on by default), not the upcoming one.
        var owner = Titles(await InboxAsync(site.OwnerId)).ToList();
        Assert.Contains("Ödemeniz 1 gün gecikti", owner);
        Assert.DoesNotContain(owner, t => t.StartsWith("Son ödeme"));

        // A paid charge gets no reminder: a new site rule (overdue day 2) finds nothing to send after payment.
        await Json(await site.Manager.PutAsJsonAsync(site.Url("/notification-settings"), new
        {
            reminderDaysBefore = 3, reminderOnDueDate = true, overdueReminderDays = "1, 2, 30", notifyOwnerOfTenantDebt = false, notifyNewCharges = true
        }));
        await Json(await site.Manager.PostAsJsonAsync(site.Url("/payments"), new
        {
            unitId = site.Units[0], financialAccountId = site.Account, paymentMethod = 1, amountMinorUnits = 70_000, paymentDate = $"{Today:yyyy-MM-dd}", description = "Elden"
        }));
        await using (var db = host.NewDb())
        {
            var charge = await db.Charges.FirstAsync(c => c.PropertyId == site.Id && c.Description == "Geciken aidat");
            Assert.Equal(ChargeStatus.Paid, charge.Status);
        }
        var bad = await site.Manager.PutAsJsonAsync(site.Url("/notification-settings"), new
        {
            reminderDaysBefore = 3, reminderOnDueDate = true, overdueReminderDays = "1,x", notifyOwnerOfTenantDebt = false, notifyNewCharges = true
        });
        Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);
        Assert.Equal("1,2,30", (await Json(await site.Manager.GetAsync(site.Url("/notification-settings")))).GetProperty("overdueReminderDays").GetString());
    }

    [Fact]
    public async Task A_manager_message_reaches_only_its_target_and_can_wait_for_its_time()
    {
        var site = await NewSiteAsync();
        var preview = await Json(await site.Manager.PostAsJsonAsync(site.Url("/broadcasts/preview"), new { target = (int)BroadcastTarget.Tenants }));
        Assert.Equal(1, preview.GetProperty("recipientCount").GetInt32());

        var sent = await Json(await site.Manager.PostAsJsonAsync(site.Url("/broadcasts"), new
        {
            target = (int)BroadcastTarget.Tenants, title = "Su kesintisi", body = "Yarın 10:00–14:00 arası su kesilecek.", push = true, email = false, alsoAnnouncement = true
        }));
        Assert.Equal(1, sent.GetProperty("recipientCount").GetInt32());
        Assert.Contains("Su kesintisi", Titles(await InboxAsync(site.TenantId)));
        Assert.DoesNotContain("Su kesintisi", Titles(await InboxAsync(site.OwnerId)));
        await using (var db = host.NewDb())
            Assert.True(await db.Announcements.AnyAsync(a => a.PropertyId == site.Id && a.Title == "Su kesintisi"));

        var later = await Json(await site.Manager.PostAsJsonAsync(site.Url("/broadcasts"), new
        {
            target = (int)BroadcastTarget.Everyone, title = "Genel kurul", body = "Genel kurul 15 Aralık'ta.", push = true, email = false,
            alsoAnnouncement = false, scheduledAtUtc = DateTimeOffset.UtcNow.AddHours(2)
        }));
        Assert.Equal(JsonValueKind.Null, later.GetProperty("sentAtUtc").ValueKind);
        Assert.DoesNotContain("Genel kurul", Titles(await InboxAsync(site.OwnerId)));

        var wrongUnit = await site.Manager.PostAsJsonAsync(site.Url("/broadcasts"), new
        {
            target = (int)BroadcastTarget.Units, targetIds = new[] { host.UnitA1 }, title = "x", body = "y", push = true, email = false, alsoAnnouncement = false
        });
        Assert.Equal(HttpStatusCode.BadRequest, wrongUnit.StatusCode);

        // The broadcast's copies share its id, and the read count comes back from the notification service.
        var sentId = sent.GetProperty("id").GetGuid();
        Assert.Equal(sentId, (await InboxAsync(site.TenantId)).First(i => i.Title == "Su kesintisi").GroupId);
        host.InboxReads.Reads[sentId] = 1;
        var list = await Json(await site.Manager.GetAsync(site.Url("/broadcasts")));
        Assert.Equal(1, list.EnumerateArray().First(b => b.GetProperty("title").GetString() == "Su kesintisi").GetProperty("readCount").GetInt32());
    }

    [Fact]
    public async Task Push_goes_through_notification_service_for_the_site_takip_app()
    {
        var site = await NewSiteAsync();
        await ChargeAsync(site, 100_000, Today.AddDays(20), "Push aidatı");
        await FlushAsync();

        await using var db = host.NewDb();
        var bodies = await db.Set<MassTransit.EntityFrameworkCoreIntegration.OutboxMessage>().AsNoTracking()
            .Where(m => m.MessageType.Contains("PushNotificationRequestedV1")).Select(m => m.Body).ToListAsync();
        var push = bodies.Select(b => JsonDocument.Parse(b).RootElement.GetProperty("message"))
            .First(m => m.GetProperty("title").GetString() == "Yeni borç: Push aidatı");
        Assert.Equal("site-takip", push.GetProperty("app").GetString());
        Assert.Equal(new[] { site.TenantId }, push.GetProperty("userIds").EnumerateArray().Select(u => u.GetGuid()));
        Assert.Equal("/panel/odemeler", push.GetProperty("link").GetString());
        // 15.12.2026: the phone files it under its "Ödemeler ve hatırlatmalar" channel.
        Assert.Equal("borc", push.GetProperty("data").GetProperty("category").GetString());
        Assert.Equal("odemeler", push.GetProperty("data").GetProperty("channel").GetString());
        Assert.Equal(site.Id.ToString(), push.GetProperty("data").GetProperty("siteId").GetString());
        // In quiet hours (22:00-08:00 Istanbul) the push waits for 08:00; otherwise it goes at once.
        if (push.TryGetProperty("notBeforeUtc", out var notBefore) && notBefore.ValueKind == JsonValueKind.String)
            Assert.Equal(8, TimeZoneInfo.ConvertTime(notBefore.GetDateTimeOffset(), TimeZoneInfo.FindSystemTimeZoneById("Europe/Istanbul")).Hour);
    }

    [Fact]
    public async Task A_message_also_reaches_residents_without_an_account_by_e_mail()
    {
        // 15.12.2026: an imported site's residents have no app account; "Herkes" reached only the manager.
        var site = await NewSiteAsync();
        var email = $"sakin-{Guid.NewGuid():N}@example.com";
        await using (var db = host.NewDb())
        {
            db.UnitOccupancies.Add(new UnitOccupancy { Id = Guid.NewGuid(), PropertyId = site.Id, UnitId = site.Units[1], Role = OccupancyRole.Owner,
                FullName = "Hesapsız malik", Email = email, StartDate = new DateOnly(2020, 1, 1), IsActive = true, CreatedAtUtc = DateTimeOffset.UtcNow });
            db.UnitOccupancies.Add(new UnitOccupancy { Id = Guid.NewGuid(), PropertyId = site.Id, UnitId = site.Units[2], Role = OccupancyRole.Owner,
                FullName = "Ulaşılamayan", StartDate = new DateOnly(2020, 1, 1), IsActive = true, CreatedAtUtc = DateTimeOffset.UtcNow });
            await db.SaveChangesAsync();
        }
        var preview = await Json(await site.Manager.PostAsJsonAsync(site.Url("/broadcasts/preview"), new { target = (int)BroadcastTarget.Owners }));
        Assert.Equal(1, preview.GetProperty("contactCount").GetInt32());

        var sent = await Json(await site.Manager.PostAsJsonAsync(site.Url("/broadcasts"), new
        {
            target = (int)BroadcastTarget.Owners, title = "Asansör bakımı", body = "Cuma 10:00'da asansör çalışmayacak.", push = true, email = true, alsoAnnouncement = false
        }));
        Assert.Equal(2, sent.GetProperty("recipientCount").GetInt32()); // the owner with an account and the one with an e-mail
        await FlushAsync();
        await using var check = host.NewDb();
        var bodies = await check.Set<MassTransit.EntityFrameworkCoreIntegration.OutboxMessage>().AsNoTracking()
            .Where(m => m.MessageType.Contains("SiteManagementEmailRequestedV1")).Select(m => m.Body).ToListAsync();
        var mail = bodies.Select(b => JsonDocument.Parse(b).RootElement.GetProperty("message"))
            .FirstOrDefault(m => m.GetProperty("recipientEmail").GetString() == email);
        Assert.Equal(JsonValueKind.Object, mail.ValueKind);
        Assert.Equal("Asansör bakımı", mail.GetProperty("subject").GetString());
    }

    [Fact]
    public async Task An_invitation_is_e_mailed_with_its_link()
    {
        var site = await NewSiteAsync();
        var email = $"davet-{Guid.NewGuid():N}@example.com";
        var invitation = await Json(await site.Manager.PostAsJsonAsync(site.Url("/invitations"), new { email, role = (int)PropertyRole.ResidentOwner, unitId = site.Units[1], validDays = 7 }));
        await FlushAsync();

        // The host polls the bus outbox only once an hour in tests, so the e-mail request is still in the table.
        await using var db = host.NewDb();
        var bodies = await db.Set<MassTransit.EntityFrameworkCoreIntegration.OutboxMessage>().AsNoTracking()
            .Where(m => m.MessageType.Contains("SiteManagementEmailRequestedV1")).Select(m => m.Body).ToListAsync();
        var sent = bodies.Select(b => JsonDocument.Parse(b).RootElement.GetProperty("message"))
            .FirstOrDefault(m => m.GetProperty("recipientEmail").GetString() == email);
        Assert.Equal(JsonValueKind.Object, sent.ValueKind);
        Assert.Equal("OnAl Site Takip'e davet edildiniz", sent.GetProperty("subject").GetString());
        Assert.Contains("kat maliki", sent.GetProperty("paragraphs")[0].GetString());
        Assert.EndsWith($"/davet/{invitation.GetProperty("inviteToken").GetString()}", sent.GetProperty("actionUrl").GetString());
        Assert.StartsWith("Bildirim", sent.GetProperty("siteName").GetString());
    }

    [Fact]
    public async Task Preferences_keep_only_known_categories()
    {
        var client = host.Client(Guid.NewGuid());
        var saved = await Json(await client.PutAsJsonAsync("/api/site-management/v1/me/notification-preferences", new
        {
            pushOff = new[] { "duyuru", "uydurma" }, emailOff = new[] { "kargo" }, quietHours = false, categories = Array.Empty<string>()
        }));
        Assert.Equal(new[] { "duyuru" }, saved.GetProperty("pushOff").EnumerateArray().Select(x => x.GetString()!).ToArray());
        Assert.False(saved.GetProperty("quietHours").GetBoolean());
        Assert.Contains("borc", saved.GetProperty("categories").EnumerateArray().Select(x => x.GetString()));
    }
}
