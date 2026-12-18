using CourseManagement.API;
using CourseManagement.Domain;
using Microsoft.AspNetCore.Http;

namespace CourseManagement.IntegrationTests;

// Veli planı Aşama 3 (18.12.2026): what the panel shows beside a guardian, and the addresses the switch closes.
public sealed class GuardianAccountSwitchTests
{
    private static readonly Guid WorkspaceId = Guid.Parse("4b1e1d0a-6f0e-4c55-9d43-3d6f3a2c9b10");
    private static readonly Guid OwnerId = Guid.Parse("a2c7f6d1-7b14-4c1e-8f53-0f5a9d6e2b31");
    private static readonly DateTimeOffset Now = new(2026, 12, 18, 9, 0, 0, TimeSpan.Zero);

    [Fact]
    public void The_panel_shows_linked_invited_expired_or_nothing()
    {
        var guardian = GuardianContact.Create(Guid.NewGuid(), WorkspaceId, "Ayşe Yılmaz", "veli@ornek.test", null, Now);
        var (pending, _) = GuardianInvitation.Create(Guid.NewGuid(), WorkspaceId, guardian.Id, "veli@ornek.test", OwnerId, Now);

        Assert.Equal("None", GuardianAccountEndpoints.AccountState(guardian, null, Now));
        Assert.Equal("Invited", GuardianAccountEndpoints.AccountState(guardian, pending, Now.AddDays(1)));
        Assert.Equal("Expired", GuardianAccountEndpoints.AccountState(guardian, pending, Now.AddDays(8)));
        guardian.Update("Ayşe Yılmaz", "baska@ornek.test", null);
        Assert.Equal("Expired", GuardianAccountEndpoints.AccountState(guardian, pending, Now.AddDays(1)));
        guardian.LinkAccount(Guid.NewGuid(), Now);
        Assert.Equal("Linked", GuardianAccountEndpoints.AccountState(guardian, null, Now));
    }

    [Theory]
    [InlineData("/api/course-management/v1/me/guardian/children")]
    [InlineData("/api/course-management/v1/me/guardian/children/a2c7f6d1-7b14-4c1e-8f53-0f5a9d6e2b31/lessons")]
    [InlineData("/api/course-management/v1/me/guardian/children/a2c7f6d1-7b14-4c1e-8f53-0f5a9d6e2b31/assignments")]
    [InlineData("/api/course-management/v1/me/guardian-invitations/abc/accept")]
    [InlineData("/api/course-management/public/guardian-invitations/abc")]
    [InlineData("/api/course-management/v1/workspaces/4b1e1d0a-6f0e-4c55-9d43-3d6f3a2c9b10/guardians/a2c7f6d1-7b14-4c1e-8f53-0f5a9d6e2b31/invitation")]
    [InlineData("/api/course-management/v1/workspaces/4b1e1d0a-6f0e-4c55-9d43-3d6f3a2c9b10/guardians/a2c7f6d1-7b14-4c1e-8f53-0f5a9d6e2b31/invitation/cancel")]
    [InlineData("/api/course-management/v1/workspaces/4b1e1d0a-6f0e-4c55-9d43-3d6f3a2c9b10/guardians/a2c7f6d1-7b14-4c1e-8f53-0f5a9d6e2b31/account")]
    public void The_switch_closes_every_guardian_account_address(string path)
    {
        Assert.True(new CourseManagementFeatures().IsDisabledPath(new PathString(path)));
        Assert.False(new CourseManagementFeatures { GuardianPortal = true }.IsDisabledPath(new PathString(path)));
    }

