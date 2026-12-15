using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SiteManagement.Domain;

namespace SiteManagement.IntegrationTests;

/// <summary>Plan section 2 on the real host and PostgreSQL: who owes, payments, late fees, recurring charges, periods.</summary>
[Collection(SiteManagementCollection.Name)]
public sealed class FinanceCoreTests(SiteManagementHost host)
{
    private sealed record Site(Guid Id, Guid Manager, Guid[] Units, Guid Account, Guid Owner, Guid Tenant, HttpClient Client)
    {
        public string Url(string path) => $"/api/site-management/v1/properties/{Id}{path}";
    }

    /// <summary>A fresh property: unit 1 has an owner and (from 1 Oct 2026) a tenant, the other units an owner only.</summary>
    private async Task<Site> NewSiteAsync(int units = 2)
    {
        var manager = Guid.NewGuid();
        var id = await host.SetupAsync(manager, $"Finans {Guid.NewGuid():N}"[..14], units);
        await using var db = host.NewDb();
        var unitIds = await db.Units.Where(u => u.PropertyId == id).OrderBy(u => u.UnitNumber).Select(u => u.Id).ToArrayAsync();
        var account = await db.FinancialAccounts.Where(a => a.PropertyId == id).Select(a => a.Id).FirstAsync();
        Guid owner = Guid.NewGuid(), tenant = Guid.NewGuid();
        var now = DateTimeOffset.UtcNow;
        db.PropertyMemberships.Add(new PropertyMembership { Id = Guid.NewGuid(), PropertyId = id, IdentityUserId = owner, Role = PropertyRole.ResidentOwner, IsActive = true, CreatedAtUtc = now });
        db.PropertyMemberships.Add(new PropertyMembership { Id = Guid.NewGuid(), PropertyId = id, IdentityUserId = tenant, Role = PropertyRole.ResidentTenant, IsActive = true, CreatedAtUtc = now });
        for (var i = 0; i < unitIds.Length; i++)
            db.UnitOccupancies.Add(new UnitOccupancy
            {
                Id = Guid.NewGuid(), PropertyId = id, UnitId = unitIds[i], IdentityUserId = i == 0 ? owner : null, Role = OccupancyRole.Owner,
                FullName = $"Malik {i + 1}", StartDate = new DateOnly(2020, 1, 1), IsActive = true, CreatedAtUtc = now
            });
        db.UnitOccupancies.Add(new UnitOccupancy
        {
            Id = Guid.NewGuid(), PropertyId = id, UnitId = unitIds[0], IdentityUserId = tenant, Role = OccupancyRole.Tenant,
            FullName = "Kiracı 1", StartDate = new DateOnly(2026, 10, 1), IsActive = true, CreatedAtUtc = now
        });
        await db.SaveChangesAsync();
        return new Site(id, manager, unitIds, account, owner, tenant, host.Client(manager));
    }

