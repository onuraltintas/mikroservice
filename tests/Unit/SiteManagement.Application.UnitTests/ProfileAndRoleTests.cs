using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using SiteManagement.Application;
using SiteManagement.Domain;
using SiteManagement.Infrastructure;
using Xunit;

namespace SiteManagement.Application.UnitTests;

public sealed class ProfileAndRoleTests
{
    private static SiteManagementDbContext CreateDb()
    {
        var options = new DbContextOptionsBuilder<SiteManagementDbContext>()
            .UseInMemoryDatabase($"sm-prof-{Guid.NewGuid():N}")
            .Options;
        return new SiteManagementDbContext(options);
    }

    [Fact]
    public async Task FirstLoginProfileCompletion_AutoAcceptsPendingAuditorInvitation()
    {
        await using var db = CreateDb();
        var setupOps = new SiteManagementOperations(db, TimeProvider.System);
        var roleOps = new SiteManagementProfileAndRoleOperations(db, TimeProvider.System);

        var managerId = Guid.NewGuid();
        var auditorUserId = Guid.NewGuid();

        var setup = await setupOps.SetupPropertyAsync(new PropertySetupRequest(
            "Meşe Sitesi", PropertyType.Complex, null, null, null, 5m, "Banka", AccountType.Bank, null, null, 0,
            [new SetupBlockInput("A Blok", 1, 2, "A")]), managerId, CancellationToken.None);

        // Yönetici denetmen daveti oluşturur
        var inv = await roleOps.CreateInvitationAsync(setup.PropertyId,
            new CreatePropertyInvitationRequest("denetmen@mese.com", PropertyRole.Auditor, null, 14),
            managerId, isSystemAdmin: false, CancellationToken.None);
        inv.Succeeded.Should().BeTrue();

        // Denetmen ilk kez giriş yaptığında profil tamamlanmamış görünür ve 1 bekleyen daveti vardır
        var before = await roleOps.GetMyProfileAsync(auditorUserId, "denetmen@mese.com", CancellationToken.None);
        before.IsProfileCompleted.Should().BeFalse();
        before.PendingInvitationCount.Should().Be(1);

        // Denetmen profilini ve KVKK onayını tamamlar -> otomatik olarak Auditor rolüne bağlanır
        var after = await roleOps.CompleteMyProfileAsync(auditorUserId, "denetmen@mese.com",
            new CompleteUserProfileRequest("Ayşe Denetçi", "05321112233", "dark", AcceptKvkk: true), CancellationToken.None);
        after.IsProfileCompleted.Should().BeTrue();
        after.PendingInvitationCount.Should().Be(0);

        var hasAuditorRole = await db.PropertyMemberships.AnyAsync(
            x => x.PropertyId == setup.PropertyId && x.IdentityUserId == auditorUserId && x.Role == PropertyRole.Auditor && x.IsActive);
        hasAuditorRole.Should().BeTrue();
    }

    [Fact]
    public async Task PropertyManager_CanGrantAndRevokeAuditorRole_AndNonManagerIsBlocked()
    {
        await using var db = CreateDb();
        var setupOps = new SiteManagementOperations(db, TimeProvider.System);
        var roleOps = new SiteManagementProfileAndRoleOperations(db, TimeProvider.System);

        var managerId = Guid.NewGuid();
        var residentId = Guid.NewGuid();
        var otherUserId = Guid.NewGuid();

        var setup = await setupOps.SetupPropertyAsync(new PropertySetupRequest(
            "Defne Apt", PropertyType.Apartment, null, null, null, 5m, "Kasa", AccountType.Cash, null, null, 0,
            [new SetupBlockInput("Ana Bina", 1, 2, null)]), managerId, CancellationToken.None);

        // Sakin başkasını denetmen yapamaz
        var denied = await roleOps.AssignRoleAsync(setup.PropertyId,
            new AssignPropertyRoleRequest(otherUserId, PropertyRole.Auditor), residentId, isSystemAdmin: false, CancellationToken.None);
        denied.Succeeded.Should().BeFalse();

        // Site yöneticisi sakine Denetmen yetkisi verir
        var granted = await roleOps.AssignRoleAsync(setup.PropertyId,
            new AssignPropertyRoleRequest(residentId, PropertyRole.Auditor), managerId, isSystemAdmin: false, CancellationToken.None);
        granted.Succeeded.Should().BeTrue();
        granted.Member!.Role.Should().Be(PropertyRole.Auditor);

        // Yönetici yetkiyi geri alabilir
        var revoked = await roleOps.RevokeMembershipAsync(setup.PropertyId, granted.Member.MembershipId, managerId, isSystemAdmin: false, CancellationToken.None);
        revoked.Succeeded.Should().BeTrue();

        // Son aktif yönetici kendini silemez
        var managerMembership = await db.PropertyMemberships.FirstAsync(x => x.IdentityUserId == managerId && x.Role == PropertyRole.PropertyManager);
        var selfRevoke = await roleOps.RevokeMembershipAsync(setup.PropertyId, managerMembership.Id, managerId, isSystemAdmin: false, CancellationToken.None);
        selfRevoke.Succeeded.Should().BeFalse();
    }

