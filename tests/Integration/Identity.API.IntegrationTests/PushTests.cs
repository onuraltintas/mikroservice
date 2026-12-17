using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Notification.Domain.Entities;
using Notification.Infrastructure.Persistence;
using Notification.Infrastructure.Services;

namespace Identity.API.IntegrationTests;

// 28.11.2026: push for every product lives in notification-service — one Firebase project per app, phones registered
// with the app's key, an outbox sent under a lease. Products publish PushNotificationRequestedV1.
public sealed class PushTests
{
    private static readonly string PrivateKey = RSA.Create(2048).ExportPkcs8PrivateKeyPem();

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

    /// <summary>Google token endpoint answers a token; FCM answers per device token from <paramref name="fcm"/>.</summary>
    private static (FcmPushProvider Provider, FakeHandler Handler) Fcm(Func<string, HttpResponseMessage> fcm)
    {
        var handler = new FakeHandler((request, body) => request.RequestUri!.Host == "oauth2.googleapis.com"
            ? Json(HttpStatusCode.OK, """{"access_token":"ya29.test","expires_in":3599}""")
            : fcm(JsonDocument.Parse(body!).RootElement.GetProperty("message").GetProperty("token").GetString()!));
        return (new FcmPushProvider(new HttpClient(handler), new MemoryCache(new MemoryCacheOptions()), NullLogger<FcmPushProvider>.Instance), handler);
    }

    private static readonly PushAccount Account = new("site-takip", "onal-site-takip", "push@onal.iam.gserviceaccount.com", PrivateKey);

    [Fact]
    public async Task SignsInWithTheServiceAccountAndSendsEachTokenWithTheLink()
    {
        var (fcm, handler) = Fcm(_ => Json(HttpStatusCode.OK, """{"name":"projects/x/messages/1"}"""));
        var results = await fcm.SendAsync(Account, ["token-a", "token-b"], "Ödemeniz alındı", "1.250,00 TL", new Dictionary<string, string> { ["link"] = "/panel/odemeler" }, default);

        results.Should().OnlyContain(r => r.Outcome == PushTokenOutcome.Sent).And.HaveCount(2);
        var tokenCall = handler.Calls[0];
        tokenCall.Request.RequestUri!.ToString().Should().Be(FcmPushProvider.TokenEndpoint);
        var assertion = tokenCall.Body!.Split('&').Single(p => p.StartsWith("assertion=")).Split('=')[1];
        var parts = Uri.UnescapeDataString(assertion).Split('.');
        using var rsa = RSA.Create(); rsa.ImportFromPem(PrivateKey);
        rsa.VerifyData(Encoding.UTF8.GetBytes($"{parts[0]}.{parts[1]}"), Base64Url(parts[2]), HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1)
            .Should().BeTrue("the JWT is signed with the service account's key");
        var send = handler.Calls[1];
        send.Request.RequestUri!.ToString().Should().Be("https://fcm.googleapis.com/v1/projects/onal-site-takip/messages:send");
        send.Request.Headers.Authorization!.ToString().Should().Be("Bearer ya29.test");
        using var json = JsonDocument.Parse(send.Body!);
        json.RootElement.GetProperty("message").GetProperty("data").GetProperty("link").GetString().Should().Be("/panel/odemeler");
        var message = json.RootElement.GetProperty("message");
        message.GetProperty("android").GetProperty("priority").GetString().Should().Be("HIGH", "15.12.2026: the phone rings");
        message.GetProperty("android").GetProperty("notification").GetProperty("sound").GetString().Should().Be("default");
        message.GetProperty("android").GetProperty("notification").TryGetProperty("channel_id", out _).Should().BeFalse("no channel was asked for");
        message.GetProperty("apns").GetProperty("payload").GetProperty("aps").GetProperty("sound").GetString().Should().Be("default");
        handler.Calls.Count(c => c.Request.RequestUri!.Host == "oauth2.googleapis.com").Should().Be(1, "the access token is reused");
    }

