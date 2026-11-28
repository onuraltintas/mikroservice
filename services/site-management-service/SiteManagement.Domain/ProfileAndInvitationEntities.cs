namespace SiteManagement.Domain;

/// <summary>
/// site-management ürününe ait yerel kullanıcı profili.
/// Kimlik doğrulama identity-service'e aittir; profil bilgileri ilk girişte burada tamamlanır.
/// </summary>
public sealed class SiteUserProfile
{
    public Guid Id { get; set; }
    public Guid IdentityUserId { get; set; }
    public string FullName { get; set; } = string.Empty;
    public string? Email { get; set; }
    public string? PhoneNumber { get; set; }
    public string PreferredTheme { get; set; } = "light";
    public DateTimeOffset? KvkkAcceptedAtUtc { get; set; }
    public DateTimeOffset? ProfileCompletedAtUtc { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; }
    public DateTimeOffset UpdatedAtUtc { get; set; }
}

/// <summary>
/// Site yöneticisinin Denetmen, Yönetim Kurulu veya Oturan/Malik için oluşturduğu davet kaydı.
/// </summary>
public sealed class PropertyInvitation
{
    public Guid Id { get; set; }
    public Guid PropertyId { get; set; }
    public string Email { get; set; } = string.Empty;
    public PropertyRole Role { get; set; }
    public Guid? UnitId { get; set; }
    public string InviteToken { get; set; } = string.Empty;
    public Guid InvitedByUserId { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; }
    public DateTimeOffset ExpiresAtUtc { get; set; }
    public Guid? AcceptedByUserId { get; set; }
    public DateTimeOffset? AcceptedAtUtc { get; set; }
    public bool IsRevoked { get; set; }
}

public enum JoinRequestStatus
{
    Pending = 1,
    Approved = 2,
    Rejected = 3,
    Cancelled = 4
}

/// <summary>
/// Kendi kendine kayıt olan sakinin (Kiracı / Mülk Sahibi) mevcut bir siteye/binaya katılmak için
/// gönderdiği ve doğrudan Site Yöneticisinin onayına düşen katılım talebi.
/// </summary>
public sealed class PropertyJoinRequest
{
    public Guid Id { get; set; }
    public Guid PropertyId { get; set; }
    public Guid RequesterIdentityUserId { get; set; }
    public string FullName { get; set; } = string.Empty;
    public string? Email { get; set; }
    public string? PhoneNumber { get; set; }
    public PropertyRole RequestedRole { get; set; } = PropertyRole.ResidentTenant;
    public string? BlockName { get; set; }
    public string UnitNumber { get; set; } = string.Empty;
    public Guid? UnitId { get; set; }
    public string? Note { get; set; }
    public JoinRequestStatus Status { get; set; } = JoinRequestStatus.Pending;
    public Guid? ReviewedByUserId { get; set; }
    public DateTimeOffset? ReviewedAtUtc { get; set; }
    public string? RejectionReason { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; }
}
