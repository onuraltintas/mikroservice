using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SiteManagement.API.Security;
using SiteManagement.Domain;

namespace SiteManagement.IntegrationTests;

/// <summary>Review K1–K3 (27.11.2026): who may call what on a property, checked on the real host.</summary>
[Collection(SiteManagementCollection.Name)]
public sealed class PropertyAccessTests(SiteManagementHost host)
{
    private const string Base = "/api/site-management/v1/properties/{propertyId:guid}";

    private static readonly PropertyRole[] M = PropertyRoleSets.Manager;
    private static readonly PropertyRole[] O = PropertyRoleSets.Oversight;
    private static readonly PropertyRole[] Op = PropertyRoleSets.Operations;
    private static readonly PropertyRole[] Sr = PropertyRoleSets.StructureReaders;
    private static readonly PropertyRole[] Any = PropertyRoleSets.AnyMember;
    private static readonly PropertyRole[] Sched = [PropertyRole.PropertyManager, PropertyRole.BoardMember, PropertyRole.Staff];

    /// <summary>The authorisation table. A new property endpoint fails this test until it is listed here.</summary>
    private static readonly Dictionary<string, PropertyRole[]> Expected = new()
    {
        ["GET /structure"] = Sr,
        ["POST /blocks"] = M,
        ["POST /units"] = M,
        ["POST /units/{unitId:guid}/transfer"] = M,
        ["POST /units/bulk-import-csv"] = M,
        ["POST /units/import"] = M,
        ["GET /units/import-template"] = M,
        ["GET /units/export"] = Sr,
        ["PUT /units/{unitId:guid}"] = M,
        ["DELETE /units/{unitId:guid}"] = M,
        ["DELETE /occupancies/{occupancyId:guid}"] = M,
        ["PUT /occupancies/{occupancyId:guid}"] = M,
        ["POST /occupancies/{occupancyId:guid}/end"] = M,
        ["DELETE /blocks/{blockId:guid}"] = M,
        ["GET /finance/summary"] = O,
        ["POST /payments/manual"] = M,
        ["POST /ledger/{entryId:guid}/reverse"] = M,
        ["POST /expenses"] = M,
        ["GET /expenses"] = O,
        ["POST /expenses/{expenseId:guid}/attach-document"] = M,
        ["POST /bank-statements/import"] = M,
        ["POST /bank-statements/{importId:guid}/apply"] = M,
        ["GET /reports/ledger"] = O,
        ["GET /reports/ledger/xlsx"] = O,
        ["GET /reports/ledger/page"] = O,
        ["GET /reports/expenses/xlsx"] = O,
        ["GET /reports/unit-balances"] = O,
        ["GET /audit-logs"] = O,
        ["GET /me/resident-summary"] = Any,
        ["GET /announcements"] = Any,
        ["POST /announcements"] = M,
        ["GET /tickets"] = Any,
        ["POST /tickets"] = Any,
        ["PATCH /tickets/{ticketId:guid}/status"] = Op,
        ["GET /tickets/{ticketId:guid}/thread"] = Any,
        ["POST /tickets/{ticketId:guid}/comments"] = Any,
        ["POST /tickets/{ticketId:guid}/photos"] = Any,
        ["GET /tickets/{ticketId:guid}/photos/{photoId:guid}"] = Any,
        ["GET /card-settings"] = M,
        ["PUT /card-settings"] = M,
        ["POST /payments/card/start"] = Any,
        ["GET /payments/card/{intentId:guid}"] = Any,
        ["POST /reminders/run-due-check"] = M,
        ["GET /notification-settings"] = M,
        ["GET /reports/income-expense"] = O,
        ["GET /reports/board"] = O,
        ["GET /reports/board/pdf"] = O,
        ["GET /plan"] = O,
        ["GET /reports/trial-balance"] = O,
        ["GET /reports/budget-actual"] = O,
        ["GET /reports/expenses"] = O,
        ["GET /reports/reversals"] = O,
        ["GET /reports/{kind}/xlsx"] = O,
        ["GET /reports/audit/pdf"] = O,
        ["GET /budgets/{year:int}"] = O,
        ["PUT /budgets/{year:int}"] = M,
        ["PUT /notification-settings"] = M,
        ["GET /broadcasts"] = M,
        ["POST /broadcasts/preview"] = M,
        ["POST /broadcasts"] = M,
        ["POST /debt-reminders"] = M,
        ["POST /meters/distribute"] = M,
        ["POST /visitors/passes"] = Any,
        ["POST /visitors/check-in"] = Op,
        ["GET /visitors/passes"] = Any,
        ["POST /visitors/passes/{passId:guid}/check-in"] = Op,
        ["POST /visitors/passes/{passId:guid}/revoke"] = Any,
        ["GET /parcels"] = Any,
        ["GET /facilities"] = Any,
        ["GET /facilities/reservations"] = Any,
        ["POST /facilities/reservations/{reservationId:guid}/cancel"] = Any,
        ["POST /parcels"] = Op,
        ["POST /parcels/{parcelId:guid}/deliver"] = Op,
        ["POST /facilities"] = M,
        ["POST /facilities/reservations"] = Any,
        ["GET /maintenance/schedules"] = Sched,
        ["POST /maintenance/schedules"] = Op,
        ["POST /maintenance/schedules/{scheduleId:guid}/complete"] = Op,
        ["POST /expenses/{expenseId:guid}/attachments"] = M,
        ["GET /expenses/{expenseId:guid}/attachments"] = O,
        ["GET /attachments/{attachmentId:guid}"] = O,
        ["GET /reports/finance-summary/pdf"] = O,
        ["GET /ledger/{entryId:guid}/receipt/pdf"] = O,
        ["GET /members"] = M,
        ["POST /members/assign-role"] = M,
        ["DELETE /members/{membershipId:guid}"] = M,
        ["POST /invitations"] = M,
        ["GET /join-requests"] = M,
        ["POST /join-requests/{requestId:guid}/review"] = M,
        ["GET /finance/settings"] = O,
        ["PUT /finance/settings"] = M,
        ["GET /charge-types"] = Any,
        ["POST /charge-types"] = M,
        ["PUT /charge-types/{typeId:guid}"] = M,
        ["GET /coefficients"] = O,
        ["GET /exemptions"] = O,
        ["POST /exemptions"] = M,
        ["PUT /exemptions/{exemptionId:guid}"] = M,
        ["POST /exemptions/{exemptionId:guid}/end"] = M,
        ["POST /exemptions/{exemptionId:guid}/move"] = M,
        ["PUT /coefficients"] = M,
        ["POST /charges/preview"] = M,
        ["POST /charges"] = M,
        ["GET /charges"] = O,
        ["GET /charges/page"] = O,
        ["POST /charges/{chargeId:guid}/cancel"] = M,
        ["GET /charge-batches"] = O,
        ["GET /charge-batches/{batchId:guid}/charges"] = O,
        ["POST /charge-batches/{batchId:guid}/publish"] = M,
        ["POST /charge-batches/{batchId:guid}/cancel"] = M,
        ["GET /recurring-plans"] = O,
        ["POST /recurring-plans"] = M,
        ["PUT /recurring-plans/{planId:guid}"] = M,
        ["POST /recurring-plans/run"] = M,
        ["POST /payments"] = M,
        ["POST /payments/{entryId:guid}/reverse"] = M,
        ["POST /late-fees/run"] = M,
        ["GET /units/{unitId:guid}/account"] = O,
        ["GET /units/{unitId:guid}/residents"] = O,
        ["GET /units/{unitId:guid}/messages"] = O,
        ["POST /charges/amount-file"] = M,
        // 21.12.2026: the legislation page.
        ["GET /legislation"] = Any,
        ["GET /legislation/{documentId}"] = Any,
        ["GET /me/charges"] = Any,
        ["GET /me/payments"] = Any,
        ["GET /me/payments/{entryId:guid}/receipt/pdf"] = Any,
        ["GET /me/payments/{entryId:guid}/receipt-file"] = Any,
        ["POST /payments/{entryId:guid}/receipt-file"] = M,
        ["GET /payments/{entryId:guid}/receipt-file"] = O,
        ["PUT /expenses/{expenseId:guid}/share"] = M,
        ["DELETE /expenses/{expenseId:guid}/attachments/{attachmentId:guid}"] = M,
        ["GET /shared-invoices"] = Any,
        ["GET /shared-invoices/{expenseId:guid}/files/{fileId:guid}"] = Any,
        ["GET /period-locks"] = O,
        ["POST /period-locks"] = M,
        ["POST /period-locks/{period}/unlock"] = M,
        ["GET /accounts"] = O,
        ["POST /accounts"] = M,
        ["PUT /accounts/{accountId:guid}"] = M,
        ["GET /payment-info"] = Any,
        ["GET /units/{unitId:guid}/payment-info"] = M,
        ["POST /payment-notices"] = Any,
        ["POST /payment-notices/{noticeId:guid}/receipt"] = Any,
        ["GET /payment-notices"] = Any,
        ["GET /payment-notices/{noticeId:guid}/receipt"] = Any,
        ["POST /payment-notices/{noticeId:guid}/approve"] = M,
        ["POST /payment-notices/{noticeId:guid}/reject"] = M,
        ["POST /bank-statements/upload"] = M,
        ["POST /bank-statements/{importId:guid}/recheck"] = M,
        ["POST /expense-categories"] = M,
        ["PUT /expense-categories"] = M,
        ["DELETE /expense-categories"] = M,
        ["DELETE /charge-types/{typeId:guid}"] = M,
        ["PUT /expenses/{expenseId:guid}/category"] = M,
        ["GET /bank-statements/{importId:guid}/lines"] = O,
        ["GET /bank-statements/status"] = O,
        ["GET /bank-statements"] = O,
        ["GET /expense-categories"] = O,
        ["PUT /expenses/{expenseId:guid}/details"] = M,
        ["GET /balances"] = O,
        ["GET /balances/xlsx"] = O,
        ["GET /debtors"] = O,
        ["GET /debtors/{key:guid}/xlsx"] = O,
        ["GET /debtors/zip"] = O,
        ["GET /units/{unitId:guid}/payments"] = O,
        ["POST /units/{unitId:guid}/credit/apply"] = M,
        ["POST /units/{unitId:guid}/credit/refund"] = M,
        ["POST /payments/{entryId:guid}/reallocate"] = M,
        ["GET /payables"] = O,
        ["GET /payables/summary"] = O,
        ["GET /payables/{id:guid}"] = O,
        ["POST /payables"] = M,
        ["PUT /payables/{id:guid}"] = M,
        ["POST /payables/{id:guid}/cancel"] = M,
        ["POST /payables/{id:guid}/pay"] = M,
        ["POST /payables/{id:guid}/link-expense"] = M,
        ["GET /payables/{id:guid}/candidates"] = M,
        ["POST /payables/scan"] = M,
        ["POST /payables/{id:guid}/files"] = M,
        ["GET /payables/files/{fileId:guid}"] = O,
        ["GET /recurring-payables"] = O,
        ["POST /recurring-payables"] = M,
        ["PUT /recurring-payables/{id:guid}"] = M,
        // 19.12.2026: general assembly
        ["GET /general-meetings"] = O,
        ["GET /general-meetings/agenda-defaults"] = O,
        ["GET /general-meetings/{id:guid}"] = O,
        ["GET /general-meetings/{id:guid}/attendance"] = O,
        ["GET /general-meetings/{id:guid}/decisions"] = O,
        ["POST /general-meetings"] = M,
        ["PUT /general-meetings/{id:guid}"] = M,
        ["DELETE /general-meetings/{id:guid}"] = M,
        ["POST /general-meetings/{id:guid}/held"] = M,
        ["PUT /general-meetings/{id:guid}/attendance"] = M,
        ["PUT /general-meetings/{id:guid}/decisions/{itemId:guid}"] = M,
        ["GET /general-meetings/{id:guid}/pdf/{kind}"] = O,
        ["POST /general-meetings/{id:guid}/send"] = M,
        ["GET /general-meetings/{id:guid}/recipients"] = O,
        ["GET /general-meetings/{id:guid}/deliveries"] = O,
        ["GET /general-meetings/{id:guid}/delivery-rows"] = O,
        ["PUT /general-meetings/{id:guid}/deliveries"] = M,
        ["POST /general-meetings/{id:guid}/publish"] = M,
        ["GET /general-meetings/{id:guid}/resident"] = Any,
        ["GET /general-meetings/{id:guid}/resident/pdf/{kind}"] = Any,
    };