    [Theory]
    [InlineData("/api/course-management/v1/workspaces/4b1e1d0a-6f0e-4c55-9d43-3d6f3a2c9b10/guardians")]
    [InlineData("/api/course-management/v1/workspaces/4b1e1d0a-6f0e-4c55-9d43-3d6f3a2c9b10/guardians/a2c7f6d1-7b14-4c1e-8f53-0f5a9d6e2b31")]
    [InlineData("/api/course-management/v1/workspaces/4b1e1d0a-6f0e-4c55-9d43-3d6f3a2c9b10/students/a2c7f6d1-7b14-4c1e-8f53-0f5a9d6e2b31/guardians")]
    [InlineData("/api/course-management/v1/me/teacher-invitations/abc/accept")]
    public void Guardian_contacts_and_teacher_invitations_stay_open(string path) =>
        Assert.False(new CourseManagementFeatures().IsDisabledPath(new PathString(path)));

    [Fact]
    public void Guardian_announcements_need_both_switches()
    {
        const string path = "/api/course-management/v1/me/guardian/announcements";
        Assert.True(new CourseManagementFeatures { GuardianPortal = true }.IsDisabledPath(new PathString(path)));
        Assert.True(new CourseManagementFeatures { Announcements = true }.IsDisabledPath(new PathString(path)));
        Assert.False(new CourseManagementFeatures { GuardianPortal = true, Announcements = true }.IsDisabledPath(new PathString(path)));
    }

    [Fact]
    public void The_announcement_of_an_announcement_email_is_read_from_its_key()
    {
        var announcementId = Guid.NewGuid();
        Assert.Equal(announcementId, GuardianPanelEndpoints.AnnouncementIdOf(CourseAnnouncement.EmailKey(announcementId, Guid.NewGuid())));
        Assert.Null(GuardianPanelEndpoints.AnnouncementIdOf("absence:abc:def"));
        Assert.Null(GuardianPanelEndpoints.AnnouncementIdOf("announcement:not-a-guid:x"));
        Assert.Null(GuardianPanelEndpoints.AnnouncementIdOf("announcement:"));
    }

    // Veli planı Aşama 5: messaging needs its own switch and guardian accounts.
    [Theory]
    [InlineData("/api/course-management/v1/workspaces/4b1e1d0a-6f0e-4c55-9d43-3d6f3a2c9b10/conversations")]
    [InlineData("/api/course-management/v1/workspaces/4b1e1d0a-6f0e-4c55-9d43-3d6f3a2c9b10/conversations/a2c7f6d1-7b14-4c1e-8f53-0f5a9d6e2b31/review")]
    [InlineData("/api/course-management/v1/me/guardian/conversations")]
    [InlineData("/api/course-management/v1/me/guardian/children/a2c7f6d1-7b14-4c1e-8f53-0f5a9d6e2b31/message-targets")]
    public void Messaging_needs_both_switches(string path)
    {
        Assert.True(new CourseManagementFeatures { GuardianPortal = true }.IsDisabledPath(new PathString(path)));
        Assert.True(new CourseManagementFeatures { Messaging = true }.IsDisabledPath(new PathString(path)));
        Assert.False(new CourseManagementFeatures { Messaging = true, GuardianPortal = true }.IsDisabledPath(new PathString(path)));
    }

    [Fact]
    public void The_new_message_email_never_carries_the_message()
    {
        var options = new CourseEmailOptions { PublicBaseUrl = "https://maxkampus.test/" };
        var recipient = Guid.NewGuid();
        var toGuardian = CourseMessagingEndpoints.NewMessageEmail(options, "TEST Kurum", CourseMessageSide.Guardian, recipient);
        Assert.Equal("https://maxkampus.test/veli?sekme=mesajlar", toGuardian.LinkUrl);
        Assert.Equal(recipient, toGuardian.RecipientUserId);
        Assert.Equal(string.Empty, toGuardian.RecipientEmail);
        Assert.Contains("mesajın kendisi e-postada yer almaz", string.Join(" ", toGuardian.Paragraphs));
        Assert.Equal("https://maxkampus.test/panel", CourseMessagingEndpoints.NewMessageEmail(options, "TEST Kurum", CourseMessageSide.Staff, recipient).LinkUrl);
    }
}
