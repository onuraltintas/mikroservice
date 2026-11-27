using EduPlatform.Shared.Contracts.Events;
using FluentAssertions;
using MassTransit;
using Microsoft.EntityFrameworkCore;
using SiteManagement.Application;
using SiteManagement.Domain;
using SiteManagement.Infrastructure;
using Xunit;

namespace SiteManagement.Application.UnitTests;

public sealed class Phase4Tests
{
    private sealed class FakePublishEndpoint : IPublishEndpoint
    {
        public List<object> Published { get; } = [];
        public ConnectHandle ConnectPublishObserver(IPublishObserver observer) => throw new NotImplementedException();
        public Task Publish<T>(T message, CancellationToken cancellationToken = default) where T : class { Published.Add(message); return Task.CompletedTask; }
        public Task Publish<T>(T message, IPipe<PublishContext<T>> publishPipe, CancellationToken cancellationToken = default) where T : class { Published.Add(message); return Task.CompletedTask; }
        public Task Publish<T>(T message, IPipe<PublishContext> publishPipe, CancellationToken cancellationToken = default) where T : class { Published.Add(message); return Task.CompletedTask; }
        public Task Publish(object message, CancellationToken cancellationToken = default) { Published.Add(message); return Task.CompletedTask; }
        public Task Publish(object message, IPipe<PublishContext> publishPipe, CancellationToken cancellationToken = default) { Published.Add(message); return Task.CompletedTask; }
        public Task Publish(object message, Type messageType, CancellationToken cancellationToken = default) { Published.Add(message); return Task.CompletedTask; }
        public Task Publish(object message, Type messageType, IPipe<PublishContext> publishPipe, CancellationToken cancellationToken = default) { Published.Add(message); return Task.CompletedTask; }
        public Task Publish<T>(object values, CancellationToken cancellationToken = default) where T : class { Published.Add(values); return Task.CompletedTask; }
        public Task Publish<T>(object values, IPipe<PublishContext<T>> publishPipe, CancellationToken cancellationToken = default) where T : class { Published.Add(values); return Task.CompletedTask; }
        public Task Publish<T>(object values, IPipe<PublishContext> publishPipe, CancellationToken cancellationToken = default) where T : class { Published.Add(values); return Task.CompletedTask; }
    }

    private static SiteManagementDbContext CreateDb()
    {
        var options = new DbContextOptionsBuilder<SiteManagementDbContext>()
            .UseInMemoryDatabase($"sm-p4-{Guid.NewGuid():N}")
            .Options;
        return new SiteManagementDbContext(options);
    }

    [Fact]
    public void HmacAndCommissionHelper_ValidatesSignaturesAndCalculatesTransparentCommission()
    {
        var sig = PaymentSecurityHelper.ComputeHmacSha256("{\"event\":\"ok\"}", "top-secret");
        PaymentSecurityHelper.VerifyHmacSha256("{\"event\":\"ok\"}", "top-secret", sig).Should().BeTrue();
        PaymentSecurityHelper.VerifyHmacSha256("{\"event\":\"tampered\"}", "top-secret", sig).Should().BeFalse();

        // 1.450,00 TL (145_000 kuruş), %2.19 komisyon -> 3.176 kuruş (31,76 TL)
        PaymentSecurityHelper.CalculateCommissionMinorUnits(145_000, 2.19m, passToResident: true).Should().Be(3_176);
        PaymentSecurityHelper.CalculateCommissionMinorUnits(145_000, 2.19m, passToResident: false).Should().Be(0);
    }

    [Fact]
    public void Mt940Parser_ParsesIncomingCreditsAndOutgoingDebits()
    {
        var mt940 = """
            :20:STMT20261126
            :61:2611261126C1450,00NTRFNONREF
            :86:Zeynep Kaya Daire 2 Kasim Aidati
            :61:2611251125D8420,50NTRFNONREF
            :86:BEDAS Ortak Alan Elektrik Faturasi
            """;

        var lines = Mt940Parser.Parse(mt940);
        lines.Should().HaveCount(2);
        lines[0].IsIncoming.Should().BeTrue();
        lines[0].AmountMinorUnits.Should().Be(145_000);
        lines[1].IsIncoming.Should().BeFalse();
        lines[1].AmountMinorUnits.Should().Be(842_050);
    }

