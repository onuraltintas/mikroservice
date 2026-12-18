using System.Security.Cryptography;
using System.Text;

namespace CourseManagement.Domain;

/// <summary>
/// An institution invites a guardian to open an account (veli planı Aşama 3, 18.12.2026). The e-mail goes to the
/// guardian's recorded address with a one-time code (only its hash is kept). The guardian signs in with that address
/// and accepts; their account is then linked to the guardian contact.
/// </summary>
public sealed class GuardianInvitation
{
    public static readonly TimeSpan Lifetime = TimeSpan.FromDays(7);

    private GuardianInvitation() { }
    public Guid Id { get; private set; }
    public Guid WorkspaceId { get; private set; }
    public Guid GuardianContactId { get; private set; }
    public string Email { get; private set; } = string.Empty;
    public string CodeHash { get; private set; } = string.Empty;
    public InvitationStatus Status { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset ExpiresAt { get; private set; }
    public Guid CreatedByUserId { get; private set; }
    public Guid? AcceptedUserId { get; private set; }
    public DateTimeOffset? AcceptedAt { get; private set; }

    /// <summary>A new invitation and its code (shown once, in the e-mail link).</summary>
    public static (GuardianInvitation Invitation, string Code) Create(Guid id, Guid workspaceId, Guid guardianContactId,
        string email, Guid createdBy, DateTimeOffset now)
    {
        if (id == Guid.Empty || workspaceId == Guid.Empty || guardianContactId == Guid.Empty || createdBy == Guid.Empty
            || string.IsNullOrWhiteSpace(email))
            throw new ArgumentException("Invitation identifiers and e-mail are required.");
        var invitation = new GuardianInvitation
        {
            Id = id, WorkspaceId = workspaceId, GuardianContactId = guardianContactId,
            Email = email.Trim().ToLowerInvariant(), CreatedByUserId = createdBy
        };
        return (invitation, invitation.Renew(email, now));
    }

    /// <summary>Sends the invitation again (to the address recorded now): a new code, the old link stops working.</summary>
    public string Renew(string email, DateTimeOffset now)
    {
        if (Status is InvitationStatus.Accepted) throw new InvalidOperationException("An accepted invitation is not renewed.");
        if (string.IsNullOrWhiteSpace(email)) throw new ArgumentException("An e-mail is required.", nameof(email));
        var code = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(32));
        Email = email.Trim().ToLowerInvariant();
        CodeHash = HashCode(code);
        Status = InvitationStatus.Pending;
        CreatedAt = now;
        ExpiresAt = now + Lifetime;
        return code;
    }

    public bool IsOpen(DateTimeOffset now) => Status == InvitationStatus.Pending && now < ExpiresAt;

    public void Accept(Guid userId, DateTimeOffset now)
    {
        if (!IsOpen(now) || userId == Guid.Empty) throw new InvalidOperationException("Invitation is not available.");
        Status = InvitationStatus.Accepted;
        AcceptedUserId = userId;
        AcceptedAt = now;
    }

    public void Cancel()
    {
        if (Status != InvitationStatus.Pending) throw new InvalidOperationException("Only pending invitations can be cancelled.");
        Status = InvitationStatus.Cancelled;
    }

    public static string HashCode(string code) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(code.Trim().ToLowerInvariant())));

    public static bool IsWellFormedCode(string? code) => code is { Length: 64 } && code.All(Uri.IsHexDigit);
}
