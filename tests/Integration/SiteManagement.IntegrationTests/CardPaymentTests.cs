using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SiteManagement.Domain;
using SiteManagement.Infrastructure.Payments;

namespace SiteManagement.IntegrationTests;

/// <summary>Plan 2.6a with a PayTR double: start, signed callback, allocation, commission, idempotency.</summary>
[Collection(SiteManagementCollection.Name)]
public sealed class CardPaymentTests(SiteManagementHost host)
{
    private const string MerchantKey = "test-merchant-key";
    private const string MerchantSalt = "test-merchant-salt";

    private sealed class FakePaytr : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("{\"status\":\"success\",\"token\":\"tok123\"}", Encoding.UTF8, "application/json")
            });
    }

    private WebApplicationFactory<Program> Factory() => host.Factory.WithWebHostBuilder(b => b.ConfigureTestServices(services =>
        services.AddTransient<ICardGateway>(_ => new PaytrCardGateway(new HttpClient(new FakePaytr())))));

    private static async Task<JsonElement> Json(HttpResponseMessage response)
    {
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, $"{(int)response.StatusCode}: {text}");
        return text.Length == 0 ? default : JsonDocument.Parse(text).RootElement.Clone();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_resident_pays_by_card_once_and_the_commission_follows_the_site_setting(bool passToResident)
    {
        await using var factory = Factory();
        HttpClient Client(Guid user)
        {
            var client = factory.CreateClient();
            client.DefaultRequestHeaders.Authorization = host.Client(user).DefaultRequestHeaders.Authorization;
            return client;
        }

        var manager = Guid.NewGuid();
        var propertyId = await host.SetupAsync(manager, $"Kart {Guid.NewGuid():N}"[..12]);
        var tenant = Guid.NewGuid();
        Guid unit, account;
        await using (var db = host.NewDb())
        {
            unit = await db.Units.Where(u => u.PropertyId == propertyId).OrderBy(u => u.UnitNumber).Select(u => u.Id).FirstAsync();
            account = await db.FinancialAccounts.Where(a => a.PropertyId == propertyId).Select(a => a.Id).FirstAsync();
            db.PropertyMemberships.Add(new PropertyMembership { Id = Guid.NewGuid(), PropertyId = propertyId, IdentityUserId = tenant, Role = PropertyRole.ResidentTenant, IsActive = true, CreatedAtUtc = DateTimeOffset.UtcNow });
            db.UnitOccupancies.Add(new UnitOccupancy { Id = Guid.NewGuid(), PropertyId = propertyId, UnitId = unit, IdentityUserId = tenant, Role = OccupancyRole.Tenant,
                FullName = "Kart Sakini", StartDate = new DateOnly(2026, 1, 1), IsActive = true, CreatedAtUtc = DateTimeOffset.UtcNow });
            await db.SaveChangesAsync();
        }
        string Url(string path) => $"/api/site-management/v1/properties/{propertyId}{path}";
        var m = Client(manager);
        var types = await Json(await m.GetAsync(Url("/charge-types")));
        var aidat = types.EnumerateArray().First(t => t.GetProperty("code").GetString() == "AIDAT").GetProperty("id").GetGuid();
        await Json(await m.PostAsJsonAsync(Url("/charges"), new
        {
            chargeTypeId = aidat, method = 1, amountMinorUnits = 150_000, period = "2026-11", dueDate = "2026-11-10", description = "Kasım",
            scope = new { unitIds = new[] { unit } }, publish = true
        }));
        await Json(await m.PutAsJsonAsync(Url("/card-settings"), new
        {
            providerKey = "paytr", isEnabled = true, testMode = true, merchantIdOrApiKey = "123456", secret = MerchantKey, salt = MerchantSalt,
            commissionPercent = 2.49m, passCommissionToResident = passToResident, minAmountMinorUnits = 100, settlementAccountId = account
        }));
        var settings = await Json(await m.GetAsync(Url("/card-settings")));
        Assert.True(settings.GetProperty("hasSecret").GetBoolean());
        Assert.DoesNotContain(MerchantKey, settings.ToString());

        var t = Client(tenant);
        var started = await Json(await t.PostAsJsonAsync(Url("/payments/card/start"), new { unitId = unit }));
        var total = started.GetProperty("totalMinorUnits").GetInt64();
        Assert.Equal(passToResident ? 153_831 : 150_000, total);
        Assert.Equal("https://www.paytr.com/odeme/guvenli/tok123", started.GetProperty("checkoutUrl").GetString());
        var oid = started.GetProperty("intentId").GetGuid().ToString("N");

        FormUrlEncodedContent Callback(string amount) => new(new Dictionary<string, string>
        {
            ["merchant_oid"] = oid, ["status"] = "success", ["total_amount"] = amount,
            ["hash"] = PaytrCardGateway.CallbackHash(oid, MerchantSalt, "success", amount, MerchantKey)
        });
        var anonymous = factory.CreateClient();
        Assert.Equal("OK", await (await anonymous.PostAsync("/api/site-management/v1/webhooks/card/paytr", Callback(total.ToString()))).Content.ReadAsStringAsync());
        Assert.Equal("OK", await (await anonymous.PostAsync("/api/site-management/v1/webhooks/card/paytr", Callback(total.ToString()))).Content.ReadAsStringAsync());

        var status = await Json(await t.GetAsync(Url($"/payments/card/{started.GetProperty("intentId").GetGuid()}")));
        Assert.Equal((int)PaymentIntentStatus.Succeeded, status.GetProperty("status").GetInt32());
        Assert.False(string.IsNullOrEmpty(status.GetProperty("receiptNumber").GetString()));

        await using var check = host.NewDb();
        Assert.Equal(1, await check.LedgerEntries.CountAsync(e => e.PropertyId == propertyId && e.EntryType == LedgerEntryType.PaymentCredit));
        Assert.Equal(0, await check.Charges.Where(c => c.PropertyId == propertyId).SumAsync(c => c.AmountMinorUnits - c.PaidMinorUnits));
        var commissionExpense = await check.ExpenseRecords.Where(e => e.PropertyId == propertyId).SumAsync(e => (long?)e.AmountMinorUnits) ?? 0;
        Assert.Equal(passToResident ? 0 : 3_735, commissionExpense);
    }
}
