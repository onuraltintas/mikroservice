using System.Text;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using SiteManagement.Application;
using SiteManagement.Domain;
using SiteManagement.Infrastructure;
using Xunit;

namespace SiteManagement.Application.UnitTests;

public sealed class Phase6ProductionReadinessTests
{
    private static SiteManagementDbContext CreateDb()
    {
        var options = new DbContextOptionsBuilder<SiteManagementDbContext>()
            .UseInMemoryDatabase($"sm-p6-{Guid.NewGuid():N}")
            .Options;
        return new SiteManagementDbContext(options);
    }

    [Fact]
    public async Task AttachmentUpload_RejectsExecutableFakePdf_AndAcceptsValidPdfAndDownloadsIt()
    {
        await using var db = CreateDb();
        var ops1 = new SiteManagementOperations(db, TimeProvider.System);
        var fin = new SiteManagementFinanceOperations(db, TimeProvider.System);
        var tempRoot = Path.Combine(Path.GetTempPath(), $"sm-test-{Guid.NewGuid():N}");
        var attService = new LocalSiteAttachmentService(db, new DevelopmentSiteAttachmentScanner(), TimeProvider.System, tempRoot);

        try
        {
            var managerId = Guid.NewGuid();
            var setup = await ops1.SetupPropertyAsync(new PropertySetupRequest(
                "Güven Apt", PropertyType.Apartment, null, null, null, 5m, "Kasa", AccountType.Cash, null, null, 0,
                [new SetupBlockInput("Ana Bina", 1, 1, null)]), managerId, CancellationToken.None);

            var accountId = (await db.FinancialAccounts.FirstAsync()).Id;
            var expense = await fin.RecordExpenseAsync(setup.PropertyId, new RecordExpenseRequest(
                accountId, "Elektrik", "Ortak Fatura", "BEDAŞ", 45_000, new DateOnly(2026, 11, 20), false, "Sonradan eklenecek"), managerId, CancellationToken.None);

            // Sahte PDF (EXE header MZ) -> reddedilmeli
            var fakeBytes = Encoding.ASCII.GetBytes("MZ-FAKE-EXECUTABLE");
            var rejected = await attService.UploadExpenseAttachmentAsync(setup.PropertyId, expense.Id, "fatura.pdf", fakeBytes, managerId, CancellationToken.None);
            rejected.Succeeded.Should().BeFalse();

            // Gerçek PDF magic bytes (%PDF-1.4) -> kabul edilmeli ve HasDocument = true olmalı
            var validPdf = Encoding.ASCII.GetBytes("%PDF-1.4\n%ValidTest\n");
            var uploaded = await attService.UploadExpenseAttachmentAsync(setup.PropertyId, expense.Id, "bedas-fatura.pdf", validPdf, managerId, CancellationToken.None);
            uploaded.Succeeded.Should().BeTrue();
            uploaded.AttachmentId.Should().NotBeNull();

            var (found, downloaded, contentType, _) = await attService.DownloadExpenseAttachmentAsync(setup.PropertyId, uploaded.AttachmentId!.Value, CancellationToken.None);
            found.Should().BeTrue();
            contentType.Should().Be("application/pdf");
            downloaded.Should().Equal(validPdf);

            var updatedExpense = await db.ExpenseRecords.FirstAsync(x => x.Id == expense.Id);
            updatedExpense.HasDocument.Should().BeTrue();
        }
        finally
        {
            if (Directory.Exists(tempRoot)) Directory.Delete(tempRoot, recursive: true);
        }
    }

