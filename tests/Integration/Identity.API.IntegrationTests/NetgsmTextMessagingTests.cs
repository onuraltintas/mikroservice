using System.Net;
using System.Text;
using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Notification.Application.Configuration;
using Notification.Domain.Entities;
using Notification.Infrastructure.Persistence;
using Notification.Infrastructure.Services;

namespace Identity.API.IntegrationTests;

// 28.11.2026: SMS through the platform's single Netgsm account (REST v2). The admin sets the account; only the listed
// products' texts go out; temporary failures wait and retry, permanent ones and stale texts are dropped.
public sealed class NetgsmTextMessagingTests
{
    private static readonly TextProviderAccount Account = new("8501234567", "api-sifre", "ONALSITE");

    private sealed class FakeHandler(Func<HttpRequestMessage, string?, HttpResponseMessage> reply) : HttpMessageHandler
    {
        public List<(HttpRequestMessage Request, string? Body)> Calls { get; } = [];
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var body = request.Content is null ? null : await request.Content.ReadAsStringAsync(ct);
            Calls.Add((request, body));
            return reply(request, body);
        }
    }

    private static HttpResponseMessage Json(HttpStatusCode status, string json) => new(status) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

    private static (NetgsmTextMessageProvider Provider, FakeHandler Handler) Netgsm(Func<HttpRequestMessage, string?, HttpResponseMessage> reply)
    {
        var handler = new FakeHandler(reply);
        return (new NetgsmTextMessageProvider(new HttpClient(handler) { BaseAddress = new Uri(NetgsmTextMessageProvider.BaseAddress) }), handler);
    }

    [Fact]
    public async Task SendsAnInformationalMessageWithBasicAuthAndTheNormalizedNumber()
    {
        var (netgsm, handler) = Netgsm((_, _) => Json(HttpStatusCode.OK, """{"code":"00","jobid":"17377215342605050417149344","description":"queued"}"""));
        var result = await netgsm.SendAsync(Account, "+90 (532) 123 45 67", "Çınar Park: Ödemeniz alındı.", default);

        result.Should().Be(TextSendResult.Ok("17377215342605050417149344"));
        var (request, body) = handler.Calls.Should().ContainSingle().Subject;
        request.Method.Should().Be(HttpMethod.Post);
        request.RequestUri!.ToString().Should().Be("https://api.netgsm.com.tr/sms/rest/v2/send");
        request.Headers.Authorization!.Scheme.Should().Be("Basic");
        Encoding.UTF8.GetString(Convert.FromBase64String(request.Headers.Authorization.Parameter!)).Should().Be("8501234567:api-sifre");
        request.RequestUri.Query.Should().BeEmpty("the password never goes in the address");
        using var json = JsonDocument.Parse(body!);
        json.RootElement.GetProperty("msgheader").GetString().Should().Be("ONALSITE");
        json.RootElement.GetProperty("iysfilter").GetString().Should().Be("0", "dues and receipts are informational, not commercial");
        json.RootElement.GetProperty("encoding").GetString().Should().Be("TR");
        var message = json.RootElement.GetProperty("messages")[0];
        message.GetProperty("no").GetString().Should().Be("5321234567");
        message.GetProperty("msg").GetString().Should().Be("Çınar Park: Ödemeniz alındı.");
    }

    [Theory]
    [InlineData("30", true)]
    [InlineData("40", true)]
    [InlineData("20", true)]
    [InlineData("80", false)]
    [InlineData("85", false)]
    public async Task NetgsmErrorsAreSortedIntoPermanentAndTemporary(string code, bool permanent)
    {
        var (netgsm, _) = Netgsm((_, _) => Json(HttpStatusCode.NotAcceptable, $$"""{"code":"{{code}}","description":"err"}"""));
        var result = await netgsm.SendAsync(Account, "05321234567", "Test", default);
        result.Sent.Should().BeFalse();
        result.Permanent.Should().Be(permanent);
        result.Error.Should().StartWith($"Netgsm {code}:");
    }

    [Fact]
    public async Task ANetworkFailureIsTemporaryAndAWrongNumberNeverReachesNetgsm()
    {
        var (down, _) = Netgsm((_, _) => throw new HttpRequestException("down"));
        (await down.SendAsync(Account, "5321234567", "Test", default)).Should().Match<TextSendResult>(r => !r.Sent && !r.Permanent);

        var (netgsm, handler) = Netgsm((_, _) => Json(HttpStatusCode.OK, """{"code":"00","jobid":"1"}"""));
        (await netgsm.SendAsync(Account, "0312 123 45 67", "Test", default)).Permanent.Should().BeTrue();
        handler.Calls.Should().BeEmpty();
    }

    [Theory]
    [InlineData("5321234567", "5321234567")]
    [InlineData("05321234567", "5321234567")]
    [InlineData("+905321234567", "5321234567")]
    [InlineData("00905321234567", "5321234567")]
    [InlineData("0312 123 45 67", null)]
    [InlineData("532123456", null)]
    public void OnlyTurkishMobileNumbersAreTexted(string input, string? expected) =>
        NetgsmTextMessageProvider.NormalizePhone(input).Should().Be(expected);

    [Fact]
    public async Task OnlyListedProductsSendWhileOthersStaySuppressed()
    {
        await using var db = Db();
        var queue = new TextMessageQueue(db, Options.Create(new TextMessagingOptions { Enabled = true, Consumers = ["SiteManagementText"] }));
        await queue.QueueAsync(Guid.NewGuid(), "Sms", "SiteManagementText", "5321234567", "Çınar Park: Ödemeniz alındı.", Guid.NewGuid(), default);
        await queue.QueueAsync(Guid.NewGuid(), "Sms", "CoachingNotificationText", "5321234567", "maxkoç: seans", Guid.NewGuid(), default);
        var rows = await db.TextMessageDeliveries.AsNoTracking().ToListAsync();
        rows.Single(x => x.ConsumerType == "SiteManagementText").Status.Should().Be(TextMessageStatus.Pending);
        rows.Single(x => x.ConsumerType == "CoachingNotificationText").Should().Match<TextMessageDelivery>(x => x.Status == TextMessageStatus.Suppressed && x.Body == "");
    }

    [Fact]
    public async Task SwitchingOnChecksTheAccountAndSenderNameAndKeepsThePasswordEncrypted()
    {
        await using var db = Db();
        var (netgsm, handler) = Netgsm((request, _) => request.RequestUri!.AbsolutePath.EndsWith("/msgheader")
            ? Json(HttpStatusCode.OK, """{"code":"00","msgheaders":["ONALSITE","ONALYAZILIM"],"description":"success"}""")
            : Json(HttpStatusCode.OK, """{"code":"00","jobid":"1"}"""));
        var settings = Settings(db, netgsm);

        await settings.Invoking(x => x.SaveAsync(new TextMessagingSettingsUpdate(true, "8501234567", "BASKA", "api-sifre"), null, default))
            .Should().ThrowAsync<TextMessagingSettingsException>().WithMessage("*ONALSITE, ONALYAZILIM*");
        var view = await settings.SaveAsync(new TextMessagingSettingsUpdate(true, "8501234567", "onalsite", "api-sifre"), Guid.NewGuid(), default);

        view.Should().Match<TextMessagingSettingsView>(v => v.Enabled && v.SenderName == "ONALSITE" && v.PasswordSet && v.UserCode == "8501234567");
        var row = await db.TextMessagingSettings.AsNoTracking().SingleAsync();
        row.ProtectedPassword.Should().NotBeNullOrEmpty().And.NotContain("api-sifre");
        (await settings.AccountAsync(default)).Should().Be(new TextProviderAccount("8501234567", "api-sifre", "ONALSITE"));
        handler.Calls.Should().OnlyContain(c => c.Request.Method == HttpMethod.Get, "checking the account costs no SMS");

        // Saving again without the password keeps it; switching off needs no check.
        await settings.SaveAsync(new TextMessagingSettingsUpdate(false, null, null, null), null, default);
        (await settings.AccountAsync(default)).Should().BeNull();
        (await db.TextMessagingSettings.AsNoTracking().SingleAsync()).ProtectedPassword.Should().Be(row.ProtectedPassword);
    }

    [Fact]
    public async Task TheSenderSendsRetriesDropsAndExpires()
    {
        var replies = new Queue<HttpResponseMessage>();
        var (netgsm, handler) = Netgsm((request, _) => request.RequestUri!.AbsolutePath.EndsWith("/msgheader")
            ? Json(HttpStatusCode.OK, """{"code":"00","msgheaders":["ONALSITE"]}""") : replies.Dequeue());
        await using var services = Services(netgsm);
        var worker = services.GetRequiredService<TextMessageDeliveryWorker>();

        // Nothing is claimed while the account is not set.
        await AddAsync(services, "5321234567");
        (await worker.ProcessOnceAsync(default)).Should().BeFalse();

        await using (var scope = services.CreateAsyncScope())
            await scope.ServiceProvider.GetRequiredService<TextMessagingSettingsService>()
                .SaveAsync(new TextMessagingSettingsUpdate(true, "8501234567", "ONALSITE", "api-sifre"), null, default);

        replies.Enqueue(Json(HttpStatusCode.NotAcceptable, """{"code":"80"}"""));
        (await worker.ProcessOnceAsync(default)).Should().BeTrue();
        var row = await Single(services);
        row.Should().Match<TextMessageDelivery>(x => x.Status == TextMessageStatus.Pending && x.AttemptCount == 1 && x.NextAttemptAt > DateTime.UtcNow && x.LastError!.StartsWith("Netgsm 80"));
        (await worker.ProcessOnceAsync(default)).Should().BeFalse("it waits for its retry time");

        await using (var scope = services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<NotificationDbContext>();
            db.Entry(await db.TextMessageDeliveries.SingleAsync()).Property(x => x.NextAttemptAt).CurrentValue = DateTime.UtcNow.AddSeconds(-1);
            await db.SaveChangesAsync();
        }
        replies.Enqueue(Json(HttpStatusCode.OK, """{"code":"00","jobid":"9988"}"""));
        (await worker.ProcessOnceAsync(default)).Should().BeTrue();
        (await Single(services)).Should().Match<TextMessageDelivery>(x => x.Status == TextMessageStatus.Sent && x.ProviderMessageId == "9988" && x.Body == "" && x.AttemptCount == 2);

        // A rejected sender name is not tried again.
        await Clear(services); await AddAsync(services, "5321234567");
        replies.Enqueue(Json(HttpStatusCode.NotAcceptable, """{"code":"40"}"""));
        await worker.ProcessOnceAsync(default);
        (await Single(services)).Should().Match<TextMessageDelivery>(x => x.Status == TextMessageStatus.Failed && x.Body == "");

        // A text that waited past MaxAgeHours is dropped unsent.
        await Clear(services); await AddAsync(services, "5321234567", DateTime.UtcNow.AddHours(-25));
        (await worker.ExpireAsync(DateTime.UtcNow, default)).Should().Be(1);
        (await Single(services)).Status.Should().Be(TextMessageStatus.Failed);
        handler.Calls.Count(c => c.Request.Method == HttpMethod.Post).Should().Be(3);
    }

    private static NotificationDbContext Db(string? name = null) =>
        new(new DbContextOptionsBuilder<NotificationDbContext>().UseInMemoryDatabase(name ?? Guid.NewGuid().ToString()).Options);

    private static TextMessagingSettingsService Settings(NotificationDbContext db, ITextMessageProvider provider) =>
        new(db, new EphemeralDataProtectionProvider(), provider, Options.Create(new TextMessagingOptions { Enabled = true }), TimeProvider.System);

    private static ServiceProvider Services(ITextMessageProvider provider)
    {
        var name = Guid.NewGuid().ToString();
        var services = new ServiceCollection();
        services.AddDbContext<NotificationDbContext>(o => o.UseInMemoryDatabase(name));
        services.AddSingleton<IDataProtectionProvider>(new EphemeralDataProtectionProvider());
        services.AddSingleton(provider);
        services.AddSingleton(TimeProvider.System);
        services.AddSingleton(Options.Create(new TextMessagingOptions { Enabled = true, Consumers = ["SiteManagementText"] }));
        services.AddScoped<TextMessagingSettingsService>();
        services.AddSingleton(sp => new TextMessageDeliveryWorker(sp.GetRequiredService<IServiceScopeFactory>(),
            NullLogger<TextMessageDeliveryWorker>.Instance, sp.GetRequiredService<IOptions<TextMessagingOptions>>()));
        return services.BuildServiceProvider();
    }

    private static async Task AddAsync(ServiceProvider services, string phone, DateTime? createdAt = null)
    {
        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<NotificationDbContext>();
        db.TextMessageDeliveries.Add(TextMessageDelivery.Create(Guid.NewGuid(), "Sms", "SiteManagementText", phone, "Çınar Park: Ödemeniz alındı.",
            Guid.NewGuid(), suppressed: false, createdAt ?? DateTime.UtcNow, "Netgsm"));
        await db.SaveChangesAsync();
    }

    private static async Task<TextMessageDelivery> Single(ServiceProvider services)
    {
        await using var scope = services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<NotificationDbContext>().TextMessageDeliveries.AsNoTracking().SingleAsync();
    }

    private static async Task Clear(ServiceProvider services)
    {
        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<NotificationDbContext>();
        db.TextMessageDeliveries.RemoveRange(await db.TextMessageDeliveries.ToListAsync());
        await db.SaveChangesAsync();
    }
}
