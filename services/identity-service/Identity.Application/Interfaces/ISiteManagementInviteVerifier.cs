namespace Identity.Application.Interfaces;

/// <summary>
/// Site Yönetimi davet token'ının belirli bir e-posta adresine ait geçerli, iptal edilmemiş ve süresi dolmamış
/// bir davet olduğunu server-to-server doğrular.
/// </summary>
public interface ISiteManagementInviteVerifier
{
    Task<bool> VerifyInviteForEmailAsync(string inviteToken, string email, CancellationToken cancellationToken);
}

public sealed class NullSiteManagementInviteVerifier : ISiteManagementInviteVerifier
{
    public Task<bool> VerifyInviteForEmailAsync(string inviteToken, string email, CancellationToken cancellationToken)
        => Task.FromResult(false);
}
