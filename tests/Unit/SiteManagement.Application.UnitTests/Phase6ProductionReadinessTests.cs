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
    public async Task QuestPdfReportService_GeneratesValidAuditReportAndPaymentReceiptPdfs()
    {
        await using var db = CreateDb();
        var ops1 = new SiteManagementOperations(db, TimeProvider.System);
        var fin = new SiteManagementFinanceOperations(db, TimeProvider.System);
        var p3 = new SiteManagementPhase3Operations(db, TimeProvider.System);
        var pdf = new QuestPdfReportService(db, fin, p3, TimeProvider.System);

        var managerId = Guid.NewGuid();
        var setup = await ops1.SetupPropertyAsync(new PropertySetupRequest(
            "Çınar Park Sitesi", PropertyType.Complex, "İstanbul", "Kadıköy", null, 5m, "Banka", AccountType.Bank, "Garanti", "TR00", 500_000,
            [new SetupBlockInput("A Blok", 1, 2, "A")]), managerId, CancellationToken.None);

        var accountId = (await db.FinancialAccounts.FirstAsync()).Id;
        var unitId = setup.Blocks[0].Units[0].Id;

        await fin.CommitAssessmentAsync(setup.PropertyId, new AssessmentPreviewRequest(
            ChargeScope.Operating, AssessmentDistributionMethod.FixedPerUnit, 145_000,
            new DateOnly(2026, 11, 1), new DateOnly(2026, 11, 30), "Kasım Aidatı", null), managerId, CancellationToken.None);

        var payId = await fin.RecordManualPaymentAsync(setup.PropertyId, new RecordManualPaymentRequest(
            unitId, accountId, PaymentMethod.ManualBankTransfer, 145_000, new DateOnly(2026, 11, 10), "Kasım Aidatı Ödemesi"), managerId, CancellationToken.None);

        var reportPdf = await pdf.GenerateFinanceAuditReportPdfAsync(setup.PropertyId, CancellationToken.None);
        var receiptPdf = await pdf.GeneratePaymentReceiptPdfAsync(setup.PropertyId, payId, CancellationToken.None);

        reportPdf.Should().NotBeNull();
        reportPdf!.Length.Should().BeGreaterThan(500);
        Encoding.ASCII.GetString(reportPdf, 0, 5).Should().Be("%PDF-");

        receiptPdf.Should().NotBeNull();
        receiptPdf!.Length.Should().BeGreaterThan(500);
        Encoding.ASCII.GetString(receiptPdf, 0, 5).Should().Be("%PDF-");
    }

    [Fact]
    public async Task KvkkAccountErasure_AnonymizesPersonalDataWhilePreservingFinancialLedger()
    {
        await using var db = CreateDb();
        var ops1 = new SiteManagementOperations(db, TimeProvider.System);
        var fin = new SiteManagementFinanceOperations(db, TimeProvider.System);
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
        await fin.RecordManualPaymentAsync(setup.PropertyId, new RecordManualPaymentRequest(
            unitId, accountId, PaymentMethod.ManualCash, 100_000, new DateOnly(2026, 11, 1), "Aidat"), userId, CancellationToken.None);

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

    [Fact]
    public async Task DirectEditAndDelete_AllowsManagerWithin48h_BlocksAfter48h_AlwaysAllowsSystemAdminWithAuditJson()
    {
        await using var db = CreateDb();
        var ops1 = new SiteManagementOperations(db, TimeProvider.System);
        var fin = new SiteManagementFinanceOperations(db, TimeProvider.System);
        var mut = new SiteManagementDirectMutationOperations(db, TimeProvider.System);

        var managerId = Guid.NewGuid();
        var adminId = Guid.NewGuid();
        var setup = await ops1.SetupPropertyAsync(new PropertySetupRequest(
            "Kaya Apt", PropertyType.Apartment, null, null, null, 5m, "Kasa", AccountType.Cash, null, null, 0,
            [new SetupBlockInput("Ana Bina", 1, 1, null)]), managerId, CancellationToken.None);

        var accountId = (await db.FinancialAccounts.FirstAsync()).Id;
        var unitId = setup.Blocks[0].Units[0].Id;

        var payId = await fin.RecordManualPaymentAsync(setup.PropertyId, new RecordManualPaymentRequest(
            unitId, accountId, PaymentMethod.ManualCash, 150_000, new DateOnly(2026, 11, 10), "Yanlış tutar"), managerId, CancellationToken.None);

        // 48 saat içinde Bina Yöneticisi doğrudan düzenleyebilir
        var editOk = await mut.UpdateLedgerEntryAsync(setup.PropertyId, payId, new EditLedgerEntryRequest(
            145_000, new DateOnly(2026, 11, 10), null, "Düzeltilmiş Kasım Aidatı", "Sıfır fazla girildi"), managerId, isSystemAdmin: false, CancellationToken.None);
        editOk.Succeeded.Should().BeTrue();

        var editAudit = await db.AuditLogEntries.FirstAsync(a => a.Action == "ManagerLedgerEntryEdited");
        editAudit.DetailsJson.Should().Contain("150000").And.Contain("145000").And.Contain("Sıfır fazla girildi");

        // Kayıt 72 saat öncesine çekilince Bina Yöneticisi silemez ama SystemAdmin silebilir
        var entry = await db.LedgerEntries.FirstAsync(x => x.Id == payId);
        entry.CreatedAtUtc = DateTimeOffset.UtcNow.AddHours(-72);
        await db.SaveChangesAsync();

        var managerDeleteBlocked = await mut.DeleteLedgerEntryAsync(setup.PropertyId, payId, "Geç silme", managerId, isSystemAdmin: false, CancellationToken.None);
        managerDeleteBlocked.Succeeded.Should().BeFalse();

        var adminDeleteOk = await mut.DeleteLedgerEntryAsync(setup.PropertyId, payId, "Kurulum test verisi temizliği", adminId, isSystemAdmin: true, CancellationToken.None);
        adminDeleteOk.Succeeded.Should().BeTrue();
        (await db.LedgerEntries.AnyAsync(x => x.Id == payId)).Should().BeFalse();
        (await db.AuditLogEntries.AnyAsync(a => a.Action == "AdminLedgerEntryDeleted" && a.DetailsJson!.Contains("Kurulum test verisi"))).Should().BeTrue();
    }
}