    [Fact]
    public void Every_property_endpoint_declares_exactly_the_roles_of_the_table()
    {
        _ = host.Factory.CreateClient();
        var found = new Dictionary<string, PropertyRole[]>();
        foreach (var endpoint in host.Factory.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>())
        {
            var raw = "/" + string.Join("/", (endpoint.RoutePattern.RawText ?? "").Split('/', StringSplitOptions.RemoveEmptyEntries));
            if (!raw.StartsWith(Base, StringComparison.Ordinal)) continue;
            var suffix = raw[Base.Length..];
            var methods = endpoint.Metadata.GetMetadata<HttpMethodMetadata>()?.HttpMethods ?? ["ANY"];
            var access = endpoint.Metadata.GetOrderedMetadata<PropertyAccessMetadata>();
            Assert.True(access.Count > 0, $"{string.Join(",", methods)} {suffix} has no property access filter.");
            // Nested groups intersect: the effective roles are those allowed by every filter.
            var roles = access.Select(a => a.AllowedRoles.AsEnumerable()).Aggregate((a, b) => a.Intersect(b)).OrderBy(r => r).ToArray();
            foreach (var method in methods) found[$"{method} {suffix}"] = roles;
        }

        Assert.Equal(Expected.Keys.Order(), found.Keys.Order());
        foreach (var (key, roles) in Expected)
            Assert.True(roles.OrderBy(r => r).SequenceEqual(found[key]), $"{key}: expected {string.Join(",", roles)}, found {string.Join(",", found[key])}");
    }

