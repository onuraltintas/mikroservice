using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SiteManagement.Domain;
using SiteManagement.Infrastructure.Notifications;

namespace SiteManagement.IntegrationTests;

/// <summary>
/// SMS (28.11.2026): one OnAl Netgsm account; the system admin gives each site a monthly allowance, the manager turns
/// each message kind on, and a user can turn SMS off per topic. Site Takip hands notification-service one text per person.
/// </summary>
[Collection(SiteManagementCollection.Name)]
public sealed class SmsTests(SiteManagementHost host)
{
    private sealed record Site(Guid Id, HttpClient Manager, HttpClient Tenant, Guid TenantId, Guid OwnerId, Guid[] Units, Guid AidatType, Guid Account)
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

    private async Task<Site> NewSiteAsync(int smsLimit, string tenantPhone = "0532 111 22 33", string? ownerPhone = "+90 533 444 55 66")
    {
        var manager = Guid.NewGuid();
        var id = await host.SetupAsync(manager, $"Sms {Guid.NewGuid():N}"[..12], units: 2);
        Guid tenant = Guid.NewGuid(), owner = Guid.NewGuid();
        Guid[] units;
        Guid account;
        await using (var db = host.NewDb())
        {
            var acc = await db.FinancialAccounts.FirstAsync(a => a.PropertyId == id);
            acc.IsActive = true;
            account = acc.Id;
            units = await db.Units.Where(u => u.PropertyId == id).OrderBy(u => u.UnitNumber).Select(u => u.Id).ToArrayAsync();
            var now = DateTimeOffset.UtcNow;
            foreach (var (user, role, occupancy, phone) in new[] { (tenant, PropertyRole.ResidentTenant, OccupancyRole.Tenant, tenantPhone), (owner, PropertyRole.ResidentOwner, OccupancyRole.Owner, ownerPhone) })
            {
                db.PropertyMemberships.Add(new PropertyMembership { Id = Guid.NewGuid(), PropertyId = id, IdentityUserId = user, Role = role, IsActive = true, CreatedAtUtc = now });
                db.UnitOccupancies.Add(new UnitOccupancy { Id = Guid.NewGuid(), PropertyId = id, UnitId = units[0], IdentityUserId = user, Role = occupancy,
                    FullName = occupancy.ToString(), StartDate = new DateOnly(2020, 1, 1), IsActive = true, CreatedAtUtc = now });
                if (!await db.UserProfiles.AnyAsync(p => p.IdentityUserId == user))
                    db.UserProfiles.Add(new SiteUserProfile { Id = Guid.NewGuid(), IdentityUserId = user, FullName = occupancy.ToString(), PhoneNumber = phone, CreatedAtUtc = now, UpdatedAtUtc = now });
            }
            (await db.Properties.FirstAsync(p => p.Id == id)).SmsMonthlyLimit = smsLimit;
            await db.SaveChangesAsync();
        }
        var client = host.Client(manager);
        var types = await Json(await client.GetAsync($"/api/site-management/v1/properties/{id}/charge-types"));
        var aidat = types.EnumerateArray().First(t => t.GetProperty("code").GetString() == "AIDAT").GetProperty("id").GetGuid();
        return new Site(id, client, host.Client(tenant), tenant, owner, units, aidat, account);
    }

    private static async Task SwitchAsync(Site site, bool before = false, bool overdue = false, bool payment = false, bool broadcast = false) =>
        await Json(await site.Manager.PutAsJsonAsync(site.Url("/notification-settings"), new
        {
            reminderDaysBefore = 3, reminderOnDueDate = true, overdueReminderDays = "1,7,30", notifyOwnerOfTenantDebt = true, notifyNewCharges = true,
            smsBeforeDue = before, smsOverdue = overdue, smsPaymentReceived = payment, smsBroadcast = broadcast
        }));

    private static async Task PayAsync(Site site, long amount) =>
        await Json(await site.Manager.PostAsJsonAsync(site.Url("/payments"), new
        {
            unitId = site.Units[0], financialAccountId = site.Account, paymentMethod = 1, amountMinorUnits = amount, paymentDate = $"{Today:yyyy-MM-dd}", description = "Elden"
        }));

    private static async Task ChargeAsync(Site site, long amount, DateOnly due, string description) =>
        await Json(await site.Manager.PostAsJsonAsync(site.Url("/charges"), new
        {
            chargeTypeId = site.AidatType, method = 1, amountMinorUnits = amount, period = $"{due:yyyy-MM}", dueDate = $"{due:yyyy-MM-dd}",
            description, scope = new { unitIds = new[] { site.Units[0] } }, publish = true
        }));

