using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SiteManagement.Domain;
using SiteManagement.Infrastructure.Payables;

namespace SiteManagement.IntegrationTests;

/// <summary>16.12.2026: editing an expense's text, unit balances, advances, moving a payment, and the site's own bills.</summary>
[Collection(SiteManagementCollection.Name)]
public sealed class BalancesAndPayablesTests(SiteManagementHost host)
{
    private sealed record Site(Guid Id, Guid[] Units, Guid Account, HttpClient Client)
    {
        public string Url(string path) => $"/api/site-management/v1/properties/{Id}{path}";
    }

    private async Task<Site> NewSiteAsync(int units = 2)
    {
        var manager = Guid.NewGuid();
        var id = await host.SetupAsync(manager, $"Bakiye {Guid.NewGuid():N}"[..14], units);
        await using var db = host.NewDb();
        var unitIds = await db.Units.Where(u => u.PropertyId == id).OrderBy(u => u.UnitNumber).Select(u => u.Id).ToArrayAsync();
        var account = await db.FinancialAccounts.Where(a => a.PropertyId == id).Select(a => a.Id).FirstAsync();
        for (var i = 0; i < unitIds.Length; i++)
            db.UnitOccupancies.Add(new UnitOccupancy
            {
                Id = Guid.NewGuid(), PropertyId = id, UnitId = unitIds[i], Role = OccupancyRole.Owner, FullName = $"Malik {i + 1}",
                StartDate = new DateOnly(2020, 1, 1), IsActive = true, CreatedAtUtc = DateTimeOffset.UtcNow
            });
        await db.SaveChangesAsync();
        return new Site(id, unitIds, account, host.Client(manager));
    }