    [Fact]
    public async Task Receipt_and_audit_report_pdfs_are_valid()
    {
        await using var db = CreateDb();
        var ops1 = new SiteManagementOperations(db, TimeProvider.System);
        var pdf = new QuestPdfReportService(db, TimeProvider.System);

        var managerId = Guid.NewGuid();
        var setup = await ops1.SetupPropertyAsync(new PropertySetupRequest(
            "Çınar Park Sitesi", PropertyType.Complex, "İstanbul", "Kadıköy", null, 5m, "Banka", AccountType.Bank, "Garanti", "TR00", 500_000,
            [new SetupBlockInput("A Blok", 1, 2, "A")]), managerId, CancellationToken.None);
        var accountId = (await db.FinancialAccounts.FirstAsync()).Id;
        var unitId = setup.Blocks[0].Units[0].Id;
        var payId = SeedPayment(db, setup.PropertyId, unitId, accountId, 145_000, managerId);
        await db.SaveChangesAsync();

        var receiptPdf = await pdf.GeneratePaymentReceiptPdfAsync(setup.PropertyId, payId, CancellationToken.None);
        receiptPdf.Should().NotBeNull();
        receiptPdf!.Length.Should().BeGreaterThan(500);
        Encoding.ASCII.GetString(receiptPdf, 0, 5).Should().Be("%PDF-");

        var empty = new SiteManagement.Infrastructure.Reports.IncomeExpenseReportDto(new DateOnly(2026, 1, 1), new DateOnly(2026, 11, 30),
            [new("AIDAT", "Aidat", 145_000, 1)], 145_000, [new("ManualBankTransfer", "Havale/EFT", 145_000, 1)], 145_000, [], 0, 145_000,
            [new(accountId, "Banka", "TR00", 500_000, 145_000, 0, 645_000)]);
        var report = SiteManagement.Infrastructure.Reports.AuditReportPdf.Build(new SiteManagement.Infrastructure.Reports.AuditPack(
            "Çınar Park Sitesi", "Kadıköy, İstanbul", new DateOnly(2026, 1, 1), new DateOnly(2026, 11, 30), DateTimeOffset.UtcNow, empty,
            new SiteManagement.Infrastructure.Reports.TrialBalanceDto(new DateOnly(2026, 1, 1), new DateOnly(2026, 11, 30), [], 0, 0, 0, 0),
            null, [], [], [], ["2026-10"]));
        Encoding.ASCII.GetString(report, 0, 5).Should().Be("%PDF-");
    }

    private static Guid SeedPayment(SiteManagementDbContext db, Guid propertyId, Guid unitId, Guid accountId, long amount, Guid actor)
    {
        var id = Guid.NewGuid();
        db.LedgerEntries.Add(new LedgerEntry
        {
            Id = id, PropertyId = propertyId, UnitId = unitId, FinancialAccountId = accountId, EntryType = LedgerEntryType.PaymentCredit,
            PaymentMethod = PaymentMethod.ManualBankTransfer, AmountMinorUnits = amount, EntryDate = new DateOnly(2026, 11, 10),
            Description = "Kasım Aidatı Ödemesi", ReceiptNumber = "2026-000001", CreatedByUserId = actor, CreatedAtUtc = DateTimeOffset.UtcNow
        });
        return id;
    }

    [Fact]
    public async Task KvkkAccountErasure_AnonymizesPersonalDataWhilePreservingFinancialLedger()
    {
        await using var db = CreateDb();
        var ops1 = new SiteManagementOperations(db, TimeProvider.System);
        var roleOps = new SiteManagementProfileAndRoleOperations(db, TimeProvider.System);
        var erasure = new SiteManagementAccountErasureService(db, TimeProvider.System);

        var userId = Guid.NewGuid();
        await roleOps.CompleteMyProfileAsync(userId, "gizli@ornek.com",
            new CompleteUserProfileRequest("Mehmet Gizli", "05329990011", "light", AcceptKvkk: true), CancellationToken.None);

        var setup = await ops1.SetupPropertyAsync(new PropertySetupRequest(
            "Poyraz Apt", PropertyType.Apartment, null, null, null, 5m, "Kasa", AccountType.Cash, null, null, 0,
            [new SetupBlockInput("Ana Bina", 1, 1, null)]), userId, CancellationToken.None);

        var accountId = (await db.FinancialAccounts.FirstAsync()).Id;
        var unitId = setup.Blocks[0].Units[0].Id;
        SeedPayment(db, setup.PropertyId, unitId, accountId, 100_000, userId);
        await db.SaveChangesAsync();

        var result = await erasure.AnonymizeUserAsync(userId, CancellationToken.None);

        result.ProfileAnonymized.Should().BeTrue();
        result.DeactivatedMemberships.Should().Be(1);
        result.PreservedLedgerEntries.Should().Be(1);

        var profile = await db.UserProfiles.FirstAsync(x => x.IdentityUserId == userId);
        profile.FullName.Should().Be("Anonim Kullanıcı");
        profile.Email.Should().BeNull();
        profile.PhoneNumber.Should().BeNull();

        // Finansal defter silinmedi, tutar bütünlüğü korundu
        (await db.LedgerEntries.CountAsync(x => x.PropertyId == setup.PropertyId)).Should().Be(1);
    }
}