    /// <summary>The SMS requests waiting in the bus outbox for this site (the test host polls it only hourly).</summary>
    private async Task<List<JsonElement>> TextsAsync(Guid propertyId)
    {
        await using var db = host.NewDb();
        var bodies = await db.Set<MassTransit.EntityFrameworkCoreIntegration.OutboxMessage>().AsNoTracking()
            .Where(m => m.MessageType.Contains("SiteManagementTextRequestedV1")).Select(m => m.Body).ToListAsync();
        return bodies.Select(b => JsonDocument.Parse(b).RootElement.GetProperty("message").Clone())
            .Where(m => m.GetProperty("propertyId").GetGuid() == propertyId).ToList();
    }

    [Fact]
    public async Task Without_an_allowance_or_a_switch_no_SMS_goes()
    {
        var site = await NewSiteAsync(smsLimit: 0);
        await SwitchAsync(site, payment: true);
        await PayAsync(site, 10_000);
        await FlushAsync();
        Assert.Empty(await TextsAsync(site.Id));

        var withLimit = await NewSiteAsync(smsLimit: 10);
        await PayAsync(withLimit, 10_000);
        await FlushAsync();
        Assert.Empty(await TextsAsync(withLimit.Id));
        var settings = await Json(await withLimit.Manager.GetAsync(withLimit.Url("/notification-settings")));
        Assert.Equal(10, settings.GetProperty("smsMonthlyLimit").GetInt32());
        Assert.False(settings.GetProperty("smsPaymentReceived").GetBoolean());
    }

    [Fact]
    public async Task A_payment_texts_the_debtor_once_with_a_short_message_and_counts_against_the_month()
    {
        var site = await NewSiteAsync(smsLimit: 10);
        await SwitchAsync(site, payment: true);
        await ChargeAsync(site, 125_000, Today.AddDays(10), "Kasım aidatı");
        await PayAsync(site, 125_000);
        await FlushAsync();

        // The receipt goes to the debtor (the tenant), as the in-app notice does; the owner is not texted.
        var text = Assert.Single(await TextsAsync(site.Id));
        Assert.Equal("5321112233", text.GetProperty("recipientPhone").GetString());
        Assert.Equal(site.TenantId, text.GetProperty("recipientUserId").GetGuid());
        var body = text.GetProperty("body").GetString()!;
        Assert.StartsWith("Sms ", body);
        Assert.Contains("Ödemeniz alındı. 1.250,00 TL tahsil edildi.", body);
        Assert.True(body.Length <= SmsKinds.MaxLength);

        var settings = await Json(await site.Manager.GetAsync(site.Url("/notification-settings")));
        Assert.Equal(1, settings.GetProperty("smsUsedThisMonth").GetInt32());
    }

    [Fact]
    public async Task A_user_can_turn_SMS_off_and_one_without_a_mobile_number_gets_none()
    {
        var site = await NewSiteAsync(smsLimit: 10, ownerPhone: "0312 123 45 67");
        await SwitchAsync(site, payment: true);
        var prefs = await Json(await site.Tenant.GetAsync("/api/site-management/v1/me/notification-preferences"));
        Assert.Equal(new[] { "hatirlatma", "odeme", "duyuru" }, prefs.GetProperty("smsCategories").EnumerateArray().Select(c => c.GetString()));
        await Json(await site.Tenant.PutAsJsonAsync("/api/site-management/v1/me/notification-preferences", new
        {
            pushOff = Array.Empty<string>(), emailOff = Array.Empty<string>(), quietHours = true, categories = Array.Empty<string>(), smsOff = new[] { "odeme", "uydurma" }
        }));
        // An older client that does not send smsOff keeps the choice.
        var kept = await Json(await site.Tenant.PutAsJsonAsync("/api/site-management/v1/me/notification-preferences", new
        {
            pushOff = Array.Empty<string>(), emailOff = Array.Empty<string>(), quietHours = false, categories = Array.Empty<string>()
        }));
        Assert.Equal(new[] { "odeme" }, kept.GetProperty("smsOff").EnumerateArray().Select(c => c.GetString()));

        await PayAsync(site, 10_000);
        await FlushAsync();
        Assert.Empty(await TextsAsync(site.Id));
    }

    [Fact]
    public async Task Reminders_stop_texting_when_the_month_is_used_up()
    {
        var site = await NewSiteAsync(smsLimit: 1);
        await SwitchAsync(site, overdue: true);
        await ChargeAsync(site, 30_000, Today.AddDays(-1), "Geciken aidat");
        await FlushAsync();
        await Json(await site.Manager.PostAsync(site.Url("/reminders/run-due-check"), null));

        // Tenant and owner both hear about the overdue debt in the app; only one SMS fits the allowance.
        Assert.Single(await TextsAsync(site.Id));
        await using var db = host.NewDb();
        Assert.Equal(1, await db.SmsDispatches.CountAsync(d => d.PropertyId == site.Id && d.Kind == SmsKinds.Overdue));
    }