    [Fact]
    public async Task TheChannelTheAppAskedForGoesToAndroid()
    {
        var (fcm, handler) = Fcm(_ => Json(HttpStatusCode.OK, """{"name":"projects/x/messages/1"}"""));
        await fcm.SendAsync(Account, ["token-a"], "Talebiniz yanıtlandı", "Asansör", new Dictionary<string, string> { ["link"] = "/talepler", ["channel"] = "talepler" }, default);
        using var json = JsonDocument.Parse(handler.Calls[1].Body!);
        json.RootElement.GetProperty("message").GetProperty("android").GetProperty("notification").GetProperty("channel_id").GetString().Should().Be("talepler");
    }

    [Theory]
    [InlineData(HttpStatusCode.NotFound, """{"error":{"status":"NOT_FOUND","details":[{"errorCode":"UNREGISTERED"}]}}""", PushTokenOutcome.InvalidToken)]
    [InlineData(HttpStatusCode.BadRequest, """{"error":{"message":"The registration token is not a valid FCM registration token","status":"INVALID_ARGUMENT"}}""", PushTokenOutcome.InvalidToken)]
    [InlineData(HttpStatusCode.Forbidden, """{"error":{"details":[{"errorCode":"SENDER_ID_MISMATCH"}]}}""", PushTokenOutcome.InvalidToken)]
    [InlineData(HttpStatusCode.TooManyRequests, "{}", PushTokenOutcome.Temporary)]
    [InlineData(HttpStatusCode.ServiceUnavailable, "{}", PushTokenOutcome.Temporary)]
    [InlineData(HttpStatusCode.BadRequest, """{"error":{"message":"Invalid JSON payload"}}""", PushTokenOutcome.Failed)]
    public void FirebaseAnswersAreSorted(HttpStatusCode status, string body, PushTokenOutcome expected) =>
        FcmPushProvider.Classify(status, body).Should().Be(expected);

    [Fact]
    public async Task AnOldAppIsAskedToUpdate_ButAnUnknownVersionIsNot()
    {
        await using var services = Services(new FakePush());
        await using var scope = services.CreateAsyncScope();
        var push = scope.ServiceProvider.GetRequiredService<PushOperations>();
        async Task<bool> Old(string? version, PushPlatform platform = PushPlatform.Android) => (await push.VersionAsync("maxkoc", platform, version, default)).UpdateRequired;

        (await Old("1.0.0")).Should().BeFalse("the app is not set up yet");
        await push.Invoking(p => p.SaveAppAsync("maxkoc", new PushAppUpdate("maxkoç", false, MinimumAndroidVersion: "1.2"), null, default))
            .Should().ThrowAsync<PushSettingsException>().WithMessage("*1.2.0*");
        (await push.SaveAppAsync("maxkoc", new PushAppUpdate("maxkoç", false, MinimumAndroidVersion: "1.10.0"), null, default)).MinimumAndroidVersion.Should().Be("1.10.0");
        (await Old("1.9.9")).Should().BeTrue();
        (await Old("1.10.0")).Should().BeFalse();
        (await Old("1.9.9", PushPlatform.Ios)).Should().BeFalse();
        foreach (var unknown in new[] { null, "", "dev", "1.2" }) (await Old(unknown)).Should().BeFalse();

        // A form without the field keeps the limit; an empty field removes it.
        (await push.SaveAppAsync("maxkoc", new PushAppUpdate("maxkoç", false), null, default)).MinimumAndroidVersion.Should().Be("1.10.0");
        (await push.SaveAppAsync("maxkoc", new PushAppUpdate("maxkoç", false, MinimumAndroidVersion: ""), null, default)).MinimumAndroidVersion.Should().BeNull();
    }