    [Fact]
    public async Task SelfRegisteredResident_JoinRequestByJoinCode_ReachesManagerAndCreatesMembershipOnApproval()
    {
        await using var db = CreateDb();
        var setupOps = new SiteManagementOperations(db, TimeProvider.System);
        var roleOps = new SiteManagementProfileAndRoleOperations(db, TimeProvider.System);

        var managerId = Guid.NewGuid();
        var tenantId = Guid.NewGuid();

        var setup = await setupOps.SetupPropertyAsync(new PropertySetupRequest(
            "Palmiye Sitesi", PropertyType.Complex, "İstanbul", "Kadıköy", null, 5m, "Banka", AccountType.Bank, null, null, 0,
            [new SetupBlockInput("A Blok", 2, 2, null)]), managerId, CancellationToken.None);

        var prop = await db.Properties.FirstAsync(x => x.Id == setup.PropertyId);
        prop.JoinCode.Should().MatchRegex("^PALM-[A-HJ-NP-Z2-9]{6}$");

        // Sakin profilini ve KVKK onayını tamamlar
        await roleOps.CompleteMyProfileAsync(tenantId, "kiraci@palmiye.com",
            new CompleteUserProfileRequest("Mehmet Kiracı", "05334445566", "light", AcceptKvkk: true), CancellationToken.None);

        // Site koduyla katılım talebi gönderir -> yönetici onayına düşer
        var created = await roleOps.CreateJoinRequestAsync(tenantId, "kiraci@palmiye.com",
            new CreateJoinRequestDto(null, prop.JoinCode, PropertyRole.ResidentTenant, "A Blok", "1", "Yeni taşındım"), CancellationToken.None);
        created.Succeeded.Should().BeTrue();
        created.Request!.Status.Should().Be(JoinRequestStatus.Pending);

        // Onaylanmadan önce aktif üyeliği olmamalı
        var stateBefore = await roleOps.GetMyOnboardingStateAsync(tenantId, "kiraci@palmiye.com", CancellationToken.None);
        stateBefore.ActiveMemberships.Should().BeEmpty();
        stateBefore.PendingJoinRequests.Should().HaveCount(1);

        // Yönetici talebi görüntüler ve onaylar
        var list = await roleOps.GetPropertyJoinRequestsAsync(setup.PropertyId, managerId, isSystemAdmin: false, CancellationToken.None);
        list.Succeeded.Should().BeTrue();
        list.Requests.Should().HaveCount(1);

        var reviewed = await roleOps.ReviewJoinRequestAsync(setup.PropertyId, created.Request.Id,
            new ReviewJoinRequestDto(Approve: true), managerId, isSystemAdmin: false, CancellationToken.None);
        reviewed.Succeeded.Should().BeTrue();
        reviewed.Request!.Status.Should().Be(JoinRequestStatus.Approved);

        // Onay sonrası aktif kiracı üyeliği ve daire oturan kaydı oluşmalı
        var stateAfter = await roleOps.GetMyOnboardingStateAsync(tenantId, "kiraci@palmiye.com", CancellationToken.None);
        stateAfter.ActiveMemberships.Should().ContainSingle(m => m.PropertyId == setup.PropertyId && m.Role == PropertyRole.ResidentTenant);
    }

    [Fact]
    public async Task InvitePreviewAndVerifyEmail_ValidatesTokenAndMasksEmail()
    {
        await using var db = CreateDb();
        var setupOps = new SiteManagementOperations(db, TimeProvider.System);
        var roleOps = new SiteManagementProfileAndRoleOperations(db, TimeProvider.System);
        var managerId = Guid.NewGuid();

        var setup = await setupOps.SetupPropertyAsync(new PropertySetupRequest(
            "Lale Apt", PropertyType.Apartment, null, null, null, 5m, "Kasa", AccountType.Cash, null, null, 0,
            [new SetupBlockInput("Ana Bina", 1, 2, null)]), managerId, CancellationToken.None);

        var inv = await roleOps.CreateInvitationAsync(setup.PropertyId,
            new CreatePropertyInvitationRequest("malik@lale.com", PropertyRole.ResidentOwner, null, 14),
            managerId, isSystemAdmin: false, CancellationToken.None);

        var preview = await roleOps.GetPublicInvitationPreviewAsync(inv.Invitation!.InviteToken, CancellationToken.None);
        preview.IsValid.Should().BeTrue();
        preview.PropertyName.Should().Be("Lale Apt");
        preview.MaskedEmail.Should().Be("m***@lale.com");

        (await roleOps.VerifyInvitationEmailAsync(inv.Invitation.InviteToken, "malik@lale.com", CancellationToken.None)).Should().BeTrue();
        (await roleOps.VerifyInvitationEmailAsync(inv.Invitation.InviteToken, "baskasi@lale.com", CancellationToken.None)).Should().BeFalse();
    }
}