    [Fact]
    public async Task A_broadcast_by_SMS_needs_the_switch_and_enough_allowance()
    {
        var site = await NewSiteAsync(smsLimit: 1);
        var message = new { target = 1, targetIds = (Guid[]?)null, title = "Su kesintisi", body = "Yarın 10:00-14:00 arası su kesilecek.",
            push = true, email = false, alsoAnnouncement = false, scheduledAtUtc = (DateTimeOffset?)null, sms = true };

        var off = await site.Manager.PostAsJsonAsync(site.Url("/broadcasts"), message);
        Assert.Equal(HttpStatusCode.BadRequest, off.StatusCode);
        Assert.Contains("Broadcast.SmsOff", await off.Content.ReadAsStringAsync());

        await SwitchAsync(site, broadcast: true);
        var preview = await Json(await site.Manager.PostAsJsonAsync(site.Url("/broadcasts/preview"), new { target = 1, targetIds = (Guid[]?)null }));
        Assert.True(preview.GetProperty("smsAllowed").GetBoolean());
        Assert.Equal(2, preview.GetProperty("smsRecipientCount").GetInt32());
        Assert.Equal(1, preview.GetProperty("smsRemaining").GetInt32());

        var tooMany = await site.Manager.PostAsJsonAsync(site.Url("/broadcasts"), message);
        Assert.Equal(HttpStatusCode.BadRequest, tooMany.StatusCode);
        Assert.Contains("Broadcast.SmsLimit", await tooMany.Content.ReadAsStringAsync());

        await using (var db = host.NewDb())
        {
            (await db.Properties.FirstAsync(p => p.Id == site.Id)).SmsMonthlyLimit = 5;
            await db.SaveChangesAsync();
        }
        var sent = await Json(await site.Manager.PostAsJsonAsync(site.Url("/broadcasts"), message));
        Assert.True(sent.GetProperty("sms").GetBoolean());
        var texts = await TextsAsync(site.Id);
        Assert.Equal(2, texts.Count);
        Assert.All(texts, t => Assert.Contains("Su kesintisi. Yarın 10:00-14:00 arası su kesilecek.", t.GetProperty("body").GetString()));
    }

    [Fact]
    public async Task The_system_admin_sets_the_allowance_and_sees_the_use()
    {
        var site = await NewSiteAsync(smsLimit: 0);
        var admin = host.Client(host.SystemAdmin, systemAdmin: true);
        var list = await Json(await admin.GetAsync("/api/site-management/v1/admin/properties"));
        var row = list.EnumerateArray().First(p => p.GetProperty("id").GetGuid() == site.Id);
        var updated = await Json(await admin.PutAsJsonAsync($"/api/site-management/v1/admin/properties/{site.Id}/plan", new
        {
            planName = row.GetProperty("planName").GetString(), unitCapacityLimit = row.GetProperty("unitCapacityLimit").GetInt32(),
            status = row.GetProperty("status").GetInt32(), monthlyLateFeePercent = row.GetProperty("monthlyLateFeePercent").GetDecimal(),
            planEndsAtUtc = (DateTimeOffset?)null, trialEndsAtUtc = row.GetProperty("trialEndsAtUtc").GetDateTimeOffset(), smsMonthlyLimit = 250
        }));
        Assert.Equal(250, updated.GetProperty("smsMonthlyLimit").GetInt32());
        Assert.Equal(0, updated.GetProperty("smsUsedThisMonth").GetInt32());
        // A manager cannot raise their own allowance: the setting is read-only for them.
        await Json(await site.Manager.PutAsJsonAsync(site.Url("/notification-settings"), new
        {
            reminderDaysBefore = 3, reminderOnDueDate = true, overdueReminderDays = "1", notifyOwnerOfTenantDebt = true, notifyNewCharges = true, smsMonthlyLimit = 99999
        }));
        Assert.Equal(250, (await Json(await site.Manager.GetAsync(site.Url("/notification-settings")))).GetProperty("smsMonthlyLimit").GetInt32());
    }

    [Theory]
    [InlineData("0532 111 22 33", "5321112233")]
    [InlineData("+905321112233", "5321112233")]
    [InlineData("02121112233", null)]
    [InlineData(null, null)]
    public void Only_mobile_numbers_are_texted(string? phone, string? expected) => Assert.Equal(expected, NotificationOperations.SmsPhone(phone));

    [Fact]
    public void A_long_message_is_cut_to_one_SMS()
    {
        var text = NotificationOperations.SmsText("Çınar Park", "Duyuru", new string('a', 300) + "\n\nson");
        Assert.Equal(SmsKinds.MaxLength, text.Length);
        Assert.StartsWith("Çınar Park: Duyuru. aaa", text);
        Assert.EndsWith("…", text);
    }
}