    [Fact]
    public async Task AdminSavesTheServiceAccountEncryptedAndAPhoneMovesWithItsOwner()
    {
        await using var services = Services(new FakePush());
        await using var scope = services.CreateAsyncScope();
        var push = scope.ServiceProvider.GetRequiredService<PushOperations>();
        var db = scope.ServiceProvider.GetRequiredService<NotificationDbContext>();

        await push.Invoking(p => p.SaveAppAsync("Site Takip", new PushAppUpdate("x", false), null, default)).Should().ThrowAsync<PushSettingsException>();
        await push.Invoking(p => p.SaveAppAsync("site-takip", new PushAppUpdate("OnAl Site Takip", true), null, default))
            .Should().ThrowAsync<PushSettingsException>().WithMessage("*özel anahtar*");
        var json = JsonSerializer.Serialize(new { type = "service_account", project_id = "onal-site-takip", client_email = "push@onal.iam.gserviceaccount.com", private_key = PrivateKey });
        var view = await push.SaveAppAsync("site-takip", new PushAppUpdate("OnAl Site Takip", true, json), Guid.NewGuid(), default);
        view.Should().Match<PushAppView>(v => v.Enabled && v.PrivateKeySet && v.ProjectId == "onal-site-takip");
        (await db.PushApps.AsNoTracking().SingleAsync()).ProtectedPrivateKey.Should().NotContain("PRIVATE KEY");
        (await push.AccountAsync("site-takip", default))!.PrivateKeyPem.Should().Be(PrivateKey.Trim());

        Guid first = Guid.NewGuid(), second = Guid.NewGuid();
        var token = new string('t', 40);
        await push.RegisterDeviceAsync(first, new PushDeviceRegistration("site-takip", token, PushPlatform.Android, "Pixel"), default);
        await push.RegisterDeviceAsync(second, new PushDeviceRegistration("site-takip", token, PushPlatform.Android), default);
        var device = await db.PushDevices.AsNoTracking().SingleAsync();
        device.UserId.Should().Be(second, "a phone belongs to whoever signed in last");
        device.DeviceName.Should().Be("Pixel");
        await push.Invoking(p => p.RegisterDeviceAsync(first, new PushDeviceRegistration("site-takip", "short"), default)).Should().ThrowAsync<PushSettingsException>();
    }

    [Fact]
    public async Task TheWorkerSendsWaitsSwitchesOffDeadTokensAndEndsWhatCannotGo()
    {
        var fake = new FakePush();
        await using var services = Services(fake);
        Guid withPhones = Guid.NewGuid(), withoutPhone = Guid.NewGuid(), erased = Guid.NewGuid();
        await using (var scope = services.CreateAsyncScope())
        {
            var push = scope.ServiceProvider.GetRequiredService<PushOperations>();
            var db = scope.ServiceProvider.GetRequiredService<NotificationDbContext>();
            await push.SaveAppAsync("site-takip", new PushAppUpdate("OnAl Site Takip", true, null, "p", "e@x.iam.gserviceaccount.com", PrivateKey), null, default);
            await push.RegisterDeviceAsync(withPhones, new PushDeviceRegistration("site-takip", "good-token-0123456789"), default);
            await push.RegisterDeviceAsync(withPhones, new PushDeviceRegistration("site-takip", "dead-token-0123456789"), default);
            db.ErasedRecipients.Add(NotificationErasedRecipient.Create(erased, DateTime.UtcNow));
            await db.SaveChangesAsync();

            // One row per user, the erased user left out, a redelivered event adds nothing.
            var pushId = Guid.NewGuid();
            for (var i = 0; i < 2; i++)
                await push.QueueAsync(pushId, "site-takip", [withPhones, withoutPhone, erased], "Ödemeniz alındı", "1.250,00 TL",
                    new Dictionary<string, string> { ["link"] = "/panel/odemeler" }, null, default);
            (await db.PushDeliveries.CountAsync()).Should().Be(2);
        }
        fake.Reply = token => token.StartsWith("dead") ? PushTokenOutcome.InvalidToken : PushTokenOutcome.Sent;
        var worker = new PushDeliveryWorker(services.GetRequiredService<IServiceScopeFactory>(), NullLogger<PushDeliveryWorker>.Instance);
        while (await worker.ProcessOnceAsync(default)) { }

        await using (var scope = services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<NotificationDbContext>();
            var rows = await db.PushDeliveries.AsNoTracking().ToListAsync();
            rows.Single(r => r.UserId == withPhones).Should().Match<PushDelivery>(r => r.Status == PushDeliveryStatus.Sent && r.SentCount == 1 && r.Title == "");
            rows.Single(r => r.UserId == withoutPhone).Status.Should().Be(PushDeliveryStatus.NoDevice);
            (await db.PushDevices.AsNoTracking().SingleAsync(d => d.Token.StartsWith("dead"))).IsActive.Should().BeFalse();
            fake.Sent.Single().Data["link"].Should().Be("/panel/odemeler");

            // A message held back for the morning waits; an app without settings ends the message.
            var push = scope.ServiceProvider.GetRequiredService<PushOperations>();
            await push.QueueAsync(Guid.NewGuid(), "site-takip", [withPhones], "Duyuru", "Su kesintisi", new Dictionary<string, string>(), DateTimeOffset.UtcNow.AddHours(8), default);
            await push.QueueAsync(Guid.NewGuid(), "maxkoc", [withPhones], "Seans", "Yarın", new Dictionary<string, string>(), null, default);
        }
        while (await worker.ProcessOnceAsync(default)) { }
        await using (var scope = services.CreateAsyncScope())
        {
            var rows = await scope.ServiceProvider.GetRequiredService<NotificationDbContext>().PushDeliveries.AsNoTracking().ToListAsync();
            rows.Single(r => r.Title == "Duyuru").Status.Should().Be(PushDeliveryStatus.Pending);
            rows.Single(r => r.App == "maxkoc").Should().Match<PushDelivery>(r => r.Status == PushDeliveryStatus.Failed && r.LastError!.Contains("maxkoc"));
        }
    }

