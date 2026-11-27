using FluentAssertions;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using SiteManagement.Application;
using SiteManagement.Domain;
using SiteManagement.Infrastructure;
using Xunit;

namespace SiteManagement.Application.UnitTests;

public sealed class PushNotificationTests
{
    private sealed class FakePushProvider : IMobilePushProvider
    {
        public string ProviderKey => "fcm";
        public List<(string ProjectId, string Token, string Title)> Sent { get; } = [];

        public Task<PushDispatchResult> SendAsync(
            string projectId, string clientEmail, string privateKeyPem,
            IReadOnlyList<string> deviceTokens, PushMessagePayload message, CancellationToken ct)
        {
            foreach (var t in deviceTokens) Sent.Add((projectId, t, message.Title));
            return Task.FromResult(new PushDispatchResult(true, deviceTokens.Count, 0, $"{deviceTokens.Count} gönderildi"));
        }
    }

    private static SiteManagementDbContext CreateDb() =>
        new(new DbContextOptionsBuilder<SiteManagementDbContext>()
            .UseInMemoryDatabase($"sm-push-{Guid.NewGuid():N}")
            .Options);

    [Fact]
    public async Task AdminCanSaveEncryptedFirebaseJson_NeverReturnsPlaintextKey_AndDispatchesToRegisteredDevice()
    {
        await using var db = CreateDb();
        var protectorProvider = new EphemeralDataProtectionProvider();
        var fakeProvider = new FakePushProvider();
        var ops = new SiteManagementPushOperations(db, protectorProvider, fakeProvider, TimeProvider.System);

        var adminId = Guid.NewGuid();
        var userId = Guid.NewGuid();

        // 1. Mobil cihaz token kaydeder
        var reg = await ops.RegisterDeviceAsync(userId, new RegisterDeviceTokenRequest("fcm-token-abc-123", DevicePlatform.Android, "Pixel 9"), CancellationToken.None);
        reg.IsActive.Should().BeTrue();

        // 2. SystemAdmin Firebase Service Account JSON'ı kaydeder
        const string fakeJson = """
        {
          "project_id": "site-yonetimi-prod",
          "client_email": "firebase-adminsdk@site-yonetimi-prod.iam.gserviceaccount.com",
          "private_key": "-----BEGIN PRIVATE KEY-----\\nTESTKEY\\n-----END PRIVATE KEY-----\\n"
        }
        """;

        var saved = await ops.UpsertAdminPushConfigAsync(
            new UpsertPushProviderConfigRequest(IsEnabled: true, ServiceAccountJson: fakeJson),
            adminId, CancellationToken.None);
        saved.Succeeded.Should().BeTrue();
        saved.Config!.IsEnabled.Should().BeTrue();
        saved.Config.ProjectId.Should().Be("site-yonetimi-prod");
        saved.Config.HasPrivateKey.Should().BeTrue();
        saved.Config.ActiveDeviceCount.Should().Be(1);

        // DB'de plaintext olarak durmamalı (şifrelenmiş olmalı)
        var rawRow = await db.PushProviderConfigs.FirstAsync();
        rawRow.ProtectedPrivateKey.Should().NotContain("TESTKEY");

        // 3. Kullanıcıya push gönderimi
        var dispatch = await ops.SendPushToUserAsync(userId, new PushMessagePayload("Aidat Hatırlatma", "Kasım aidatı yaklaşıyor"), CancellationToken.None);
        dispatch.Succeeded.Should().BeTrue();
        dispatch.SentCount.Should().Be(1);
        fakeProvider.Sent.Should().ContainSingle(x => x.ProjectId == "site-yonetimi-prod" && x.Token == "fcm-token-abc-123");
    }
}
