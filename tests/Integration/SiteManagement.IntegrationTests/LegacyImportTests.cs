using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SiteManagement.Domain;

namespace SiteManagement.IntegrationTests;

/// <summary>14.12.2026: the old desktop program's history moved into an empty site once, after a dry run that writes nothing.</summary>
[Collection(SiteManagementCollection.Name)]
public sealed class LegacyImportTests(SiteManagementHost host)
{
    private static object Package() => new
    {
        source = "SiteOtomasyon (test)",
        exportedAtUtc = "2026-12-14T18:00:00Z",
        units = new object[]
        {
            new { id = 1, block = "A", number = 1, floor = 1 },
            new { id = 2, block = "A", number = 2, floor = 1 },
            new { id = 3, block = "A", number = 0, floor = 0 }
        },
        people = new object[]
        {
            new { id = 11, unitId = 1, fullName = "Ali Malik", phone = "0532 111 22 33", status = "Oturuyor", role = "Malik" },
            new { id = 12, unitId = 2, fullName = "Veli Kiracı", phone = "0533 111 22 33", status = "Oturuyor", role = "Kiracı", ownerName = "Ayşe Malik", ownerPhone = "0534 111 22 33" },
            new { id = 13, unitId = 2, fullName = "Eski Sakin", phone = "0535 111 22 33", status = "Taşındı", role = "Malik" }
        },
        incomeTypes = new object[] { new { id = 1, name = "Aidat" }, new { id = 2, name = "Yakıt" }, new { id = 3, name = "Depozito" } },
        incomes = new object[]
        {
            Income(101, 11, 1, 750, 750, "Ödendi", "2024", "MART", "2024-03-01", "2024-03-15", "2024-03-05"),
            Income(102, 11, 1, 750, 800, "Ödendi", "2024", "NİSAN", "2024-04-01", "2024-04-15", "2024-04-03"),
            Income(103, 11, 1, 750, 0, "Ödenmedi", "2024", "MAYIS", "2024-05-01", "2024-05-15", "0001-01-01"),
            Income(104, 12, 2, 300, 300, "Ödenmedi", "2024", "ŞUBAT", "2024-02-01", "2024-02-20", "2024-02-10"),
            Income(105, 12, 3, 1500, 0, "Muaf", "2024", "MART", "2024-03-01", "2024-03-15", "0001-01-01"),
            Income(106, 13, 1, 750, 750, "Ödendi", "2024", "OCAK", "2024-01-01", "2024-01-15", "0001-01-01")
        },
        expenseTypes = new object[] { new { id = 1, name = "Elektrik G Blok", vendor = "Elektrik A.Ş." } },
        expenses = new object[]
        {
            new { id = 201, typeId = 1, title = "Ocak faturası", status = "Ödendi", amount = 100m, paid = 100m, debtDate = "2024-01-20", paidDate = "2024-01-25" },
            new { id = 202, typeId = 1, title = "Şubat faturası", status = "Ödenmedi", amount = 200m, paid = 150m, debtDate = "2024-02-20", paidDate = "2024-02-26" }
        }
    };

    private static object Income(int id, int person, int type, decimal debt, decimal paid, string status, string year, string month, string debtDate, string due, string paidDate) =>
        new { id, personId = person, typeId = type, debt, paid, status, year, month, debtDate, dueDate = due, paidDate };