    [Fact]
    public async Task ATemporaryFailureIsTriedAgainLater()
    {
        var fake = new FakePush { Reply = _ => PushTokenOutcome.Temporary };
        await using var services = Services(fake);
        var user = Guid.NewGuid();
        await using (var scope = services.CreateAsyncScope())
        {
            var push = scope.ServiceProvider.GetRequiredService<PushOperations>();
            await push.SaveAppAsync("site-takip", new PushAppUpdate("OnAl Site Takip", true, null, "p", "e@x.iam.gserviceaccount.com", PrivateKey), null, default);
            await push.RegisterDeviceAsync(user, new PushDeviceRegistration("site-takip", "good-token-0123456789"), default);
            await push.QueueAsync(Guid.NewGuid(), "site-takip", [user], "Test", "Test", new Dictionary<string, string>(), null, default);
        }
        var worker = new PushDeliveryWorker(services.GetRequiredService<IServiceScopeFactory>(), NullLogger<PushDeliveryWorker>.Instance);
        (await worker.ProcessOnceAsync(default)).Should().BeTrue();
        (await worker.ProcessOnceAsync(default)).Should().BeFalse("it waits for its retry time");
        await using var check = services.CreateAsyncScope();
        (await check.ServiceProvider.GetRequiredService<NotificationDbContext>().PushDeliveries.AsNoTracking().SingleAsync())
            .Should().Match<PushDelivery>(r => r.Status == PushDeliveryStatus.Pending && r.AttemptCount == 1 && r.NextAttemptAt > DateTime.UtcNow);
    }

    private sealed class FakePush : IPushProvider
    {
        public Func<string, PushTokenOutcome> Reply { get; set; } = _ => PushTokenOutcome.Sent;
        public List<(string Token, IReadOnlyDictionary<string, string> Data)> Sent { get; } = [];
        public Task<IReadOnlyList<PushTokenResult>> SendAsync(PushAccount account, IReadOnlyList<string> tokens, string title, string body,
            IReadOnlyDictionary<string, string> data, CancellationToken ct)
        {
            var results = tokens.Select(t => new PushTokenResult(t, Reply(t), Reply(t) == PushTokenOutcome.Sent ? null : "fake")).ToList();
            Sent.AddRange(results.Where(r => r.Outcome == PushTokenOutcome.Sent).Select(r => (r.Token, data)));
            return Task.FromResult<IReadOnlyList<PushTokenResult>>(results);
        }
    }

    private static ServiceProvider Services(IPushProvider provider)
    {
        var name = Guid.NewGuid().ToString();
        var services = new ServiceCollection();
        services.AddDbContext<NotificationDbContext>(o => o.UseInMemoryDatabase(name));
        services.AddSingleton<IDataProtectionProvider>(new EphemeralDataProtectionProvider());
        services.AddSingleton(provider);
        services.AddSingleton(TimeProvider.System);
        services.AddScoped<PushOperations>();
        return services.BuildServiceProvider();
    }

    private static byte[] Base64Url(string value)
    {
        var s = value.Replace('-', '+').Replace('_', '/');
        return Convert.FromBase64String(s.PadRight(s.Length + (4 - s.Length % 4) % 4, '='));
    }
}