    [Fact]
    public async Task The_structure_is_open_to_oversight_and_staff_and_hidden_from_everyone_else()
    {
        var path = $"/api/site-management/v1/properties/{host.PropertyId}/structure";
        foreach (var user in new[] { host.Manager, host.Board, host.Auditor, host.Staff })
            Assert.Equal(HttpStatusCode.OK, (await host.Client(user).GetAsync(path)).StatusCode);
        foreach (var user in new[] { host.Owner, host.Tenant, host.Outsider, host.OtherManager })
            Assert.Equal(HttpStatusCode.NotFound, (await host.Client(user).GetAsync(path)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await host.Client(host.SystemAdmin, systemAdmin: true).GetAsync(path)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await host.Client(null).GetAsync(path)).StatusCode);
    }

    [Fact]
    public async Task Only_the_manager_writes_money_the_auditor_and_board_only_read()
    {
        var commit = $"/api/site-management/v1/properties/{host.PropertyId}/charges";
        var body = new { chargeTypeId = Guid.NewGuid(), method = 1, amountMinorUnits = 0, period = "2026-11", dueDate = "2026-11-10", description = "", publish = false };
        foreach (var user in new[] { host.Auditor, host.Board, host.Owner, host.Tenant, host.Staff, host.OtherManager })
            Assert.Equal(HttpStatusCode.NotFound, (await host.Client(user).PostAsJsonAsync(commit, body)).StatusCode);
        // The manager passes the filter and reaches validation.
        Assert.Equal(HttpStatusCode.BadRequest, (await host.Client(host.Manager).PostAsJsonAsync(commit, body)).StatusCode);

        var summary = $"/api/site-management/v1/properties/{host.PropertyId}/finance/summary";
        Assert.Equal(HttpStatusCode.OK, (await host.Client(host.Auditor).GetAsync(summary)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await host.Client(host.Tenant).GetAsync(summary)).StatusCode);
    }

