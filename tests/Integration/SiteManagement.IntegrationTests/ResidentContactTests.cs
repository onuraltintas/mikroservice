using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SiteManagement.Domain;
using SiteManagement.Infrastructure.Notifications;

namespace SiteManagement.IntegrationTests;

/// <summary>
/// 14.12.2026: residents with no app account get the finance messages by SMS and e-mail at the phone and address on their
/// resident record, with a personal payment link; one message per person and day; the manager sees what went out; a
/// person can stop the messages from the link, the manager from the resident record.
/// </summary>
[Collection(SiteManagementCollection.Name)]
public sealed class ResidentContactTests(SiteManagementHost host)
{
    private static DateOnly Today => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, TimeZoneInfo.FindSystemTimeZoneById("Europe/Istanbul")).DateTime);

    private static async Task<JsonElement> Json(HttpResponseMessage response)
    {
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, $"{(int)response.StatusCode}: {text}");
        return text.Length == 0 ? default : JsonDocument.Parse(text).RootElement.Clone();
    }

    private async Task<List<JsonElement>> BusAsync(string type, Guid propertyId)
    {
        await using var db = host.NewDb();
        var bodies = await db.Set<MassTransit.EntityFrameworkCoreIntegration.OutboxMessage>().AsNoTracking()
            .Where(m => m.MessageType.Contains(type)).Select(m => m.Body).ToListAsync();
        return bodies.Select(b => JsonDocument.Parse(b).RootElement.GetProperty("message").Clone())
            .Where(m => m.TryGetProperty("propertyId", out var p) && p.ValueKind == JsonValueKind.String && p.GetGuid() == propertyId).ToList();
    }

    private async Task FlushAsync()
    {
        await using var scope = host.Factory.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<NotificationOperations>().FlushOutboxAsync(CancellationToken.None);
    }

    [Fact]
    public async Task A_resident_without_an_account_is_reminded_once_by_SMS_and_e_mail_and_can_pay_or_stop_from_the_link()
    {
        var manager = Guid.NewGuid();
        var id = await host.SetupAsync(manager, $"Iletisim {Guid.NewGuid():N}"[..14], units: 2);
        Guid unit, tenant, account;
        await using (var db = host.NewDb())
        {
            var acc = await db.FinancialAccounts.FirstAsync(a => a.PropertyId == id);
            acc.IsActive = true; acc.ShowToResidents = true; acc.Iban = "TR000000000000000000000001"; acc.BankName = "Deneme Bankası";
            account = acc.Id;
            unit = (await db.Units.Where(u => u.PropertyId == id).OrderBy(u => u.UnitNumber).FirstAsync()).Id;
            var p = await db.Properties.FirstAsync(x => x.Id == id);
            p.SmsMonthlyLimit = 10; p.SmsBeforeDue = true; p.SmsOverdue = true; p.SmsPaymentReceived = true; p.ReminderDaysBefore = 3; p.NotifyNewCharges = true;
            tenant = Guid.NewGuid();
            db.UnitOccupancies.Add(new UnitOccupancy { Id = tenant, PropertyId = id, UnitId = unit, Role = OccupancyRole.Tenant, FullName = "Ayşe Hesapsız Kaya",
                PhoneNumber = "0532 111 22 33", Email = "ayse@ornek.com", StartDate = new DateOnly(2020, 1, 1), IsActive = true, CreatedAtUtc = DateTimeOffset.UtcNow });
            await db.SaveChangesAsync();
        }
        var client = host.Client(manager);
        string Url(string path) => $"/api/site-management/v1/properties/{id}{path}";
        var types = await Json(await client.GetAsync(Url("/charge-types")));
        var aidat = types.EnumerateArray().First(t => t.GetProperty("code").GetString() == "AIDAT").GetProperty("id").GetGuid();
        var due = Today.AddDays(3);
        foreach (var (amount, text) in new[] { (1_500_00L, "Aidat"), (2_000_00L, "Yakıt") })
            await Json(await client.PostAsJsonAsync(Url("/charges"), new
            {
                chargeTypeId = aidat, method = 1, amountMinorUnits = amount, period = $"{due:yyyy-MM}", dueDate = $"{due:yyyy-MM-dd}", description = text,
                scope = new { unitIds = new[] { unit } }, publish = true
            }));
        await FlushAsync();

        // The new charges reach her by e-mail with a personal link (no SMS for a new charge).
        var mails = await BusAsync("SiteManagementEmailRequestedV1", id);
        Assert.Equal(2, mails.Count(m => m.GetProperty("recipientEmail").GetString() == "ayse@ornek.com"));
        Assert.All(mails, m => Assert.Contains("/o/", m.GetProperty("actionUrl").GetString()));

        // Three days before the due date: both charges in one SMS and one e-mail.
        await Json(await client.PostAsync(Url("/reminders/run-due-check"), null));
        var texts = await BusAsync("SiteManagementTextRequestedV1", id);
        var sms = Assert.Single(texts);
        Assert.Equal("5321112233", sms.GetProperty("recipientPhone").GetString());
        var body = sms.GetProperty("body").GetString()!;
        Assert.True(body.Length <= SmsKinds.MaxLength, body);
        Assert.Contains("toplam kalan 3.500,00 TL", body);
        var token = body[(body.LastIndexOf("/o/", StringComparison.Ordinal) + 3)..];
        Assert.Equal(12, token.Length);
        await Json(await client.PostAsync(Url("/reminders/run-due-check"), null));
        Assert.Single(await BusAsync("SiteManagementTextRequestedV1", id));

        // The manager sees what went out, with masked addresses.
        var messages = (await Json(await client.GetAsync(Url($"/units/{unit}/messages")))).EnumerateArray().ToArray();
        Assert.Contains(messages, m => m.GetProperty("channel").GetString() == "sms" && m.GetProperty("recipient").GetString() == "0532 *** ** 33"
            && m.GetProperty("personName").GetString() == "Ayşe Hesapsız Kaya");
        Assert.Contains(messages, m => m.GetProperty("channel").GetString() == "email" && m.GetProperty("recipient").GetString() == "a***@ornek.com");

        // The link, opened by anyone who has it: her open charges, a short name, the bank account; no card payment here.
        var anon = host.Factory.CreateClient();
        var page = await Json(await anon.GetAsync($"/api/site-management/v1/public/pay/{token}"));
        Assert.Equal("Ayşe Hesapsız K.", page.GetProperty("personName").GetString());
        Assert.Equal(3_500_00, page.GetProperty("totalMinorUnits").GetInt64());
        Assert.Equal(2, page.GetProperty("charges").GetArrayLength());
        Assert.False(page.GetProperty("cardEnabled").GetBoolean());
        Assert.Equal("TR000000000000000000000001", page.GetProperty("accounts")[0].GetProperty("iban").GetString());
        var card = await anon.PostAsJsonAsync($"/api/site-management/v1/public/pay/{token}/card", new { chargeIds = (Guid[]?)null });
        Assert.Equal(HttpStatusCode.BadRequest, card.StatusCode);
        Assert.Contains("Card.Disabled", await card.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.NotFound, (await anon.GetAsync("/api/site-management/v1/public/pay/yanlisbaglanti1")).StatusCode);

        // A payment texts her the receipt; after she stops the messages from the link, the next one does not.
        await Json(await client.PostAsJsonAsync(Url("/payments"), new
        {
            unitId = unit, financialAccountId = account, paymentMethod = 1, amountMinorUnits = 1_500_00L, paymentDate = $"{Today:yyyy-MM-dd}", description = "Elden"
        }));
        await FlushAsync();
        Assert.Equal(2, (await BusAsync("SiteManagementTextRequestedV1", id)).Count);

        Assert.Equal(HttpStatusCode.NoContent, (await anon.PostAsync($"/api/site-management/v1/public/pay/{token}/stop", null)).StatusCode);
        var residents = (await Json(await client.GetAsync(Url($"/units/{unit}/residents")))).EnumerateArray().ToArray();
        Assert.True(residents.Single(r => r.GetProperty("id").GetGuid() == tenant).GetProperty("noContact").GetBoolean());
        await Json(await client.PostAsJsonAsync(Url("/payments"), new
        {
            unitId = unit, financialAccountId = account, paymentMethod = 1, amountMinorUnits = 2_000_00L, paymentDate = $"{Today:yyyy-MM-dd}", description = "Elden"
        }));
        await FlushAsync();
        Assert.Equal(2, (await BusAsync("SiteManagementTextRequestedV1", id)).Count);

        // The manager can turn them back on from the resident record.
        await Json(await client.PutAsJsonAsync(Url($"/occupancies/{tenant}"), new { fullName = "Ayşe Hesapsız Kaya", phoneNumber = "0532 111 22 33", email = "ayse@ornek.com", noContact = false }));
        await using (var db = host.NewDb())
        {
            Assert.False((await db.UnitOccupancies.SingleAsync(o => o.Id == tenant)).NoContact);
            Assert.Equal(1, await db.AuditLogEntries.CountAsync(a => a.PropertyId == id && a.Action == "ContactStoppedByResident"));
            Assert.DoesNotContain(token, string.Concat(await db.PaymentLinks.Where(l => l.PropertyId == id).Select(l => l.TokenHash).ToListAsync()));
        }
    }
}
