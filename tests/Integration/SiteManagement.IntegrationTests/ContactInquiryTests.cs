using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace SiteManagement.IntegrationTests;

/// <summary>28.11.2026: messages from the contact page reach the company address and are answered from the admin panel.</summary>
[Collection(SiteManagementCollection.Name)]
public sealed class ContactInquiryTests(SiteManagementHost host)
{
    private const string Form = "/api/site-management/v1/cms/inquiries";

    private async Task<List<JsonElement>> EmailsToAsync(string recipient)
    {
        await using var db = host.NewDb();
        var bodies = await db.Set<MassTransit.EntityFrameworkCoreIntegration.OutboxMessage>().AsNoTracking()
            .Where(m => m.MessageType.Contains("SiteManagementEmailRequestedV1")).Select(m => m.Body).ToListAsync();
        return bodies.Select(b => JsonDocument.Parse(b).RootElement.GetProperty("message").Clone())
            .Where(m => m.GetProperty("recipientEmail").GetString() == recipient).ToList();
    }

    [Fact]
    public async Task A_message_tells_the_company_and_the_admin_answers_it_by_e_mail()
    {
        var sender = $"ali.{Guid.NewGuid():N}@example.com";
        var created = await host.Factory.CreateClient().PostAsJsonAsync(Form, new
        {
            fullName = "Ali Veli", email = sender, phoneNumber = "0532 000 00 00", propertyName = "Gül Sitesi", estimatedUnitCount = 48, message = "Demo istiyoruz.\nSalı uygun."
        });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var id = JsonDocument.Parse(await created.Content.ReadAsStringAsync()).RootElement.GetProperty("id").GetGuid();

        // The company address (support e-mail of the company details) hears of it; replying answers the sender.
        var toCompany = (await EmailsToAsync("info@onalotomasyon.com")).Last(m => m.GetProperty("replyTo").GetString() == sender);
        Assert.Contains("Ali Veli", toCompany.GetProperty("subject").GetString());
        Assert.Equal("", toCompany.GetProperty("preferencesUrl").GetString());

        var admin = host.Client(host.SystemAdmin, systemAdmin: true);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsJsonAsync($"/api/site-management/v1/admin/cms/inquiries/{id}/reply", new { body = " " })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await host.Client(Guid.NewGuid()).PostAsJsonAsync($"/api/site-management/v1/admin/cms/inquiries/{id}/reply", new { body = "Merhaba" })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await admin.PostAsJsonAsync($"/api/site-management/v1/admin/cms/inquiries/{Guid.NewGuid()}/reply", new { body = "Merhaba" })).StatusCode);

        var reply = await admin.PostAsJsonAsync($"/api/site-management/v1/admin/cms/inquiries/{id}/reply", new { body = "Salı 14:00 uygun.\nGörüşmek üzere." });
        Assert.Equal(HttpStatusCode.OK, reply.StatusCode);

        var answer = Assert.Single(await EmailsToAsync(sender));
        Assert.Equal("info@onalotomasyon.com", answer.GetProperty("replyTo").GetString());
        var paragraphs = answer.GetProperty("paragraphs").EnumerateArray().Select(p => p.GetString()).ToList();
        Assert.Equal("Merhaba Ali Veli,", paragraphs[0]);
        Assert.Contains("Salı 14:00 uygun.", paragraphs);
        Assert.Contains(paragraphs, p => p!.Contains("Demo istiyoruz."));

        var list = JsonDocument.Parse(await admin.GetStringAsync("/api/site-management/v1/admin/cms/inquiries")).RootElement;
        var item = list.EnumerateArray().First(x => x.GetProperty("id").GetGuid() == id);
        Assert.True(item.GetProperty("isReviewed").GetBoolean());
        var replies = item.GetProperty("replies").EnumerateArray().ToList();
        Assert.Single(replies);
        Assert.StartsWith("Salı 14:00", replies[0].GetProperty("body").GetString());
    }

    [Fact]
    public async Task The_form_refuses_what_the_database_would_not_keep()
    {
        var client = host.Factory.CreateClient();
        foreach (var body in new object[]
                 {
                     new { fullName = new string('A', 141), email = "a@b.co", message = "x" },
                     new { fullName = "A", email = "yanlis", message = "x" },
                     new { fullName = "A", email = "a@b.co", message = new string('m', 2001) },
                     new { fullName = "A", email = "a@b.co", message = "x", phoneNumber = new string('5', 33) }
                 })
        {
            var r = await client.PostAsJsonAsync(Form, body);
            Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
            Assert.False(string.IsNullOrWhiteSpace(JsonDocument.Parse(await r.Content.ReadAsStringAsync()).RootElement.GetProperty("message").GetString()));
        }
    }

    [Fact]
    public async Task A_bot_filling_the_hidden_field_is_told_sent_and_nothing_is_kept()
    {
        var email = $"bot.{Guid.NewGuid():N}@example.com";
        var r = await host.Factory.CreateClient().PostAsJsonAsync(Form, new { fullName = "Bot", email, message = "spam", website = "https://spam.example" });
        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        await using var db = host.NewDb();
        Assert.False(await db.ContactInquiries.AnyAsync(x => x.Email == email));
        Assert.Empty(await EmailsToAsync(email));
    }

    [Fact]
    public async Task A_message_whose_robot_check_fails_is_refused()
    {
        using var factory = host.Factory.WithWebHostBuilder(b => b.ConfigureTestServices(s =>
        {
            s.RemoveAll<SiteManagement.API.ContactCaptcha>();
            s.AddSingleton<SiteManagement.API.ContactCaptcha, RefusingCaptcha>();
        }));
        var email = $"r.{Guid.NewGuid():N}@example.com";
        var r = await factory.CreateClient().PostAsJsonAsync(Form, new { fullName = "Ayşe", email, message = "Merhaba", captchaToken = "bad" });
        Assert.Equal(HttpStatusCode.Forbidden, r.StatusCode);
        Assert.Equal("Captcha.Failed", JsonDocument.Parse(await r.Content.ReadAsStringAsync()).RootElement.GetProperty("code").GetString());
        await using var db = host.NewDb();
        Assert.False(await db.ContactInquiries.AnyAsync(x => x.Email == email));
    }

    private sealed class RefusingCaptcha() : SiteManagement.API.ContactCaptcha(new HttpClient(),
        new Microsoft.Extensions.Configuration.ConfigurationBuilder().Build(), null!, null!)
    {
        public override Task<bool> AcceptedAsync(string? token, CancellationToken ct) => Task.FromResult(false);
    }
}