    [Fact]
    public async Task A_unit_or_account_of_another_property_is_refused()
    {
        await using var db = host.NewDb();
        var foreignAccount = (await db.FinancialAccounts.FirstAsync(a => a.PropertyId == host.OtherPropertyId)).Id;
        var foreignUnit = (await db.Units.FirstAsync(u => u.PropertyId == host.OtherPropertyId)).Id;
        var path = $"/api/site-management/v1/properties/{host.PropertyId}/payments/manual";

        var wrongAccount = await host.Client(host.Manager).PostAsJsonAsync(path, new
        {
            unitId = host.UnitA1, financialAccountId = foreignAccount, paymentMethod = 1, amountMinorUnits = 1000, paymentDate = "2026-11-20", description = "x"
        });
        Assert.Equal(HttpStatusCode.BadRequest, wrongAccount.StatusCode);

        var wrongUnit = await host.Client(host.Manager).PostAsJsonAsync(path, new
        {
            unitId = foreignUnit, financialAccountId = host.AccountId, paymentMethod = 1, amountMinorUnits = 1000, paymentDate = "2026-11-20", description = "x"
        });
        Assert.Equal(HttpStatusCode.BadRequest, wrongUnit.StatusCode);
    }

    [Fact]
    public async Task A_resident_opens_requests_only_for_their_unit_and_sees_only_their_own()
    {
        var path = $"/api/site-management/v1/properties/{host.PropertyId}/tickets";
        var tenant = host.Client(host.Tenant);
        Assert.Equal(HttpStatusCode.Created, (await tenant.PostAsJsonAsync(path, new { unitId = host.UnitA1, category = "Tesisat", title = "Musluk", description = "Damlıyor" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await tenant.PostAsJsonAsync(path, new { unitId = host.UnitA2, category = "Tesisat", title = "Başka daire", description = "x" })).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await host.Client(host.Owner).PostAsJsonAsync(path, new { unitId = host.UnitA1, category = "Elektrik", title = "Lamba", description = "x" })).StatusCode);

        using var tenantList = JsonDocument.Parse(await tenant.GetStringAsync(path));
        Assert.All(tenantList.RootElement.EnumerateArray(), t => Assert.NotEqual("Lamba", t.GetProperty("title").GetString()));
        using var managerList = JsonDocument.Parse(await host.Client(host.Manager).GetStringAsync(path));
        Assert.Contains(managerList.RootElement.EnumerateArray(), t => t.GetProperty("title").GetString() == "Lamba");
    }

    [Fact]
    public async Task A_tenant_never_sees_a_previous_tenants_entries_the_owner_sees_the_unit()
    {
        await using (var db = host.NewDb())
        {
            var previousTenancy = new UnitOccupancy
            {
                Id = Guid.NewGuid(), PropertyId = host.PropertyId, UnitId = host.UnitA1, Role = OccupancyRole.Tenant, FullName = "Eski Kiracı",
                StartDate = new DateOnly(2025, 1, 1), EndDate = new DateOnly(2026, 9, 30), IsActive = false, CreatedAtUtc = DateTimeOffset.UtcNow
            };
            var currentTenancy = await db.UnitOccupancies.FirstAsync(o => o.IdentityUserId == host.Tenant);
            db.UnitOccupancies.Add(previousTenancy);
            db.LedgerEntries.AddRange(
                Entry(previousTenancy.Id, 90_000, "Eski dönem aidatı"),
                Entry(currentTenancy.Id, 150_000, "Kasım aidatı"));
            await db.SaveChangesAsync();
        }

        var path = $"/api/site-management/v1/properties/{host.PropertyId}/me/resident-summary";
        var tenantView = await host.Client(host.Tenant).GetStringAsync(path);
        Assert.DoesNotContain("Eski dönem aidatı", tenantView);
        Assert.Contains("Kasım aidatı", tenantView);

        var ownerView = await host.Client(host.Owner).GetStringAsync(path);
        Assert.Contains("Eski dönem aidatı", ownerView);
        Assert.Contains("Kasım aidatı", ownerView);
    }

    private LedgerEntry Entry(Guid occupancyId, long amount, string description) => new()
    {
        Id = Guid.NewGuid(), PropertyId = host.PropertyId, UnitId = host.UnitA1, UnitOccupancyId = occupancyId,
        EntryType = LedgerEntryType.AssessmentDebit, ChargeScope = ChargeScope.Operating, AmountMinorUnits = amount,
        EntryDate = new DateOnly(2026, 11, 1), DueDate = new DateOnly(2026, 11, 10), Description = description,
        CreatedByUserId = host.Manager, CreatedAtUtc = DateTimeOffset.UtcNow
    };

    [Fact]
    public async Task An_invitation_token_is_shown_once_and_accepted_only_by_the_invited_address()
    {
        var manager = host.Client(host.Manager);
        var created = await manager.PostAsJsonAsync($"/api/site-management/v1/properties/{host.PropertyId}/invitations",
            new { email = "denetci.yeni@example.invalid", role = (int)PropertyRole.Auditor, unitId = (Guid?)null, validDays = 7 });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var token = (await created.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("inviteToken").GetString()!;
        Assert.False(string.IsNullOrWhiteSpace(token));

        var members = await manager.GetStringAsync($"/api/site-management/v1/properties/{host.PropertyId}/members");
        Assert.DoesNotContain(token, members);

        var stranger = Guid.NewGuid();
        var wrong = await host.Client(stranger, email: "baska@example.invalid").PostAsync($"/api/site-management/v1/invitations/{token}/accept", null);
        Assert.Equal(HttpStatusCode.BadRequest, wrong.StatusCode);

        var invitee = Guid.NewGuid();
        var right = await host.Client(invitee, email: "denetci.yeni@example.invalid").PostAsync($"/api/site-management/v1/invitations/{token}/accept", null);
        Assert.Equal(HttpStatusCode.OK, right.StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await host.Client(invitee).GetAsync($"/api/site-management/v1/properties/{host.PropertyId}/finance/summary")).StatusCode);
    }

    [Fact]
    public async Task The_directory_never_reveals_a_join_code_and_codes_are_unique_and_random()
    {
        var client = host.Client(Guid.NewGuid());
        var byName = await client.GetFromJsonAsync<JsonElement>("/api/site-management/v1/properties/directory?q=Çınar");
        Assert.All(byName.EnumerateArray(), p => Assert.Equal("", p.GetProperty("joinCode").GetString()));
        var tooShort = await client.GetFromJsonAsync<JsonElement>("/api/site-management/v1/properties/directory?q=ab");
        Assert.Equal(0, tooShort.GetArrayLength());

        await using var db = host.NewDb();
        var codes = await db.Properties.Select(p => p.JoinCode).ToListAsync();
        Assert.Equal(codes.Count, codes.Distinct().Count());
        Assert.All(codes, code => Assert.Matches("^[A-Z]{1,4}-[A-HJ-NP-Z2-9]{6}$", code));
    }

    [Fact]
    public async Task Card_payment_is_closed_until_configured_and_forged_notifications_are_refused()
    {
        var start = await host.Client(host.Tenant).PostAsJsonAsync(
            $"/api/site-management/v1/properties/{host.PropertyId}/payments/card/start", new { unitId = host.UnitA1 });
        Assert.Equal(HttpStatusCode.BadRequest, start.StatusCode);
        Assert.Contains("Card.Disabled", await start.Content.ReadAsStringAsync());

        var anonymous = host.Client(null);
        var forged = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["merchant_oid"] = Guid.NewGuid().ToString("N"), ["status"] = "success", ["total_amount"] = "100", ["hash"] = "x"
        });
        // Provider notifications go to the shared payment service since 28.11.2026: Site Takip has no public payment address left.
        Assert.Equal(HttpStatusCode.NotFound, (await anonymous.PostAsync("/api/site-management/v1/webhooks/card/paytr", forged)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await anonymous.PostAsync($"/api/site-management/v1/webhooks/card/iyzico/{Guid.NewGuid()}",
            new FormUrlEncodedContent(new Dictionary<string, string> { ["token"] = "t" }))).StatusCode);
    }

    [Fact]
    public async Task Ledger_entries_cannot_be_edited_or_deleted_directly()
    {
        var manager = host.Client(host.Manager);
        var path = $"/api/site-management/v1/properties/{host.PropertyId}/ledger/{Guid.NewGuid()}";
        Assert.Contains((await manager.DeleteAsync(path)).StatusCode, new[] { HttpStatusCode.NotFound, HttpStatusCode.MethodNotAllowed });
        Assert.Contains((await manager.PutAsJsonAsync(path, new { })).StatusCode, new[] { HttpStatusCode.NotFound, HttpStatusCode.MethodNotAllowed });
    }
}