    private static async Task<JsonElement> Json(HttpResponseMessage response)
    {
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, $"{(int)response.StatusCode}: {text}");
        return JsonDocument.Parse(text).RootElement.Clone();
    }

    [Fact]
    public async Task A_dry_run_writes_nothing_and_the_import_matches_it_once()
    {
        var manager = Guid.NewGuid();
        var id = await host.SetupAsync(manager, $"Eski {Guid.NewGuid():N}"[..12]);
        Guid account;
        await using (var db = host.NewDb()) account = (await db.FinancialAccounts.FirstAsync(a => a.PropertyId == id)).Id;
        var admin = host.Client(host.SystemAdmin, systemAdmin: true);
        var url = $"/api/site-management/v1/admin/properties/{id}/legacy-import";
        object Body(bool dryRun) => new
        {
            package = Package(),
            options = new
            {
                financialAccountId = account, paymentMethod = 2, blockNames = new Dictionary<string, string> { ["A"] = "A Blok" },
                newUnits = new[] { new { block = "A", number = 0, unitType = 4 } }, dryRun
            }
        };

        // Only the system admin imports.
        Assert.Equal(HttpStatusCode.Forbidden, (await host.Client(manager).PostAsJsonAsync(url, Body(true))).StatusCode);

        // The admin screen reads the site's accounts and blocks first; an empty site lists nothing in the way.
        var target = await Json(await admin.GetAsync(url));
        Assert.Empty(target.GetProperty("notEmpty").EnumerateArray());
        Assert.Contains(target.GetProperty("accounts").EnumerateArray(), a => a.GetProperty("id").GetGuid() == account);
        Assert.Equal(["A-1", "A-2"], target.GetProperty("blocks")[0].GetProperty("units").EnumerateArray().Select(u => u.GetString()!).ToArray());

        var dry = await Json(await admin.PostAsJsonAsync(url, Body(true)));
        await using (var db = host.NewDb())
        {
            Assert.False(await db.Charges.AnyAsync(c => c.PropertyId == id));
            Assert.False(await db.UnitOccupancies.AnyAsync(o => o.PropertyId == id));
            Assert.False(await db.Units.AnyAsync(u => u.PropertyId == id && u.UnitNumber == "A-0"));
        }

        var real = await Json(await admin.PostAsJsonAsync(url, Body(false)));
        foreach (var field in new[] { "unitsMatched", "unitsCreated", "occupanciesCreated", "charges", "chargedMinorUnits", "exemptCharges",
                     "exemptMinorUnits", "payments", "paidMinorUnits", "creditMinorUnits", "openMinorUnits", "expenses", "expenseMinorUnits" })
            Assert.Equal(dry.GetProperty(field).GetInt64(), real.GetProperty(field).GetInt64());

        Assert.Equal(2, real.GetProperty("unitsMatched").GetInt32());
        Assert.Equal(1, real.GetProperty("unitsCreated").GetInt32());
        Assert.Equal(4, real.GetProperty("occupanciesCreated").GetInt32());          // three people and the tenant's owner
        Assert.Equal(6, real.GetProperty("charges").GetInt32());
        Assert.Equal(3300_00, real.GetProperty("chargedMinorUnits").GetInt64());     // the muaf row is not owed
        Assert.Equal(1, real.GetProperty("exemptCharges").GetInt32());
        Assert.Equal(1500_00, real.GetProperty("exemptMinorUnits").GetInt64());
        Assert.Equal(4, real.GetProperty("payments").GetInt32());
        Assert.Equal(2600_00, real.GetProperty("paidMinorUnits").GetInt64());
        Assert.Equal(700_00, real.GetProperty("openMinorUnits").GetInt64());         // May less the 50 TL paid over in April
        Assert.Equal(0, real.GetProperty("creditMinorUnits").GetInt64());
        Assert.Equal(2, real.GetProperty("expenses").GetInt32());
        Assert.Equal(250_00, real.GetProperty("expenseMinorUnits").GetInt64());
        var warnings = real.GetProperty("warnings").EnumerateArray().Select(w => w.GetString()!).ToArray();
        Assert.Contains(warnings, w => w.Contains("tarihi eski programda boştu"));
        Assert.Contains(warnings, w => w.Contains("ödenen tutar aktarıldı"));

        await using (var db = host.NewDb())
        {
            var unit2 = await db.Units.SingleAsync(u => u.PropertyId == id && u.UnitNumber == "A-2");
            var people = await db.UnitOccupancies.Where(o => o.UnitId == unit2.Id).ToListAsync();
            Assert.Contains(people, o => o.FullName == "Veli Kiracı" && o.Role == OccupancyRole.Tenant && o.IsActive);
            Assert.Contains(people, o => o.FullName == "Ayşe Malik" && o.Role == OccupancyRole.Owner && o.IsActive);
            Assert.Contains(people, o => o.FullName == "Eski Sakin" && !o.IsActive && o.EndDate == new DateOnly(2024, 1, 1));
            Assert.Equal(UnitType.CommonArea, (await db.Units.SingleAsync(u => u.PropertyId == id && u.UnitNumber == "A-0")).UnitType);

            var yakit = await db.Charges.SingleAsync(c => c.PropertyId == id && c.Period == "2024-02");
            Assert.Equal(ChargeStatus.Paid, yakit.Status);
            Assert.Equal("ISINMA", (await db.ChargeTypes.SingleAsync(t => t.Id == yakit.ChargeTypeId)).Code);
            var muaf = await db.Charges.SingleAsync(c => c.PropertyId == id && c.AmountMinorUnits == 1500_00);
            Assert.Equal(ChargeStatus.Cancelled, muaf.Status);
            Assert.True(await db.LedgerEntries.AnyAsync(e => e.ReversalOfEntryId == muaf.LedgerEntryId));
            Assert.False(await db.LedgerEntries.AnyAsync(e => e.PropertyId == id && e.ReceiptNumber != null));
            Assert.False(await db.NotificationOutbox.AnyAsync(n => n.PropertyId == id));
            Assert.Equal(1, await db.AuditLogEntries.CountAsync(a => a.PropertyId == id && a.Action == "LegacyImported"));
        }

        Assert.NotEmpty((await Json(await admin.GetAsync(url))).GetProperty("notEmpty").EnumerateArray());

        // The site is no longer empty: a second import is refused.
        var again = await admin.PostAsJsonAsync(url, Body(false));
        Assert.Equal(HttpStatusCode.BadRequest, again.StatusCode);
        Assert.Contains("Legacy.NotEmpty", await again.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task A_unit_the_site_lacks_stops_the_import_before_anything_is_written()
    {
        var manager = Guid.NewGuid();
        var id = await host.SetupAsync(manager, $"Eski {Guid.NewGuid():N}"[..12]);
        Guid account;
        await using (var db = host.NewDb()) account = (await db.FinancialAccounts.FirstAsync(a => a.PropertyId == id)).Id;
        var response = await host.Client(host.SystemAdmin, systemAdmin: true).PostAsJsonAsync($"/api/site-management/v1/admin/properties/{id}/legacy-import", new
        {
            package = Package(),
            options = new { financialAccountId = account, paymentMethod = 2, blockNames = new Dictionary<string, string> { ["A"] = "A Blok" }, dryRun = false }
        });
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("A-0", await response.Content.ReadAsStringAsync());
        await using var check = host.NewDb();
        Assert.False(await check.UnitOccupancies.AnyAsync(o => o.PropertyId == id));
    }

    /// <summary>14.12.2026: a unit that changed hands. Rows carry their own dates, new people come without an old id, and a
    /// charge for a period after its person left goes to whoever was in the unit then (tenant first, else owner).</summary>
    [Fact]
    public async Task Charges_after_a_person_left_go_to_whoever_was_in_the_unit_then()
    {
        var manager = Guid.NewGuid();
        var id = await host.SetupAsync(manager, $"Devir {Guid.NewGuid():N}"[..12]);
        Guid account;
        await using (var db = host.NewDb()) account = (await db.FinancialAccounts.FirstAsync(a => a.PropertyId == id)).Id;
        var package = new
        {
            source = "SiteOtomasyon (test)",
            exportedAtUtc = "2026-12-14T18:00:00Z",
            units = new object[] { new { id = 1, block = "A", number = 1, floor = 1 }, new { id = 2, block = "A", number = 2, floor = 1 } },
            people = new object[]
            {
                new { id = 21, unitId = 1, fullName = "Eski Malik", status = "Taşındı", role = "Malik", createdAt = "2024-02-24T00:00:00", endDate = "2026-09-30" },
                new { id = 22, unitId = 1, fullName = "Giden Kiracı", status = "Oturuyor", role = "Kiracı", createdAt = "2024-03-15T00:00:00", endDate = "2026-08-31" },
                new { id = 23, unitId = 2, fullName = "Taşınan Kiracı", status = "Oturuyor", role = "Kiracı", createdAt = "2024-02-24T00:00:00", ownerName = "Boş Malik", endDate = "2026-08-31" },
                new { id = -1, unitId = 1, fullName = "Alıcı", status = "Oturuyor", role = "Kiracı", startDate = "2026-09-01", endDate = "2026-09-30" },
                new { id = -2, unitId = 1, fullName = "Alıcı", status = "Oturuyor", role = "Malik", startDate = "2026-10-01" },
                new { id = -3, unitId = 2, fullName = "Yeni Kiracı", status = "Oturuyor", role = "Kiracı", ownerName = "boş malik", startDate = "2026-11-01" }
            },
            incomeTypes = new object[] { new { id = 1, name = "Aidat" } },
            incomes = new object[]
            {
                Income(301, 22, 1, 1500, 1500, "Ödendi", "2026", "AĞUSTOS", "2026-08-21", "2026-08-31", "2026-08-21"),
                Income(302, 22, 1, 1500, 0, "Ödenmedi", "2026", "EYLÜL", "2026-09-22", "2026-09-30", "0001-01-01"),
                Income(303, 22, 1, 1500, 0, "Ödenmedi", "2026", "EKİM", "2026-11-06", "2026-11-15", "0001-01-01"),
                Income(304, 23, 1, 1500, 1500, "Ödendi", "2026", "EYLÜL", "2026-09-22", "2026-09-30", "2026-09-22")
            },
            expenseTypes = Array.Empty<object>(),
            expenses = Array.Empty<object>()
        };
        var report = await Json(await host.Client(host.SystemAdmin, systemAdmin: true).PostAsJsonAsync($"/api/site-management/v1/admin/properties/{id}/legacy-import", new
        {
            package,
            options = new { financialAccountId = account, paymentMethod = 2, blockNames = new Dictionary<string, string> { ["A"] = "A Blok" }, dryRun = false }
        }));
        Assert.Equal(7, report.GetProperty("occupanciesCreated").GetInt32());   // six rows and one owner named on two tenant rows
        Assert.Equal(3000_00, report.GetProperty("openMinorUnits").GetInt64());
        Assert.Contains(report.GetProperty("warnings").EnumerateArray(), w => w.GetString()!.StartsWith("3 borç kaydı"));

        await using var check = host.NewDb();
        var people = await check.UnitOccupancies.Where(o => o.PropertyId == id).ToListAsync();
        var charges = await check.Charges.Where(c => c.PropertyId == id).ToListAsync();
        UnitOccupancy Who(string period, int amount, string unit) => people.Single(o => o.Id == charges.Single(c => c.Period == period
            && c.UnitId == check.Units.Single(u => u.PropertyId == id && u.UnitNumber == unit).Id).UnitOccupancyId);
        Assert.Equal("Giden Kiracı", Who("2026-08", 1500, "A-1").FullName);
        Assert.Equal((OccupancyRole.Tenant, "Alıcı"), (Who("2026-09", 1500, "A-1").Role, Who("2026-09", 1500, "A-1").FullName));
        Assert.Equal((OccupancyRole.Owner, "Alıcı"), (Who("2026-10", 1500, "A-1").Role, Who("2026-10", 1500, "A-1").FullName));
        var empty = Who("2026-09", 1500, "A-2");
        Assert.Equal((OccupancyRole.Owner, "Boş Malik"), (empty.Role, empty.FullName));
        Assert.Equal(ChargeStatus.Paid, charges.Single(c => c.UnitOccupancyId == empty.Id).Status);
        Assert.Single(people, o => o.Role == OccupancyRole.Owner && o.UnitId == empty.UnitId);
        Assert.Contains(people, o => o.FullName == "Eski Malik" && o.EndDate == new DateOnly(2026, 9, 30) && !o.IsActive);
        Assert.Contains(people, o => o.FullName == "Giden Kiracı" && o.EndDate == new DateOnly(2026, 8, 31) && !o.IsActive);
        Assert.Contains(people, o => o.FullName == "Yeni Kiracı" && o.StartDate == new DateOnly(2026, 11, 1) && o.IsActive);
    }
}
