using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using EduPlatform.Shared.Contracts.Events;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SiteManagement.Domain;
using SiteManagement.Infrastructure.Payments;

namespace SiteManagement.IntegrationTests;

/// <summary>
/// Plan 2.6a through the shared payment service (28.11.2026): the keys go there, the amount is computed here, the verified
/// result comes back as PaymentCheckoutCompletedV1 (or is looked up by the result page) and closes the debt once.
/// </summary>
[Collection(SiteManagementCollection.Name)]
public sealed class CardPaymentTests(SiteManagementHost host)
{
    private static async Task<JsonElement> Json(HttpResponseMessage response)
    {
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, $"{(int)response.StatusCode}: {text}");
        return text.Length == 0 ? default : JsonDocument.Parse(text).RootElement.Clone();
    }

    private sealed record Site(Guid Id, HttpClient Manager, HttpClient Tenant, Guid Unit, Guid Account)
    {
        public string Url(string path) => $"/api/site-management/v1/properties/{Id}{path}";
    }

    private async Task<Site> NewSiteAsync(bool passToResident)
    {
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
        var site = new Site(propertyId, host.Client(manager), host.Client(tenant), unit, account);
        var types = await Json(await site.Manager.GetAsync(site.Url("/charge-types")));
        var aidat = types.EnumerateArray().First(t => t.GetProperty("code").GetString() == "AIDAT").GetProperty("id").GetGuid();
        await Json(await site.Manager.PostAsJsonAsync(site.Url("/charges"), new
        {
            chargeTypeId = aidat, method = 1, amountMinorUnits = 150_000, period = "2026-11", dueDate = "2026-11-10", description = "Kasım",
            scope = new { unitIds = new[] { unit } }, publish = true
        }));
        await Json(await site.Manager.PutAsJsonAsync(site.Url("/card-settings"), new
        {
            providerKey = "paytr", isEnabled = true, testMode = true, merchantIdOrApiKey = "123456", secret = "test-merchant-key", salt = "test-merchant-salt",
            commissionPercent = 2.49m, passCommissionToResident = passToResident, minAmountMinorUnits = 100, settlementAccountId = account
        }));
        return site;
    }

    private async Task<PaymentIntentStatus?> DeliverAsync(PaymentCheckoutCompletedV1 result)
    {
        await using var scope = host.Factory.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<CardPaymentOperations>().ApplyResultAsync(result, CancellationToken.None);
    }

    private static PaymentCheckoutCompletedV1 Result(Site site, PaymentCheckout c) =>
        new(c.Id, "site-takip", site.Id.ToString(), c.Reference, c.Status == 2, c.AmountMinorUnits, c.PaidMinorUnits, c.Provider, c.ExternalReference, c.FailureReason, DateTimeOffset.UtcNow);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_resident_pays_by_card_once_and_the_commission_follows_the_site_setting(bool passToResident)
    {
        var site = await NewSiteAsync(passToResident);
        var settings = await Json(await site.Manager.GetAsync(site.Url("/card-settings")));
        Assert.True(settings.GetProperty("hasSecret").GetBoolean());
        Assert.Equal("paytr", settings.GetProperty("providerKey").GetString());
        Assert.DoesNotContain("test-merchant-key", settings.ToString());
        Assert.Contains(host.Payments.SecretsReceived, s => s.PropertyId == site.Id && s.Secret == "test-merchant-key");
        await using (var db = host.NewDb())
            Assert.Equal(1, await db.PropertyCardSettings.CountAsync(s => s.PropertyId == site.Id)); // no key columns left here

        var started = await Json(await site.Tenant.PostAsJsonAsync(site.Url("/payments/card/start"), new { unitId = site.Unit }));
        var total = started.GetProperty("totalMinorUnits").GetInt64();
        Assert.Equal(passToResident ? 153_831 : 150_000, total);
        Assert.Equal("https://www.paytr.com/odeme/guvenli/tok123", started.GetProperty("checkoutUrl").GetString());
        var intentId = started.GetProperty("intentId").GetGuid();

        Guid checkoutId;
        await using (var db = host.NewDb())
            checkoutId = Guid.Parse((await db.PaymentIntents.SingleAsync(i => i.Id == intentId)).ProviderToken!);
        var completed = host.Payments.Complete(checkoutId, total);
        // The event may come twice: the debt is closed once.
        Assert.Equal(PaymentIntentStatus.Succeeded, await DeliverAsync(Result(site, completed)));
        Assert.Equal(PaymentIntentStatus.Succeeded, await DeliverAsync(Result(site, completed)));

        var status = await Json(await site.Tenant.GetAsync(site.Url($"/payments/card/{intentId}")));
        Assert.Equal((int)PaymentIntentStatus.Succeeded, status.GetProperty("status").GetInt32());
        Assert.False(string.IsNullOrEmpty(status.GetProperty("receiptNumber").GetString()));

        await using var check = host.NewDb();
        Assert.Equal(1, await check.LedgerEntries.CountAsync(e => e.PropertyId == site.Id && e.EntryType == LedgerEntryType.PaymentCredit));
        Assert.Equal(0, await check.Charges.Where(c => c.PropertyId == site.Id).SumAsync(c => c.AmountMinorUnits - c.PaidMinorUnits));
        var commissionExpense = await check.ExpenseRecords.Where(e => e.PropertyId == site.Id).SumAsync(e => (long?)e.AmountMinorUnits) ?? 0;
        Assert.Equal(passToResident ? 0 : 3_735, commissionExpense);
    }

    [Fact]
    public async Task The_result_page_picks_up_a_late_result_and_a_wrong_amount_closes_nothing()
    {
        var site = await NewSiteAsync(passToResident: false);
        var started = await Json(await site.Tenant.PostAsJsonAsync(site.Url("/payments/card/start"), new { unitId = site.Unit }));
        var intentId = started.GetProperty("intentId").GetGuid();
        Guid checkoutId;
        await using (var db = host.NewDb())
            checkoutId = Guid.Parse((await db.PaymentIntents.SingleAsync(i => i.Id == intentId)).ProviderToken!);

        Assert.Equal((int)PaymentIntentStatus.Pending, (await Json(await site.Tenant.GetAsync(site.Url($"/payments/card/{intentId}")))).GetProperty("status").GetInt32());
        host.Payments.Complete(checkoutId, 100_000);
        var status = await Json(await site.Tenant.GetAsync(site.Url($"/payments/card/{intentId}")));
        Assert.Equal((int)PaymentIntentStatus.Failed, status.GetProperty("status").GetInt32());
        Assert.Contains("eşleşmiyor", status.GetProperty("failureReason").GetString());
        await using var check = host.NewDb();
        Assert.Equal(150_000, await check.Charges.Where(c => c.PropertyId == site.Id).SumAsync(c => c.AmountMinorUnits - c.PaidMinorUnits));
    }

    [Fact]
    public async Task Card_payment_cannot_be_switched_on_without_keys_and_another_products_result_is_ignored()
    {
        var manager = Guid.NewGuid();
        var propertyId = await host.SetupAsync(manager, $"Kart {Guid.NewGuid():N}"[..12]);
        Guid account;
        await using (var db = host.NewDb())
            account = await db.FinancialAccounts.Where(a => a.PropertyId == propertyId).Select(a => a.Id).FirstAsync();
        var response = await host.Client(manager).PutAsJsonAsync($"/api/site-management/v1/properties/{propertyId}/card-settings", new
        {
            providerKey = "paytr", isEnabled = true, testMode = true, merchantIdOrApiKey = "123456", secret = "k",
            commissionPercent = 0m, passCommissionToResident = false, minAmountMinorUnits = 100, settlementAccountId = account
        });
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("Card.Incomplete", await response.Content.ReadAsStringAsync());

        Assert.Null(await DeliverAsync(new PaymentCheckoutCompletedV1(Guid.NewGuid(), "kurs", propertyId.ToString(), Guid.NewGuid().ToString(), true, 1, 1, "paytr", null, null, DateTimeOffset.UtcNow)));
    }
}