    private static async Task<JsonElement> Json(HttpResponseMessage response)
    {
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, $"{(int)response.StatusCode}: {text}");
        return text.Length == 0 ? default : JsonDocument.Parse(text).RootElement.Clone();
    }

    private static async Task<Guid> TypeAsync(Site site, string code)
    {
        var types = await Json(await site.Client.GetAsync(site.Url("/charge-types")));
        return types.EnumerateArray().First(t => t.GetProperty("code").GetString() == code).GetProperty("id").GetGuid();
    }

    private static Task<HttpResponseMessage> ChargeAsync(Site site, Guid type, long amount, string period, string due, bool publish = true,
        int method = 1, Guid[]? units = null) =>
        site.Client.PostAsJsonAsync(site.Url("/charges"), new
        {
            chargeTypeId = type, method, amountMinorUnits = amount, period, dueDate = due, description = $"Aidat {period}",
            scope = new { unitIds = units, includeVacant = true }, publish
        });

    private static async Task<JsonElement[]> ChargesAsync(Site site) =>
        (await Json(await site.Client.GetAsync(site.Url("/charges")))).EnumerateArray().ToArray();

    [Fact]
    public async Task Aidat_goes_to_the_tenant_a_split_type_divides_and_demirbas_goes_to_the_owner()
    {
        var site = await NewSiteAsync();
        var aidat = await TypeAsync(site, "AIDAT");
        await Json(await ChargeAsync(site, aidat, 150_000, "2026-11", "2026-11-10"));

        var charges = await ChargesAsync(site);
        var unit1 = charges.Single(c => c.GetProperty("unitId").GetGuid() == site.Units[0]);
        Assert.Equal("Kiracı 1", unit1.GetProperty("debtorName").GetString());
        Assert.Equal("Malik 2", charges.Single(c => c.GetProperty("unitId").GetGuid() == site.Units[1]).GetProperty("debtorName").GetString());

        // The manager makes "Isınma" a 70/30 split; 1.500,00 TL → tenant 1.050,00, owner 450,00.
        var heat = await TypeAsync(site, "ISINMA");
        await Json(await site.Client.PutAsJsonAsync(site.Url($"/charge-types/{heat}"), new
        {
            name = "Isınma", color = "#D97706", assignment = 3, tenantSharePercent = 70m, lateFeeApplies = true, cardPayable = true, isActive = true, sortOrder = 2
        }));
        await Json(await ChargeAsync(site, heat, 150_000, "2026-11", "2026-11-10", units: [site.Units[0]]));
        var split = (await ChargesAsync(site)).Where(c => c.GetProperty("chargeTypeId").GetGuid() == heat).ToArray();
        Assert.Equal(105_000, split.Single(c => c.GetProperty("debtorRole").GetInt32() == (int)OccupancyRole.Tenant).GetProperty("amountMinorUnits").GetInt64());
        Assert.Equal(45_000, split.Single(c => c.GetProperty("debtorRole").GetInt32() == (int)OccupancyRole.Owner).GetProperty("amountMinorUnits").GetInt64());

        var demirbas = await TypeAsync(site, "DEMIRBAS");
        await Json(await ChargeAsync(site, demirbas, 30_000_00, "2026-11", "2026-11-30", method: 2));
        var owners = (await ChargesAsync(site)).Where(c => c.GetProperty("chargeTypeId").GetGuid() == demirbas).ToArray();
        Assert.All(owners, c => Assert.Equal((int)OccupancyRole.Owner, c.GetProperty("debtorRole").GetInt32()));
        Assert.Equal(30_000_00, owners.Sum(c => c.GetProperty("amountMinorUnits").GetInt64()));
    }

    [Fact]
    public async Task A_coefficient_of_zero_excludes_a_unit_and_the_total_is_exact()
    {
        var site = await NewSiteAsync(units: 4);
        var aidat = await TypeAsync(site, "AIDAT");
        await Json(await site.Client.PutAsJsonAsync(site.Url("/coefficients"), new
        {
            chargeTypeId = (Guid?)null,
            units = new[] { new { unitId = site.Units[0], coefficient = 0m }, new { unitId = site.Units[3], coefficient = 1.5m } }
        }));
        var preview = await Json(await site.Client.PostAsJsonAsync(site.Url("/charges/preview"), new
        {
            chargeTypeId = aidat, method = 5, amountMinorUnits = 10_000_00, period = "2026-11", dueDate = "2026-11-10", description = "Asansör", publish = false
        }));
        Assert.Equal(10_000_00, preview.GetProperty("totalMinorUnits").GetInt64());
        var lines = preview.GetProperty("lines").EnumerateArray().ToArray();
        Assert.DoesNotContain(lines, l => l.GetProperty("unitId").GetGuid() == site.Units[0]);
        var big = lines.Single(l => l.GetProperty("unitId").GetGuid() == site.Units[3]).GetProperty("amountMinorUnits").GetInt64();
        Assert.InRange(big, 4_285_71, 4_285_72);
    }

    [Fact]
    public async Task Late_fees_follow_the_manager_settings_and_are_paid_first()
    {
        var site = await NewSiteAsync();
        var aidat = await TypeAsync(site, "AIDAT");
        await Json(await ChargeAsync(site, aidat, 150_000, "2026-11", "2026-11-10", units: [site.Units[1]]));

        // Off by default: a late payment carries no fee.
        var settings = await Json(await site.Client.GetAsync(site.Url("/finance/settings")));
        Assert.False(settings.GetProperty("lateFeeEnabled").GetBoolean());

        await Json(await site.Client.PutAsJsonAsync(site.Url("/finance/settings"), new
        {
            lateFeeEnabled = true, monthlyLateFeePercent = 5m, lateFeeGraceDays = 0, lateFeeFromDueDate = true, lateFeeMinimumMinorUnits = 0,
            allocationOrder = 1, midMonthMoveRule = 1, ownerSeesTenantBalance = true
        }));

        async Task PayAsync(long amount, string date) => await Json(await site.Client.PostAsJsonAsync(site.Url("/payments"), new
        {
            unitId = site.Units[1], financialAccountId = site.Account, paymentMethod = 2, amountMinorUnits = amount, paymentDate = date, description = "Havale"
        }));

        await PayAsync(1_000_00, "2026-11-18"); // fee 1.500 × %5 × 8/30 = 20,00 TL; paid first
        await PayAsync(500_00, "2026-11-30");   // further fee on the remaining 520 × %5 × 12/30 = 10,40 → total 30,40 TL

        var charges = await ChargesAsync(site);
        var fees = charges.Where(c => c.GetProperty("isLateFee").GetBoolean()).ToArray();
        Assert.Equal(30_40, fees.Sum(f => f.GetProperty("amountMinorUnits").GetInt64()));
        Assert.All(fees, f => Assert.Equal(0, f.GetProperty("remainingMinorUnits").GetInt64()));
        var principal = charges.Single(c => !c.GetProperty("isLateFee").GetBoolean());
        Assert.Equal(30_40, principal.GetProperty("remainingMinorUnits").GetInt64());

        await using var db = host.NewDb();
        var receipts = await db.LedgerEntries.Where(e => e.PropertyId == site.Id && e.EntryType == LedgerEntryType.PaymentCredit)
            .OrderBy(e => e.EntryDate).Select(e => e.ReceiptNumber).ToListAsync();
        Assert.Equal(["2026-000001", "2026-000002"], receipts);
    }

    [Fact]
    public async Task An_overpayment_becomes_credit_and_closes_the_next_charge_and_a_reversal_reopens_it()
    {
        var site = await NewSiteAsync();
        var aidat = await TypeAsync(site, "AIDAT");
        await Json(await ChargeAsync(site, aidat, 150_000, "2026-10", "2026-10-10", units: [site.Units[1]]));
        var paid = await Json(await site.Client.PostAsJsonAsync(site.Url("/payments"), new
        {
            unitId = site.Units[1], financialAccountId = site.Account, paymentMethod = 1, amountMinorUnits = 200_000, paymentDate = "2026-10-05", description = "Nakit"
        }));
        Assert.Equal(50_000, paid.GetProperty("creditMinorUnits").GetInt64());

        await Json(await ChargeAsync(site, aidat, 150_000, "2026-11", "2026-11-10", units: [site.Units[1]]));
        var november = (await ChargesAsync(site)).Single(c => c.GetProperty("period").GetString() == "2026-11");
        Assert.Equal(50_000, november.GetProperty("paidMinorUnits").GetInt64());

        // Reversing the payment reopens both charges.
        Assert.Equal(HttpStatusCode.NoContent, (await site.Client.PostAsJsonAsync(site.Url($"/payments/{paid.GetProperty("ledgerEntryId").GetGuid()}/reverse"), new { reason = "Yanlış daire" })).StatusCode);
        Assert.All(await ChargesAsync(site), c => Assert.Equal(c.GetProperty("amountMinorUnits").GetInt64(), c.GetProperty("remainingMinorUnits").GetInt64()));
    }

    [Fact]
    public async Task A_recurring_plan_creates_each_period_once()
    {
        var site = await NewSiteAsync();
        var aidat = await TypeAsync(site, "AIDAT");
        await Json(await site.Client.PostAsJsonAsync(site.Url("/recurring-plans"), new
        {
            chargeTypeId = aidat, name = "Aylık aidat", method = 1, amountMinorUnits = 150_000, frequencyMonths = 1, createDayOfMonth = 1,
            dueDayOfMonth = 10, startPeriod = "2026-09", endPeriod = (string?)null, includeVacantUnits = true, excludedUnitIds = Array.Empty<Guid>(),
            autoPublish = true, isActive = true
        }));
        var first = await Json(await site.Client.PostAsync(site.Url("/recurring-plans/run"), null));
        Assert.True(first.GetProperty("batchesCreated").GetInt32() >= 3); // Sep, Oct, Nov 2026
        var second = await Json(await site.Client.PostAsync(site.Url("/recurring-plans/run"), null));
        Assert.Equal(0, second.GetProperty("batchesCreated").GetInt32());

        var charges = await ChargesAsync(site);
        Assert.Equal(charges.Length, charges.Select(c => (c.GetProperty("unitId").GetGuid(), c.GetProperty("period").GetString(), c.GetProperty("debtorRole").GetInt32())).Distinct().Count());
        // September and October belong to the tenant only from October on.
        Assert.Equal("Malik 1", charges.Single(c => c.GetProperty("period").GetString() == "2026-09" && c.GetProperty("unitId").GetGuid() == site.Units[0]).GetProperty("debtorName").GetString());
        Assert.Equal("Kiracı 1", charges.Single(c => c.GetProperty("period").GetString() == "2026-10" && c.GetProperty("unitId").GetGuid() == site.Units[0]).GetProperty("debtorName").GetString());
    }

    [Fact]
    public async Task A_closed_period_takes_no_entries_and_only_the_system_admin_reopens_it()
    {
        var site = await NewSiteAsync();
        Assert.Equal(HttpStatusCode.NoContent, (await site.Client.PostAsJsonAsync(site.Url("/period-locks"), new { period = "2026-10" })).StatusCode);
        var payment = await site.Client.PostAsJsonAsync(site.Url("/payments"), new
        {
            unitId = site.Units[1], financialAccountId = site.Account, paymentMethod = 1, amountMinorUnits = 1000, paymentDate = "2026-10-15", description = "x"
        });
        Assert.Equal(HttpStatusCode.BadRequest, payment.StatusCode);
        Assert.Contains("Period.Locked", await payment.Content.ReadAsStringAsync());

        Assert.Equal(HttpStatusCode.Forbidden, (await site.Client.PostAsJsonAsync(site.Url("/period-locks/2026-10/unlock"), new { reason = "Düzeltme" })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await host.Client(host.SystemAdmin, systemAdmin: true)
            .PostAsJsonAsync(site.Url("/period-locks/2026-10/unlock"), new { reason = "Düzeltme" })).StatusCode);
    }

    [Fact]
    public async Task A_tenant_sees_only_their_charges_and_the_owner_also_sees_the_tenants()
    {
        var site = await NewSiteAsync();
        var aidat = await TypeAsync(site, "AIDAT");
        var demirbas = await TypeAsync(site, "DEMIRBAS");
        await Json(await ChargeAsync(site, aidat, 150_000, "2026-11", "2026-11-10", units: [site.Units[0]]));
        await Json(await ChargeAsync(site, demirbas, 80_000, "2026-11", "2026-11-30", units: [site.Units[0]]));

        var tenantView = await Json(await host.Client(site.Tenant).GetAsync(site.Url("/me/charges")));
        var tenantCharges = tenantView[0].GetProperty("charges").EnumerateArray().ToArray();
        Assert.Single(tenantCharges);
        Assert.Equal(150_000, tenantCharges[0].GetProperty("amountMinorUnits").GetInt64());

        var ownerView = await Json(await host.Client(site.Owner).GetAsync(site.Url("/me/charges")));
        Assert.Equal(2, ownerView[0].GetProperty("charges").GetArrayLength());
    }

    [Fact]
    public async Task A_resident_sees_their_payments_with_what_each_paid_and_downloads_only_their_receipts()
    {
        // 15.12.2026 (mobile): payment history and receipts for residents.
        var site = await NewSiteAsync();
        var aidat = await TypeAsync(site, "AIDAT");
        var demirbas = await TypeAsync(site, "DEMIRBAS");
        await Json(await ChargeAsync(site, aidat, 150_000, "2026-11", "2026-11-10", units: [site.Units[0]]));
        await Json(await ChargeAsync(site, demirbas, 80_000, "2026-11", "2026-11-30", units: [site.Units[0]]));
        await Json(await ChargeAsync(site, aidat, 150_000, "2026-11", "2026-11-10", units: [site.Units[1]]));
        var paid = await Json(await site.Client.PostAsJsonAsync(site.Url("/payments"), new
        {
            unitId = site.Units[0], financialAccountId = site.Account, paymentMethod = 1, amountMinorUnits = 230_000, paymentDate = "2026-11-05", description = "Nakit"
        }));
        var other = await Json(await site.Client.PostAsJsonAsync(site.Url("/payments"), new
        {
            unitId = site.Units[1], financialAccountId = site.Account, paymentMethod = 1, amountMinorUnits = 150_000, paymentDate = "2026-11-05", description = "Nakit"
        }));

        var tenant = host.Client(site.Tenant);
        var tenantPayments = await Json(await tenant.GetAsync(site.Url("/me/payments")));
        var mine = Assert.Single(tenantPayments.EnumerateArray());
        Assert.Equal(230_000, mine.GetProperty("amountMinorUnits").GetInt64());
        Assert.Equal(paid.GetProperty("receiptNumber").GetString(), mine.GetProperty("receiptNumber").GetString());
        Assert.False(mine.GetProperty("reversed").GetBoolean());
        // The tenant sees only the part that paid their own charge; the owner sees both.
        Assert.Equal(150_000, Assert.Single(mine.GetProperty("lines").EnumerateArray()).GetProperty("amountMinorUnits").GetInt64());
        var ownerPayments = await Json(await host.Client(site.Owner).GetAsync(site.Url("/me/payments")));
        Assert.Equal(2, ownerPayments[0].GetProperty("lines").GetArrayLength());

        var receipt = await tenant.GetAsync(site.Url($"/me/payments/{paid.GetProperty("ledgerEntryId").GetGuid()}/receipt/pdf"));
        Assert.Equal(HttpStatusCode.OK, receipt.StatusCode);
        Assert.Equal("application/pdf", receipt.Content.Headers.ContentType!.MediaType);
        Assert.Equal(HttpStatusCode.NotFound, (await tenant.GetAsync(site.Url($"/me/payments/{other.GetProperty("ledgerEntryId").GetGuid()}/receipt/pdf"))).StatusCode);
    }

    [Fact]
    public async Task Cancelling_a_batch_reverses_it_and_returns_the_paid_amount_to_credit()
    {
        var site = await NewSiteAsync();
        var aidat = await TypeAsync(site, "AIDAT");
        var batch = await Json(await ChargeAsync(site, aidat, 150_000, "2026-11", "2026-11-10", units: [site.Units[1]]));
        await Json(await site.Client.PostAsJsonAsync(site.Url("/payments"), new
        {
            unitId = site.Units[1], financialAccountId = site.Account, paymentMethod = 1, amountMinorUnits = 150_000, paymentDate = "2026-11-05", description = "Nakit"
        }));
        await Json(await site.Client.PostAsJsonAsync(site.Url($"/charge-batches/{batch.GetProperty("id").GetGuid()}/cancel"), new { reason = "Yanlış tutar" }));

        var account = await Json(await site.Client.GetAsync(site.Url($"/units/{site.Units[1]}/account")));
        Assert.Equal(150_000, account.GetProperty("creditMinorUnits").GetInt64());
        Assert.Equal(0, account.GetProperty("openMinorUnits").GetInt64());

        var summary = await Json(await site.Client.GetAsync(site.Url("/finance/summary")));
        Assert.Equal(0, summary.GetProperty("totalAssessedMinorUnits").GetInt64());
    }

    [Fact]
    public async Task The_hourly_scheduler_creates_due_recurring_charges_under_its_lock()
    {
        var site = await NewSiteAsync();
        var aidat = await TypeAsync(site, "AIDAT");
        await Json(await site.Client.PostAsJsonAsync(site.Url("/recurring-plans"), new
        {
            chargeTypeId = aidat, name = "Aidat", method = 1, amountMinorUnits = 100_000, frequencyMonths = 1, createDayOfMonth = 1,
            dueDayOfMonth = 10, startPeriod = "2026-11", endPeriod = (string?)null, includeVacantUnits = true, excludedUnitIds = Array.Empty<Guid>(),
            autoPublish = true, isActive = true
        }));
        var scheduler = new SiteManagement.Infrastructure.Charges.FinanceScheduler(
            host.Factory.Services.GetRequiredService<Microsoft.Extensions.DependencyInjection.IServiceScopeFactory>(), TimeProvider.System,
            Microsoft.Extensions.Logging.Abstractions.NullLogger<SiteManagement.Infrastructure.Charges.FinanceScheduler>.Instance);
        await scheduler.RunOnceAsync(CancellationToken.None);
        await scheduler.RunOnceAsync(CancellationToken.None);
        Assert.Equal(site.Units.Length, (await ChargesAsync(site)).Count(c => c.GetProperty("period").GetString() == "2026-11"));
    }

    [Fact]
    public async Task The_site_wide_list_is_newest_first_and_open_true_returns_only_open_debts()
    {
        // 15.12.2026: an imported site had more debts than the list's limit; its open debts, the newest, fell off the list.
        var site = await NewSiteAsync();
        var aidat = await TypeAsync(site, "AIDAT");
        foreach (var (period, due) in new[] { ("2026-10", "2026-10-10"), ("2026-11", "2026-11-10"), ("2026-12", "2026-12-10") })
            await Json(await ChargeAsync(site, aidat, 150_000, period, due, units: [site.Units[1]]));
        await Json(await site.Client.PostAsJsonAsync(site.Url("/payments"), new
        {
            unitId = site.Units[1], financialAccountId = site.Account, paymentMethod = 1, amountMinorUnits = 200_000, paymentDate = "2026-10-05", description = "Nakit"
        }));

        var all = await ChargesAsync(site);
        Assert.Equal(["2026-12", "2026-11", "2026-10"], all.Select(c => c.GetProperty("period").GetString()).ToArray());

        var open = (await Json(await site.Client.GetAsync(site.Url("/charges?open=true")))).EnumerateArray().ToArray();
        Assert.Equal(["2026-12", "2026-11"], open.Select(c => c.GetProperty("period").GetString()).ToArray());
        Assert.Equal(250_000, open.Sum(c => c.GetProperty("remainingMinorUnits").GetInt64()));

        // A unit's own list stays oldest first.
        var unit = (await Json(await site.Client.GetAsync(site.Url($"/charges?unitId={site.Units[1]}")))).EnumerateArray().ToArray();
        Assert.Equal("2026-10", unit[0].GetProperty("period").GetString());
    }

    [Fact]
    public async Task A_manager_reminds_chosen_debtors_now_and_learns_who_could_not_be_reached()
    {
        var site = await NewSiteAsync();
        var aidat = await TypeAsync(site, "AIDAT");
        await Json(await ChargeAsync(site, aidat, 150_000, "2026-11", "2026-11-10"));

        // Unit 1's debtor is the tenant with an account; unit 2's owner has no account and no e-mail yet.
        var first = await Json(await site.Client.PostAsJsonAsync(site.Url("/debt-reminders"),
            new { unitIds = site.Units, push = true, email = true, sms = false, note = "Lütfen ay sonuna kadar ödeyin." }));
        Assert.Equal(2, first.GetProperty("units").GetInt32());
        Assert.Equal(1, first.GetProperty("people").GetInt32());
        Assert.Equal(1, first.GetProperty("unreachable").GetInt32());

        await using (var db = host.NewDb())
        {
            var owner = await db.UnitOccupancies.SingleAsync(o => o.UnitId == site.Units[1]);
            owner.Email = "malik2@example.com";
            await db.SaveChangesAsync();
        }
        var second = await Json(await site.Client.PostAsJsonAsync(site.Url("/debt-reminders"), new { unitIds = new[] { site.Units[1] }, push = false, email = true, sms = false }));
        Assert.Equal(1, second.GetProperty("people").GetInt32());
        Assert.Equal(0, second.GetProperty("unreachable").GetInt32());

        var none = await site.Client.PostAsJsonAsync(site.Url("/debt-reminders"), new { unitIds = site.Units, push = false, email = false, sms = false });
        Assert.Equal(HttpStatusCode.BadRequest, none.StatusCode);
    }
}
