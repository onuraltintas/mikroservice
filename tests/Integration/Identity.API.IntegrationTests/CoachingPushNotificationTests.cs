using EduPlatform.Shared.Contracts.Events.Privacy;
using FluentAssertions;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Notification.Application.Configuration;
using Notification.Application.Interfaces;
using Notification.Application.Services;
using Notification.Domain.Entities;
using Notification.Infrastructure.Persistence;
using Notification.Infrastructure.Services;

namespace Identity.API.IntegrationTests;

// User decision 17.12.2026: coaching notices also reach the phone of a user with the maxkoç app, on until turned off.
public sealed class CoachingPushNotificationTests
{
    private static readonly Guid WithApp = Guid.NewGuid(), WithoutApp = Guid.NewGuid();
    private static readonly DateTimeOffset Noon = new(2026, 12, 17, 9, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task ANoticeReachesOnlyPhonesWithTheApp_OnceAndWithoutItsContent()
    {
        await using var f = await Fixture.CreateAsync(); var eventId = Guid.NewGuid();
        for (var i = 0; i < 2; i++)
            await f.Dispatcher.SendAsync(eventId, [WithApp, WithoutApp], "Yeni mesaj: Ayşe Yılmaz", "Ayşe Yılmaz sana mesaj gönderdi.", "CoachingMessage", "c1", default);
        var row = (await f.Db.PushDeliveries.ToListAsync()).Should().ContainSingle().Subject;
        // User decision 18.12.2026: a message notice names the sender, never the message.
        (row.App, row.UserId, row.Title, row.Body).Should().Be(("maxkoc", WithApp, "maxkoç", "Ayşe Yılmaz sana mesaj gönderdi."));
        row.DataJson.Should().Contain("CoachingMessage").And.Contain("c1").And.NotContain("Ay");

        // One event may tell a student and a parent different things; both reach the phone.
        await f.Dispatcher.SendAsync(eventId, [WithApp], "Ödev", "Ödev", "ParentAssignmentCreated", "a1", default);
        (await f.Db.PushDeliveries.CountAsync()).Should().Be(2);
        // Every other notice keeps its fixed text, whatever the in-app note says.
        (await f.Db.PushDeliveries.OrderBy(x => x.Id).ToListAsync()).Should().Contain(x => x.Body == "Çocuğunun yeni bir ödevi var.");
        await f.Dispatcher.SendAsync(Guid.NewGuid(), [WithApp], "Bilinmeyen", "Bilinmeyen", "SomethingElse", null, default);
        (await f.Db.PushDeliveries.CountAsync()).Should().Be(2);
    }

    [Fact]
    public async Task TheChoiceIsOfferedWithTheApp_AndAnOlderPageDoesNotResetIt()
    {
        await using var f = await Fixture.CreateAsync();
        (await f.Preferences.GetAsync(WithApp, default)).Should().OnlyContain(x => x.PushAvailable && x.Push);
        (await f.Preferences.GetAsync(WithoutApp, default)).Should().OnlyContain(x => !x.PushAvailable);

        await f.Preferences.SaveAsync(WithApp, [new("Messages", true, true) { Push = false }], default);
        await f.Preferences.SaveAsync(WithApp, [new("Messages", false, true)], default);
        (await f.Preferences.GetAsync(WithApp, default)).Single(x => x.Category == "Messages").Push.Should().BeFalse();
        await f.Dispatcher.SendAsync(Guid.NewGuid(), [WithApp], "Mesaj", "Mesaj", "CoachingMessage", "c1", default);
        (await f.Db.PushDeliveries.AnyAsync()).Should().BeFalse();

        // Hidden in the app, still wanted on the phone.
        await f.Preferences.SaveAsync(WithApp, [new("Messages", false, false) { Push = true }], default);
        await f.Dispatcher.SendAsync(Guid.NewGuid(), [WithApp], "Mesaj", "Mesaj", "CoachingMessage", "c1", default);
        (await f.Db.PushDeliveries.CountAsync()).Should().Be(1);
    }

    [Fact]
    public async Task SigningOutOnThePhoneStopsItsNotices()
    {
        await using var f = await Fixture.CreateAsync();
        await f.Push.UnregisterDeviceAsync(WithApp, "maxkoc", Fixture.Token, default);
        await f.Dispatcher.SendAsync(Guid.NewGuid(), [WithApp], "Mesaj", "Mesaj", "CoachingMessage", "c1", default);
        (await f.Db.PushDeliveries.AnyAsync()).Should().BeFalse();
    }

    [Fact]
    public async Task ErasingTheAccountRemovesItsPhoneAndWaitingNotices()
    {
        await using var f = await Fixture.CreateAsync();
        await f.Dispatcher.SendAsync(Guid.NewGuid(), [WithApp], "Mesaj", "Mesaj", "CoachingMessage", "c1", default);
        await new NotificationErasureExecutionService(f.Db, TimeProvider.System).ExecuteAsync(
            new(Guid.NewGuid(), Guid.NewGuid(), WithApp, DateTime.UtcNow, PersonalDataScope.Account), default);
        (await f.Db.PushDevices.Select(x => x.UserId).ToListAsync()).Should().Equal(WithoutApp);
        (await f.Db.PushDeliveries.AnyAsync()).Should().BeFalse();
        await f.Dispatcher.SendAsync(Guid.NewGuid(), [WithApp], "Mesaj", "Mesaj", "CoachingMessage", "c1", default);
        (await f.Db.PushDeliveries.AnyAsync()).Should().BeFalse();
    }

    [Theory]
    [InlineData("2026-12-17T18:59:00Z", null)] // 21.59
    [InlineData("2026-12-17T19:00:00Z", "2026-12-18T05:00:00Z")] // 22.00
    [InlineData("2026-12-17T21:30:00Z", "2026-12-18T05:00:00Z")] // 00.30
    [InlineData("2026-12-18T04:59:00Z", "2026-12-18T05:00:00Z")] // 07.59
    [InlineData("2026-12-18T05:00:00Z", null)] // 08.00
    public void NightNoticesWaitForTheMorning(string now, string? expected) =>
        CoachingPushTexts.NotBefore(DateTimeOffset.Parse(now)).Should().Be(expected is null ? null : DateTimeOffset.Parse(expected));

    [Fact]
    public void EveryCategoryTypeHasAText_AndTheLongestWaitIsWithinTheOutboxAge()
    {
        NotificationCategories.All.SelectMany(x => x.Types).Where(type => CoachingPushTexts.ForType(type) is null).Should().BeEmpty();
        TimeSpan.FromHours(10).Should().BeLessThan(PushDeliveryWorker.MaxAge);
    }

    private sealed class Fixture : IAsyncDisposable
    {
        public const string Token = "device-token-of-the-student-phone";
        public required NotificationDbContext Db { get; init; }
        public required PushOperations Push { get; init; }
        public required CoachingNotificationDispatcher Dispatcher { get; init; }
        public required NotificationPreferenceService Preferences { get; init; }

        public static async Task<Fixture> CreateAsync()
        {
            var db = new NotificationDbContext(new DbContextOptionsBuilder<NotificationDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
            var clock = new FixedClock();
            var push = new PushOperations(db, new EphemeralDataProtectionProvider(), new NoProvider(), clock);
            await push.RegisterDeviceAsync(WithApp, new("maxkoc", Token, PushPlatform.Android, "Telefon"), default);
            await push.RegisterDeviceAsync(WithoutApp, new("site-takip", "device-token-of-another-app", PushPlatform.Android, null), default);
            var policy = new NotificationChannelPolicy(db, new CoachingNotificationPreferencesTests.StubDirectory(), new CoachingNotificationPreferencesTests.RecordingMail(), Options.Create(new PublicAppUrlOptions { BaseUrl = "https://example.test" }), clock: clock, push: push);
            return new() { Db = db, Push = push, Dispatcher = new CoachingNotificationDispatcher(new CoachingNotificationPreferencesTests.RecordingNotifications(), policy), Preferences = new(db, clock) };
        }
        public ValueTask DisposeAsync() => Db.DisposeAsync();
    }

    private sealed class FixedClock : TimeProvider { public override DateTimeOffset GetUtcNow() => Noon; }
    private sealed class NoProvider : IPushProvider
    {
        public Task<IReadOnlyList<PushTokenResult>> SendAsync(PushAccount account, IReadOnlyList<string> tokens, string title, string body,
            IReadOnlyDictionary<string, string> data, CancellationToken ct) => throw new InvalidOperationException("Nothing is sent from the queue itself.");
    }
}
