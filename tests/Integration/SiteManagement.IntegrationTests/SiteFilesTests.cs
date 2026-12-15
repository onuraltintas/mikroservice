using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SiteManagement.Domain;
using SiteManagement.Infrastructure.Files;
using SiteManagement.Infrastructure.Payments;

namespace SiteManagement.IntegrationTests;

/// <summary>15.12.2026: receipts on payments, bills shown to residents, retention and the admin's deletion.</summary>
[Collection(SiteManagementCollection.Name)]
public sealed class SiteFilesTests(SiteManagementHost host)
{
    private static readonly byte[] Pdf = "%PDF-1.4 dekont"u8.ToArray();

    private static async Task<JsonElement> Json(HttpResponseMessage response)
    {
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, $"{(int)response.StatusCode}: {text}");
        return text.Length == 0 ? default : JsonDocument.Parse(text).RootElement.Clone();
    }

    private static MultipartFormDataContent File(byte[] bytes, string name)
    {
        var form = new MultipartFormDataContent();
        var file = new ByteArrayContent(bytes);
        file.Headers.ContentType = new MediaTypeHeaderValue("application/pdf");
        form.Add(file, "file", name);
        return form;
    }

    [Fact]
    public async Task Receipts_and_shared_bills_reach_the_right_people_and_old_receipts_are_removed()
    {
        var manager = Guid.NewGuid();
        var id = await host.SetupAsync(manager, $"Dosya {Guid.NewGuid():N}"[..14], units: 2);
        Guid tenant = Guid.NewGuid(), neighbour = Guid.NewGuid(), account;
        Guid[] units;
        await using (var db = host.NewDb())
        {
            units = await db.Units.Where(u => u.PropertyId == id).OrderBy(u => u.UnitNumber).Select(u => u.Id).ToArrayAsync();
            account = await db.FinancialAccounts.Where(a => a.PropertyId == id).Select(a => a.Id).FirstAsync();
            var now = DateTimeOffset.UtcNow;
            foreach (var (user, unit) in new[] { (tenant, units[0]), (neighbour, units[1]) })
            {
                db.PropertyMemberships.Add(new PropertyMembership { Id = Guid.NewGuid(), PropertyId = id, IdentityUserId = user, Role = PropertyRole.ResidentTenant, IsActive = true, CreatedAtUtc = now });
                db.UnitOccupancies.Add(new UnitOccupancy { Id = Guid.NewGuid(), PropertyId = id, UnitId = unit, IdentityUserId = user, Role = OccupancyRole.Tenant,
                    FullName = "Kiracı", StartDate = new DateOnly(2026, 1, 1), IsActive = true, CreatedAtUtc = now });
            }
            await db.SaveChangesAsync();
        }
        string Url(string path) => $"/api/site-management/v1/properties/{id}{path}";
        HttpClient boss = host.Client(manager), me = host.Client(tenant), other = host.Client(neighbour);

        // A receipt on a payment taken by transfer
        var paid = await Json(await boss.PostAsJsonAsync(Url("/payments"), new
        {
            unitId = units[0], financialAccountId = account, paymentMethod = 2, amountMinorUnits = 150_000, paymentDate = DateOnly.FromDateTime(DateTime.UtcNow).ToString("yyyy-MM-dd"), description = "Havale"
        }));
        var entry = paid.GetProperty("ledgerEntryId").GetGuid();
        using (var form = File(Pdf, "dekont.pdf")) Assert.Equal(HttpStatusCode.NoContent, (await boss.PostAsync(Url($"/payments/{entry}/receipt-file"), form)).StatusCode);
        Assert.True((await Json(await me.GetAsync(Url("/me/payments")))).EnumerateArray().Single().GetProperty("hasReceiptFile").GetBoolean());
        var mine = await me.GetAsync(Url($"/me/payments/{entry}/receipt-file"));
        Assert.Equal("application/pdf", mine.Content.Headers.ContentType!.MediaType);
        Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync(Url($"/me/payments/{entry}/receipt-file"))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await boss.GetAsync(Url($"/payments/{entry}/receipt-file"))).StatusCode);

        // A bill shown to residents only once the manager shares it
        var expense = await Json(await boss.PostAsJsonAsync(Url("/expenses"), new
        {
            financialAccountId = account, category = "Doğalgaz", title = "Kasım doğalgaz faturası", vendorName = "İGDAŞ", amountMinorUnits = 4_500_000,
            expenseDate = DateOnly.FromDateTime(DateTime.UtcNow).ToString("yyyy-MM-dd"), hasDocument = false, noDocumentReason = (string?)null
        }));
        var expenseId = expense.GetProperty("id").GetGuid();
        using (var form = File(Pdf, "fatura.pdf")) await Json(await boss.PostAsync(Url($"/expenses/{expenseId}/attachments"), form));
        Assert.Empty((await Json(await me.GetAsync(Url("/shared-invoices")))).EnumerateArray());
        Assert.Equal(HttpStatusCode.NoContent, (await boss.PutAsJsonAsync(Url($"/expenses/{expenseId}/share"), new { share = true })).StatusCode);
        var bill = Assert.Single((await Json(await me.GetAsync(Url("/shared-invoices")))).EnumerateArray());
        var fileId = bill.GetProperty("files")[0].GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.OK, (await me.GetAsync(Url($"/shared-invoices/{expenseId}/files/{fileId}"))).StatusCode);
        await boss.PutAsJsonAsync(Url($"/expenses/{expenseId}/share"), new { share = false });
        Assert.Equal(HttpStatusCode.NotFound, (await me.GetAsync(Url($"/shared-invoices/{expenseId}/files/{fileId}"))).StatusCode);

        // Retention: a receipt older than a year is removed; the expense document stays
        await using (var db = host.NewDb())
        {
            var file = await db.PaymentReceiptFiles.SingleAsync(f => f.LedgerEntryId == entry);
            file.UploadedAtUtc = DateTimeOffset.UtcNow.AddDays(-400);
            await db.SaveChangesAsync();
        }
        await using (var scope = host.Factory.Services.CreateAsyncScope())
        {
            var path = Path.Combine(scope.ServiceProvider.GetRequiredService<SiteFileStorageOptions>().RootPath,
                (await scope.ServiceProvider.GetRequiredService<SiteManagement.Infrastructure.SiteManagementDbContext>().PaymentReceiptFiles.SingleAsync(f => f.LedgerEntryId == entry)).StorageRelativePath);
            var removed = await scope.ServiceProvider.GetRequiredService<SiteFileOperations>().RunRetentionAsync(CancellationToken.None);
            Assert.True(removed.PaymentReceipts >= 1);
            Assert.False(System.IO.File.Exists(path));
        }
        Assert.Equal(HttpStatusCode.NotFound, (await boss.GetAsync(Url($"/payments/{entry}/receipt-file"))).StatusCode);

        // The system admin sees what the site stores and deletes with a reason
        var admin = host.Client(host.SystemAdmin, systemAdmin: true);
        var summary = await Json(await admin.GetAsync($"/api/site-management/v1/admin/properties/{id}/files"));
        Assert.Equal(1, summary.EnumerateArray().Single(k => k.GetProperty("kind").GetString() == SiteFileKinds.ExpenseDocument).GetProperty("count").GetInt32());
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsJsonAsync($"/api/site-management/v1/admin/properties/{id}/files/delete",
            new { kind = SiteFileKinds.ExpenseDocument, id = fileId, before = (DateTimeOffset?)null, reason = "" })).StatusCode);
        var deleted = await Json(await admin.PostAsJsonAsync($"/api/site-management/v1/admin/properties/{id}/files/delete",
            new { kind = SiteFileKinds.ExpenseDocument, id = fileId, before = (DateTimeOffset?)null, reason = "Yanlış dosya" }));
        Assert.Equal(1, deleted.GetProperty("deleted").GetInt32());
        Assert.Equal(HttpStatusCode.Forbidden, (await boss.GetAsync($"/api/site-management/v1/admin/properties/{id}/files")).StatusCode);
    }
}