    private static async Task<JsonElement> Json(HttpResponseMessage response)
    {
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, $"{(int)response.StatusCode}: {text}");
        return text.Length == 0 ? default : JsonDocument.Parse(text).RootElement.Clone();
    }

    private static async Task<string> ErrorCode(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        return JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement.GetProperty("code").GetString()!;
    }

    private static async Task<Guid> TypeAsync(Site site, string code) =>
        (await Json(await site.Client.GetAsync(site.Url("/charge-types")))).EnumerateArray()
            .First(t => t.GetProperty("code").GetString() == code).GetProperty("id").GetGuid();

    private static async Task ChargeAsync(Site site, Guid type, long amount, string period, string due, Guid unit, string description) =>
        await Json(await site.Client.PostAsJsonAsync(site.Url("/charges"), new
        {
            chargeTypeId = type, method = 1, amountMinorUnits = amount, period, dueDate = due, description,
            scope = new { unitIds = new[] { unit }, includeVacant = true }, publish = true
        }));

    private static async Task<JsonElement> PayAsync(Site site, Guid unit, long amount, string date) =>
        await Json(await site.Client.PostAsJsonAsync(site.Url("/payments"), new
        {
            unitId = unit, financialAccountId = site.Account, paymentMethod = 2, amountMinorUnits = amount, paymentDate = date, description = "Havale"
        }));

    private static async Task<JsonElement> AccountAsync(Site site, Guid unit) =>
        await Json(await site.Client.GetAsync(site.Url($"/units/{unit}/account")));

    private static JsonElement Charge(JsonElement account, string description) =>
        account.GetProperty("charges").EnumerateArray().Single(c => c.GetProperty("description").GetString() == description);

    private static async Task<Guid> ExpenseAsync(Site site, string category, string title, string? vendor, long amount, string date) =>
        (await Json(await site.Client.PostAsJsonAsync(site.Url("/expenses"), new
        {
            financialAccountId = site.Account, category, title, vendorName = vendor, amountMinorUnits = amount, expenseDate = date,
            hasDocument = false, noDocumentReason = "Test"
        }))).GetProperty("id").GetGuid();

    [Fact]
    public async Task An_expense_title_payee_and_note_can_be_edited_but_not_after_it_is_reversed()
    {
        var site = await NewSiteAsync();
        var id = await ExpenseAsync(site, "Doğalgaz", "SÜRMELİ GAZ TAHSİLAT 123456 FATURA ÖDEMESİ", null, 100_00, "2026-12-01");

        var edited = await Json(await site.Client.PutAsJsonAsync(site.Url($"/expenses/{id}/details"),
            new { title = "  Sürmeli Gaz  ", vendorName = "Sürmeli Gaz", noDocumentReason = "Fatura e-postada" }));
        Assert.Equal("Sürmeli Gaz", edited.GetProperty("title").GetString());
        Assert.Equal("Sürmeli Gaz", edited.GetProperty("vendorName").GetString());
        Assert.Equal("Fatura e-postada", edited.GetProperty("noDocumentReason").GetString());
        Assert.Equal(100_00, edited.GetProperty("amountMinorUnits").GetInt64());

        Assert.Equal("Expense.Invalid", await ErrorCode(await site.Client.PutAsJsonAsync(site.Url($"/expenses/{id}/details"), new { title = " " })));
        Assert.Equal(HttpStatusCode.NotFound, (await site.Client.PutAsJsonAsync(site.Url($"/expenses/{Guid.NewGuid()}/details"), new { title = "X" })).StatusCode);

        var ledger = edited.GetProperty("ledgerEntryId").GetGuid();
        await Json(await site.Client.PostAsJsonAsync(site.Url($"/ledger/{ledger}/reverse"), new { reason = "Yanlış" }));
        Assert.Equal("Expense.Reversed", await ErrorCode(await site.Client.PutAsJsonAsync(site.Url($"/expenses/{id}/details"), new { title = "Y" })));
    }

    [Fact]
    public async Task Balances_list_open_overdue_and_advance_and_an_advance_can_be_applied()
    {
        var site = await NewSiteAsync();
        var aidat = await TypeAsync(site, "AIDAT");
        await ChargeAsync(site, aidat, 1500_00, "2026-10", "2026-10-10", site.Units[0], "Aidat Ekim");
        await ChargeAsync(site, aidat, 1500_00, "2099-01", "2099-01-10", site.Units[0], "Aidat 2099");
        // Unit 2 pays before it owes anything: all of it is an advance.
        await PayAsync(site, site.Units[1], 400_00, "2026-10-01");

        var rows = (await Json(await site.Client.GetAsync(site.Url("/balances")))).EnumerateArray().ToArray();
        Assert.Equal(2, rows.Length);
        var first = rows.Single(r => r.GetProperty("unitId").GetGuid() == site.Units[0]);
        Assert.Equal(3000_00, first.GetProperty("openMinorUnits").GetInt64());
        Assert.Equal(1500_00, first.GetProperty("overdueMinorUnits").GetInt64());
        Assert.Equal(2, first.GetProperty("openChargeCount").GetInt32());
        Assert.Equal("2026-10-10", first.GetProperty("oldestDueDate").GetString());
        Assert.Equal("Malik 1", first.GetProperty("residentName").GetString());
        var second = rows.Single(r => r.GetProperty("unitId").GetGuid() == site.Units[1]);
        Assert.Equal(400_00, second.GetProperty("creditMinorUnits").GetInt64());
        Assert.Equal(-400_00, second.GetProperty("netMinorUnits").GetInt64());

        Assert.Equal("Credit.None", await ErrorCode(await site.Client.PostAsync(site.Url($"/units/{site.Units[0]}/credit/apply"), null)));

        // A new charge uses the advance as soon as it is published.
        await Json(await site.Client.PostAsJsonAsync(site.Url("/charges"), new
        {
            chargeTypeId = aidat, method = 1, amountMinorUnits = 1500_00, period = "2026-11", dueDate = "2026-11-10", description = "Aidat Kasım",
            scope = new { unitIds = new[] { site.Units[1] }, includeVacant = true }, publish = true
        }));
        var account = await AccountAsync(site, site.Units[1]);
        Assert.Equal(0, account.GetProperty("creditMinorUnits").GetInt64());
        Assert.Equal(1100_00, account.GetProperty("openMinorUnits").GetInt64());
    }

    [Fact]
    public async Task A_payment_can_be_moved_to_other_charges_and_the_rest_becomes_an_advance()
    {
        var site = await NewSiteAsync();
        var aidat = await TypeAsync(site, "AIDAT");
        var unit = site.Units[0];
        await ChargeAsync(site, aidat, 1000_00, "2026-08", "2026-08-10", unit, "Aidat Ağustos");
        await ChargeAsync(site, aidat, 1000_00, "2026-09", "2026-09-10", unit, "Aidat Eylül");
        await ChargeAsync(site, aidat, 500_00, "2026-10", "2026-10-10", unit, "Ek Ekim");
        var payment = await PayAsync(site, unit, 1000_00, "2026-09-15");
        var entryId = payment.GetProperty("ledgerEntryId").GetGuid();

        var account = await AccountAsync(site, unit);
        var august = Charge(account, "Aidat Ağustos");
        var september = Charge(account, "Aidat Eylül");
        var october = Charge(account, "Ek Ekim");
        Assert.Equal(1000_00, august.GetProperty("paidMinorUnits").GetInt64());

        // The old program had the payment on September: move 900 there and leave 100 as an advance.
        var moved = await Json(await site.Client.PostAsJsonAsync(site.Url($"/payments/{entryId}/reallocate"), new
        {
            allocations = new[] { new { chargeId = september.GetProperty("id").GetGuid(), amountMinorUnits = 900_00L } }
        }));
        Assert.Equal(900_00, moved.GetProperty("allocatedMinorUnits").GetInt64());
        Assert.Equal(100_00, moved.GetProperty("leftMinorUnits").GetInt64());

        account = await AccountAsync(site, unit);
        Assert.Equal(0, Charge(account, "Aidat Ağustos").GetProperty("paidMinorUnits").GetInt64());
        Assert.Equal(900_00, Charge(account, "Aidat Eylül").GetProperty("paidMinorUnits").GetInt64());
        Assert.Equal(100_00, account.GetProperty("creditMinorUnits").GetInt64());

        var payments = (await Json(await site.Client.GetAsync(site.Url($"/units/{unit}/payments")))).EnumerateArray().ToArray();
        var allocation = Assert.Single(payments.Single().GetProperty("allocations").EnumerateArray());
        Assert.Equal("Aidat Eylül", allocation.GetProperty("chargeDescription").GetString());

        // More than a charge's remaining, or more than the payment, is refused.
        Assert.Equal("Payment.ChargeOverpaid", await ErrorCode(await site.Client.PostAsJsonAsync(site.Url($"/payments/{entryId}/reallocate"), new
        {
            allocations = new[] { new { chargeId = october.GetProperty("id").GetGuid(), amountMinorUnits = 500_01L } }
        })));
        Assert.Equal("Payment.TooMuch", await ErrorCode(await site.Client.PostAsJsonAsync(site.Url($"/payments/{entryId}/reallocate"), new
        {
            allocations = new[]
            {
                new { chargeId = august.GetProperty("id").GetGuid(), amountMinorUnits = 600_00L },
                new { chargeId = september.GetProperty("id").GetGuid(), amountMinorUnits = 600_00L }
            }
        })));

        // The advance goes back to the oldest open charge when applied.
        var applied = await Json(await site.Client.PostAsync(site.Url($"/units/{unit}/credit/apply"), null));
        Assert.Equal(100_00, applied.GetProperty("appliedMinorUnits").GetInt64());
        account = await AccountAsync(site, unit);
        Assert.Equal(100_00, Charge(account, "Aidat Ağustos").GetProperty("paidMinorUnits").GetInt64());
    }

    [Fact]
    public async Task An_advance_is_refunded_as_a_closed_charge_and_an_expense_without_touching_other_debts()
    {
        var site = await NewSiteAsync();
        var aidat = await TypeAsync(site, "AIDAT");
        var unit = site.Units[0];
        await PayAsync(site, unit, 500_00, "2026-10-01");
        // A charge added later by a direct database write keeps the advance (publishing would have used it).
        await using (var db = host.NewDb())
        {
            var batchId = Guid.NewGuid();
            db.ChargeBatches.Add(new ChargeBatch
            {
                Id = batchId, PropertyId = site.Id, Kind = ChargeBatchKind.Single, Status = ChargeBatchStatus.Published, ChargeTypeId = aidat,
                Period = "2026-11", Description = "Aidat Kasım", Method = DistributionMethod.FixedPerUnit, TotalMinorUnits = 1000_00, LineCount = 1,
                EntryDate = new DateOnly(2026, 11, 1), DueDate = new DateOnly(2026, 11, 10), CreatedAtUtc = DateTimeOffset.UtcNow
            });
            db.Charges.Add(new Charge
            {
                Id = Guid.NewGuid(), PropertyId = site.Id, BatchId = batchId, UnitId = unit, ChargeTypeId = aidat, Period = "2026-11",
                Description = "Aidat Kasım", AmountMinorUnits = 1000_00, EntryDate = new DateOnly(2026, 11, 1), DueDate = new DateOnly(2026, 11, 10),
                Status = ChargeStatus.Open, DebtorName = "Malik 1", CreatedAtUtc = DateTimeOffset.UtcNow
            });
            await db.SaveChangesAsync();
        }

        Assert.Equal("Credit.TooMuch", await ErrorCode(await site.Client.PostAsJsonAsync(site.Url($"/units/{unit}/credit/refund"), new
        {
            financialAccountId = site.Account, amountMinorUnits = 600_00L, date = "2026-12-16"
        })));
        var refund = await Json(await site.Client.PostAsJsonAsync(site.Url($"/units/{unit}/credit/refund"), new
        {
            financialAccountId = site.Account, amountMinorUnits = 300_00L, date = "2026-12-16", description = "Taşındı"
        }));

        var account = await AccountAsync(site, unit);
        Assert.Equal(200_00, account.GetProperty("creditMinorUnits").GetInt64());
        Assert.Equal(0, Charge(account, "Aidat Kasım").GetProperty("paidMinorUnits").GetInt64());
        var refundCharge = Charge(account, "Avans iadesi · Taşındı");
        Assert.Equal(refund.GetProperty("chargeId").GetGuid(), refundCharge.GetProperty("id").GetGuid());
        Assert.Equal((int)ChargeStatus.Paid, refundCharge.GetProperty("status").GetInt32());

        var expenses = (await Json(await site.Client.GetAsync(site.Url("/expenses?category=Avans%20iadesi")))).EnumerateArray().ToArray();
        var expense = Assert.Single(expenses);
        Assert.Equal(300_00, expense.GetProperty("amountMinorUnits").GetInt64());
        Assert.Equal("Malik 1", expense.GetProperty("vendorName").GetString());
    }

    private static object Bill(string payee, long amount, string due, string category = "Asansör Bakım", string? title = null) =>
        new { payeeName = payee, category, title = title ?? "Aylık bakım", amountMinorUnits = amount, dueDate = due, invoiceNumber = "F-1", note = (string?)null };

    [Fact]
    public async Task A_bill_is_paid_in_parts_writes_expenses_and_a_reversed_expense_reopens_it()
    {
        var site = await NewSiteAsync();
        var bill = await Json(await site.Client.PostAsJsonAsync(site.Url("/payables"), Bill("Kılıç Asansör", 3600_00, "2026-12-25")));
        var id = bill.GetProperty("id").GetGuid();
        Assert.Equal("open", bill.GetProperty("status").GetString());

        Assert.Equal("Payable.TooMuch", await ErrorCode(await site.Client.PostAsJsonAsync(site.Url($"/payables/{id}/pay"), new
        {
            financialAccountId = site.Account, amountMinorUnits = 3600_01L, paidOn = "2026-12-16", hasDocument = false
        })));
        var partial = await Json(await site.Client.PostAsJsonAsync(site.Url($"/payables/{id}/pay"), new
        {
            financialAccountId = site.Account, amountMinorUnits = 1600_00L, paidOn = "2026-12-16", hasDocument = false
        }));
        Assert.Equal("partial", partial.GetProperty("status").GetString());
        Assert.Equal(2000_00, partial.GetProperty("remainingMinorUnits").GetInt64());
        Assert.Equal("Payable.HasPayments", await ErrorCode(await site.Client.PostAsJsonAsync(site.Url($"/payables/{id}/cancel"), new { reason = "x" })));

        var paid = await Json(await site.Client.PostAsJsonAsync(site.Url($"/payables/{id}/pay"), new
        {
            financialAccountId = site.Account, amountMinorUnits = 2000_00L, paidOn = "2026-12-17", hasDocument = false
        }));
        Assert.Equal("paid", paid.GetProperty("status").GetString());
        Assert.Equal(2, paid.GetProperty("payments").GetArrayLength());

        var expenses = (await Json(await site.Client.GetAsync(site.Url("/expenses?category=Asans%C3%B6r%20Bak%C4%B1m")))).EnumerateArray().ToArray();
        Assert.Equal(2, expenses.Length);
        Assert.All(expenses, e => Assert.Equal("Kılıç Asansör", e.GetProperty("vendorName").GetString()));

        // Reversing one expense reopens what it paid.
        var ledger = expenses.Single(e => e.GetProperty("amountMinorUnits").GetInt64() == 2000_00).GetProperty("ledgerEntryId").GetGuid();
        await Json(await site.Client.PostAsJsonAsync(site.Url($"/ledger/{ledger}/reverse"), new { reason = "Yanlış" }));
        var reopened = await Json(await site.Client.GetAsync(site.Url($"/payables/{id}")));
        Assert.Equal("partial", reopened.GetProperty("status").GetString());
        Assert.Equal(2000_00, reopened.GetProperty("remainingMinorUnits").GetInt64());

        // The amount cannot drop below what was paid; a bill without payments can be cancelled.
        Assert.Equal("Payable.BelowPaid", await ErrorCode(await site.Client.PutAsJsonAsync(site.Url($"/payables/{id}"), Bill("Kılıç Asansör", 1000_00, "2026-12-25"))));
        var other = (await Json(await site.Client.PostAsJsonAsync(site.Url("/payables"), Bill("Bekir Bey", 1500_00, "2026-12-20", "Muhasebe")))).GetProperty("id").GetGuid();
        Assert.Equal("cancelled", (await Json(await site.Client.PostAsJsonAsync(site.Url($"/payables/{other}/cancel"), new { reason = "Mükerrer" })))
            .GetProperty("status").GetString());
    }

    [Fact]
    public async Task A_typed_expense_with_the_same_payee_and_amount_closes_the_bill_and_others_can_be_linked()
    {
        var site = await NewSiteAsync();
        var salary = (await Json(await site.Client.PostAsJsonAsync(site.Url("/payables"),
            Bill("Abdulkadir Çiçek", 14000_00, "2026-12-15", "Çalışan Maaş", "Aralık maaşı")))).GetProperty("id").GetGuid();
        var accountant = (await Json(await site.Client.PostAsJsonAsync(site.Url("/payables"),
            Bill("Bekir Bey", 1500_00, "2026-12-20", "Muhasebe", "Muhasebe")))).GetProperty("id").GetGuid();

        // Same payee (letters folded) and amount: closed by itself.
        await ExpenseAsync(site, "Çalışan Maaş", "Maaş", "ABDULKADIR CICEK", 14000_00, "2026-12-16");
        Assert.Equal("paid", (await Json(await site.Client.GetAsync(site.Url($"/payables/{salary}")))).GetProperty("status").GetString());

        // Another payee: stays open, but shows up as a candidate and can be linked by hand.
        var expense = await ExpenseAsync(site, "Muhasebe", "Muhasebe ücreti", "Muhasebeci", 1500_00, "2026-12-16");
        Assert.Equal("open", (await Json(await site.Client.GetAsync(site.Url($"/payables/{accountant}")))).GetProperty("status").GetString());
        var candidates = (await Json(await site.Client.GetAsync(site.Url($"/payables/{accountant}/candidates")))).EnumerateArray().ToArray();
        Assert.Contains(candidates, c => c.GetProperty("expenseId").GetGuid() == expense && c.GetProperty("likely").GetBoolean());
        var linked = await Json(await site.Client.PostAsJsonAsync(site.Url($"/payables/{accountant}/link-expense"), new { expenseId = expense }));
        Assert.Equal("paid", linked.GetProperty("status").GetString());
        Assert.Equal("Payable.HasPayments", await ErrorCode(await site.Client.PostAsJsonAsync(site.Url($"/payables/{accountant}/cancel"), new { reason = "x" })));
    }

    [Fact]
    public async Task A_monthly_bill_opens_once_per_month_and_managers_are_reminded_once_per_stage()
    {
        var site = await NewSiteAsync();
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, TimeZoneInfo.FindSystemTimeZoneById("Europe/Istanbul")).DateTime);
        var start = today.AddMonths(-2);
        var plan = await Json(await site.Client.PostAsJsonAsync(site.Url("/recurring-payables"), new
        {
            payeeName = "Kılıç Asansör", category = "Asansör Bakım", title = "Asansör bakımı", amountMinorUnits = 3600_00L, dayOfMonth = 28,
            startPeriod = $"{start.Year:D4}-{start.Month:D2}", isActive = true
        }));
        Assert.Equal($"{today.Year:D4}-{today.Month:D2}", plan.GetProperty("lastPeriod").GetString());
        var bills = (await Json(await site.Client.GetAsync(site.Url("/payables")))).EnumerateArray().ToArray();
        Assert.Equal(3, bills.Length);

        using var scope = host.Factory.Services.CreateScope();
        var ops = scope.ServiceProvider.GetRequiredService<PayableOperations>();
        Assert.Equal(0, await ops.RunRecurringAsync(site.Id, today, CancellationToken.None));

        // A bill due in three days: one reminder, and not a second time.
        var soon = today.AddDays(3);
        var billId = (await Json(await site.Client.PostAsJsonAsync(site.Url("/payables"), Bill("Bekir Bey", 1500_00, soon.ToString("yyyy-MM-dd"), "Muhasebe"))))
            .GetProperty("id").GetGuid();
        Assert.True(await ops.RunRemindersAsync(site.Id, today, CancellationToken.None) >= 1);
        Assert.Equal(0, await ops.RunRemindersAsync(site.Id, today, CancellationToken.None));
        await using var db = host.NewDb();
        Assert.True(await db.ReminderDispatchLogs.AnyAsync(r => r.LedgerEntryId == billId && r.ReminderKind == "PayBefore3"));

        var summary = await Json(await site.Client.GetAsync(site.Url("/payables/summary")));
        Assert.Equal(4, summary.GetProperty("openCount").GetInt32());
        Assert.True(summary.GetProperty("overdueCount").GetInt32() >= 2);
    }
}
