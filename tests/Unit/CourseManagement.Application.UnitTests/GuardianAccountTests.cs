using CourseManagement.Domain;

namespace CourseManagement.Application.UnitTests;

// Veli planı Aşama 3 (18.12.2026): the institution invites a guardian; the guardian's account is linked to the contact.
public sealed class GuardianAccountTests
{
    private static readonly Guid WorkspaceId = Guid.Parse("4b1e1d0a-6f0e-4c55-9d43-3d6f3a2c9b10");
    private static readonly Guid OwnerId = Guid.Parse("a2c7f6d1-7b14-4c1e-8f53-0f5a9d6e2b31");
    private static readonly DateTimeOffset Now = new(2026, 12, 18, 9, 0, 0, TimeSpan.Zero);

    [Fact]
    public void An_invitation_keeps_only_the_code_hash_and_lasts_seven_days()
    {
        var (invitation, code) = GuardianInvitation.Create(Guid.NewGuid(), WorkspaceId, Guid.NewGuid(), " Veli@Ornek.TEST ", OwnerId, Now);

        Assert.True(GuardianInvitation.IsWellFormedCode(code));
        Assert.Equal(GuardianInvitation.HashCode(code), invitation.CodeHash);
        Assert.NotEqual(code, invitation.CodeHash);
        Assert.Equal("veli@ornek.test", invitation.Email);
        Assert.Equal(Now.AddDays(7), invitation.ExpiresAt);
        Assert.True(invitation.IsOpen(Now.AddDays(7).AddSeconds(-1)));
        Assert.False(invitation.IsOpen(Now.AddDays(7)));
    }

    [Fact]
    public void Renewing_sends_a_new_code_to_the_address_recorded_now()
    {
        var (invitation, first) = GuardianInvitation.Create(Guid.NewGuid(), WorkspaceId, Guid.NewGuid(), "eski@ornek.test", OwnerId, Now);

        var second = invitation.Renew("yeni@ornek.test", Now.AddDays(6));

        Assert.NotEqual(first, second);
        Assert.Equal(GuardianInvitation.HashCode(second), invitation.CodeHash);
        Assert.Equal("yeni@ornek.test", invitation.Email);
        Assert.Equal(Now.AddDays(13), invitation.ExpiresAt);
    }

    [Fact]
    public void An_accepted_invitation_is_closed_and_cannot_be_renewed_or_cancelled()
    {
        var (invitation, _) = GuardianInvitation.Create(Guid.NewGuid(), WorkspaceId, Guid.NewGuid(), "veli@ornek.test", OwnerId, Now);
        var guardianUser = Guid.NewGuid();

        invitation.Accept(guardianUser, Now.AddHours(1));

        Assert.Equal(InvitationStatus.Accepted, invitation.Status);
        Assert.Equal(guardianUser, invitation.AcceptedUserId);
        Assert.Throws<InvalidOperationException>(() => invitation.Accept(guardianUser, Now.AddHours(2)));
        Assert.Throws<InvalidOperationException>(() => invitation.Renew("veli@ornek.test", Now.AddHours(2)));
        Assert.Throws<InvalidOperationException>(invitation.Cancel);
    }

    [Fact]
    public void An_expired_or_cancelled_invitation_cannot_be_accepted()
    {
        var (expired, _) = GuardianInvitation.Create(Guid.NewGuid(), WorkspaceId, Guid.NewGuid(), "veli@ornek.test", OwnerId, Now);
        Assert.Throws<InvalidOperationException>(() => expired.Accept(Guid.NewGuid(), Now.AddDays(8)));

        var (cancelled, _) = GuardianInvitation.Create(Guid.NewGuid(), WorkspaceId, Guid.NewGuid(), "veli@ornek.test", OwnerId, Now);
        cancelled.Cancel();
        Assert.Throws<InvalidOperationException>(() => cancelled.Accept(Guid.NewGuid(), Now.AddHours(1)));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("abc")]
    [InlineData("zz00000000000000000000000000000000000000000000000000000000000000")]
    public void Malformed_codes_are_refused_before_any_lookup(string? code) =>
        Assert.False(GuardianInvitation.IsWellFormedCode(code));

    [Fact]
    public void A_contact_carries_one_account_and_unlinking_ends_it()
    {
        var guardian = GuardianContact.Create(Guid.NewGuid(), WorkspaceId, "Ayşe Yılmaz", "veli@ornek.test", null, Now);
        var account = Guid.NewGuid();

        guardian.LinkAccount(account, Now);
        guardian.LinkAccount(account, Now.AddHours(1));

        Assert.Equal(account, guardian.UserId);
        Assert.Equal(Now, guardian.AccountLinkedAt);
        Assert.Throws<InvalidOperationException>(() => guardian.LinkAccount(Guid.NewGuid(), Now));
        Assert.True(guardian.UnlinkAccount());
        Assert.Null(guardian.UserId);
        Assert.Null(guardian.AccountLinkedAt);
        Assert.False(guardian.UnlinkAccount());
    }
}