    [Fact]
    public async Task OnlinePaymentWebhook_SettlesLedgerOnce_AndRemainsIdempotentOnDuplicate()
    {
        await using var db = CreateDb();
        var publisher = new FakePublishEndpoint();
        var ops1 = new SiteManagementOperations(db, TimeProvider.System);
        var p4 = new SiteManagementPhase4Operations(
            db,
            [new ManualPaymentProvider(), new TestCardProvider("iyzico")],
            publisher,
            TimeProvider.System);

        var managerId = Guid.NewGuid();
        var setup = await ops1.SetupPropertyAsync(new PropertySetupRequest(
            "Koru Sitesi", PropertyType.Complex, null, null, null, 5m, "Banka", AccountType.Bank, "Garanti", "TR00", 0,
            [new SetupBlockInput("A Blok", 1, 1, "A")]), managerId, CancellationToken.None);

        var unitId = setup.Blocks[0].Units[0].Id;

        var init = await p4.InitiateOnlinePaymentAsync(setup.PropertyId, new OnlinePaymentInitiateRequest(
            unitId, "iyzico", 145_000, true, 2.19m, "Kasım Aidatı"), managerId, CancellationToken.None);

        init.ProviderKey.Should().Be("iyzico");
        init.TotalChargedMinorUnits.Should().Be(148_176);

        // Review K3: a notification from another provider or with another amount changes nothing.
        (await p4.ProcessPaymentWebhookAsync("paytr", new PaymentWebhookPayload("evt-x1", init.PaymentIntentId, "Succeeded", 145_000), CancellationToken.None))
            .Accepted.Should().BeFalse();
        (await p4.ProcessPaymentWebhookAsync("iyzico", new PaymentWebhookPayload("evt-x2", init.PaymentIntentId, "Succeeded", 1), CancellationToken.None))
            .Accepted.Should().BeFalse();
        (await db.LedgerEntries.CountAsync(x => x.PaymentMethod == PaymentMethod.OnlineCard)).Should().Be(0);

        var webhook = new PaymentWebhookPayload("evt-12345", init.PaymentIntentId, "Succeeded", 145_000);
        var first = await p4.ProcessPaymentWebhookAsync("iyzico", webhook, CancellationToken.None);
        var second = await p4.ProcessPaymentWebhookAsync("iyzico", webhook, CancellationToken.None);

        first.Accepted.Should().BeTrue();
        first.AlreadyProcessed.Should().BeFalse();
        second.Accepted.Should().BeTrue();
        second.AlreadyProcessed.Should().BeTrue();

        (await db.LedgerEntries.CountAsync(x => x.PaymentMethod == PaymentMethod.OnlineCard)).Should().Be(1);
        publisher.Published.OfType<SiteManagementOnlinePaymentSucceededEvent>().Should().HaveCount(1);
    }

    [Fact]
    public async Task DueReminderRunner_PublishesKvkkSafeEventsOnceWithoutDuplicates()
    {
        await using var db = CreateDb();
        var publisher = new FakePublishEndpoint();
        var ops1 = new SiteManagementOperations(db, TimeProvider.System);
        var finance = new SiteManagementFinanceOperations(db, TimeProvider.System);
        var p4 = new SiteManagementPhase4Operations(db, [new ManualPaymentProvider()], publisher, TimeProvider.System);
        var managerId = Guid.NewGuid();

        var setup = await ops1.SetupPropertyAsync(new PropertySetupRequest(
            "Lale Apt", PropertyType.Apartment, null, null, null, 5m, "Kasa", AccountType.Cash, null, null, 0,
            [new SetupBlockInput("Ana Bina", 1, 2, null)]), managerId, CancellationToken.None);

        await finance.CommitAssessmentAsync(setup.PropertyId, new AssessmentPreviewRequest(
            ChargeScope.Operating, AssessmentDistributionMethod.FixedPerUnit, 100_000,
            new DateOnly(2026, 11, 1), new DateOnly(2026, 11, 30), "Kasım Aidatı", null), managerId, CancellationToken.None);

        var run1 = await p4.RunDueRemindersAsync(setup.PropertyId, new DateOnly(2026, 11, 27), CancellationToken.None);
        var run2 = await p4.RunDueRemindersAsync(setup.PropertyId, new DateOnly(2026, 11, 27), CancellationToken.None);

        run1.DispatchedReminders.Should().Be(2);
        run2.DispatchedReminders.Should().Be(0);
        run2.SkippedAlreadySent.Should().Be(2);
        publisher.Published.OfType<SiteManagementDueReminderEvent>().Should().HaveCount(2);
    }
}

internal sealed class TestCardProvider(string key) : IPaymentGatewayProvider
{
    public string ProviderKey => key;
    public bool SupportsOnlineCheckout => true;

    public Task<PaymentInitiationResult> InitiateAsync(PaymentInitiationRequest request, CancellationToken cancellationToken) =>
        Task.FromResult(new PaymentInitiationResult(true, key, $"TEST-{Guid.NewGuid():N}", "https://example.invalid/checkout", null));
}
