using EduPlatform.Shared.Contracts.Events.Identity;
using EduPlatform.Shared.Kernel.Results;
using EduPlatform.Shared.Security.Interfaces;
using Identity.Application.Interfaces;
using Identity.Application.Registration;
using Identity.Domain.Entities;
using Identity.Domain.Enums;
using MassTransit;
using MediatR;

namespace Identity.Application.Commands.RegisterSiteManagement;

/// <summary>
/// Yalnızca Site Yönetimi (PlatformProduct.SiteManagement) kapsamına özel, diğer ürünlerden tamamen izole kayıt komutu.
/// Bu komutla kayıt olan kullanıcı yalnızca SiteManagement erişimi ve SiteMember rolü alır;
/// Coaching, SpeedReading veya CourseManagement ürünlerine giriş yapamaz.
/// </summary>
public sealed record RegisterSiteManagementCommand(
    string Email,
    string Password,
    string FirstName,
    string LastName,
    string? Phone = null,
    string? InviteToken = null,
    bool AcceptKvkk = false) : IRequest<Result<RegistrationOutcome>>;

public sealed class RegisterSiteManagementCommandHandler(
    IIdentityService identityService,
    IUserRepository userRepository,
    IRoleRepository roleRepository,
    IPasswordHasher passwordHasher,
    IUnitOfWork unitOfWork,
    IPublishEndpoint publishEndpoint,
    IConfigurationService configurationService,
    IAuthenticationLock authenticationLock,
    ISiteManagementInviteVerifier? inviteVerifier = null,
    ILoginAttemptLimiter? loginAttempts = null)
    : IRequestHandler<RegisterSiteManagementCommand, Result<RegistrationOutcome>>
{
    public const string SiteMemberRoleName = "SiteMember";
    private readonly ISiteManagementInviteVerifier _inviteVerifier = inviteVerifier ?? new NullSiteManagementInviteVerifier();
    private readonly ILoginAttemptLimiter _loginAttempts = loginAttempts ?? NoLoginAttemptLimiter.Instance;

    public async Task<Result<RegistrationOutcome>> Handle(RegisterSiteManagementCommand request, CancellationToken cancellationToken)
    {
        var email = request.Email?.Trim().ToLowerInvariant() ?? string.Empty;
        var firstName = request.FirstName?.Trim() ?? string.Empty;
        var lastName = request.LastName?.Trim() ?? string.Empty;

        if (string.IsNullOrWhiteSpace(email) || !email.Contains('@') || email.Length > 254)
            return Result.Failure<RegistrationOutcome>(new Error("Auth.InvalidEmail", "Geçerli bir e-posta adresi girin."));
        if (string.IsNullOrWhiteSpace(firstName) || string.IsNullOrWhiteSpace(lastName))
            return Result.Failure<RegistrationOutcome>(new Error("Auth.NameRequired", "Ad ve soyad alanları zorunludur."));
        if (string.IsNullOrWhiteSpace(request.Password) || request.Password.Length < 8 || request.Password.Length > 1024)
            return Result.Failure<RegistrationOutcome>(new Error("Auth.WeakPassword", "Şifre en az 8 karakter olmalıdır."));
        if (!request.AcceptKvkk)
            return Result.Failure<RegistrationOutcome>(new Error("Auth.KvkkRequired", "Devam etmek için KVKK Aydınlatma Metni onayı zorunludur."));

        var allowRegistration = await configurationService.GetConfigurationValueAsync("auth.allowregistration", cancellationToken);
        if (string.Equals(allowRegistration, "false", StringComparison.OrdinalIgnoreCase))
            return Result.Failure<RegistrationOutcome>(new Error("Identity.RegistrationDisabled", "Yeni kullanıcı kayıtları geçici olarak durdurulmuştur."));

        // Davet token'ı varsa server-to-server doğrula: e-posta eşleşiyorsa e-posta doğrulamasına gerek kalmaz.
        var verifiedByInvite = !string.IsNullOrWhiteSpace(request.InviteToken)
            && await _inviteVerifier.VerifyInviteForEmailAsync(request.InviteToken.Trim(), email, cancellationToken);

        var accessSource = verifiedByInvite
            ? UserProductAccessSource.Invitation
            : UserProductAccessSource.SelfRegistration;

        var siteMemberRole = await EnsureSiteMemberRoleAsync(cancellationToken);

        // 1. Yeni kullanıcı kaydı dene
        var registerResult = await identityService.RegisterUserAsync(
            email,
            request.Password,
            firstName,
            lastName,
            cancellationToken);

        if (registerResult.IsFailure)
        {
            if (registerResult.Error.Code == "Identity.UserExists")
            {
                return await JoinExistingAccountAsync(
                    email, request.Password, siteMemberRole, accessSource, verifiedByInvite, cancellationToken);
            }

            return Result.Failure<RegistrationOutcome>(registerResult.Error);
        }

        var userId = registerResult.Value;

        try
        {
            // Yalnızca SiteManagement ürün kapsamına SiteMember rolü ve erişimi ata
            var roleResult = await identityService.AssignRoleForProductAsync(
                userId,
                SiteMemberRoleName,
                PlatformProduct.SiteManagement,
                cancellationToken,
                accessSource);

            if (roleResult.IsFailure)
            {
                await identityService.DeleteUserAsync(userId, cancellationToken);
                return Result.Failure<RegistrationOutcome>(roleResult.Error);
            }

            var user = await userRepository.GetByIdAsync(userId, cancellationToken);
            if (user is null)
            {
                await identityService.DeleteUserAsync(userId, cancellationToken);
                return Result.Failure<RegistrationOutcome>(new Error("Registration.Failed", "Hesap kaydı tamamlanamadı."));
            }

            if (!string.IsNullOrWhiteSpace(request.Phone))
                user.SetPhoneNumber(request.Phone.Trim());

            if (verifiedByInvite)
            {
                // Geçerli davet token'ı e-posta sahipliğini kanıtladı -> anında doğrulanmış sayılır.
                user.ConfirmEmail();
                await unitOfWork.SaveChangesAsync(cancellationToken);
                return Result.Success(RegistrationOutcome.AlreadyVerified(userId));
            }

            // Normal kayıt -> e-posta doğrulama linki gönder
            user.GenerateEmailVerificationToken();
            await publishEndpoint.Publish(new UserRegisteredEvent(
                userId,
                email,
                firstName,
                lastName,
                user.EmailVerificationToken ?? string.Empty,
                SiteMemberRoleName)
            {
                Product = PlatformProduct.SiteManagement.ToRouteValue()
            }, cancellationToken);

            await unitOfWork.SaveChangesAsync(cancellationToken);
            return Result.Success(RegistrationOutcome.EmailSent(userId));
        }
        catch (Exception)
        {
            await identityService.DeleteUserAsync(userId, cancellationToken);
            return Result.Failure<RegistrationOutcome>(new Error("Registration.Failed", "Kayıt tamamlanamadı. Lütfen daha sonra yeniden deneyin."));
        }
    }

    private async Task<Result<RegistrationOutcome>> JoinExistingAccountAsync(
        string email,
        string password,
        Role siteMemberRole,
        UserProductAccessSource accessSource,
        bool verifiedByInvite,
        CancellationToken cancellationToken)
    {
        if (await _loginAttempts.GetLockoutAsync(email, cancellationToken) is { } remaining)
            return Result.Failure<RegistrationOutcome>(Commands.Login.LoginCommandHandler.TooManyAttempts(remaining));

        var user = await userRepository.GetByEmailAsync(email, cancellationToken);
        if (user is null || !passwordHasher.VerifyPasswordHash(password, user.PasswordHash, user.PasswordSalt))
        {
            await _loginAttempts.RecordFailureAsync(email, cancellationToken);
            return Result.Failure<RegistrationOutcome>(new Error(
                "Auth.ExistingAccountPasswordRequired",
                "Bu e-posta adresi başka bir platform hizmetimizde kayıtlı. Site Yönetimi'ne bağlamak için mevcut şifrenizi girin veya giriş yapın."));
        }

        await _loginAttempts.ResetAsync(email, cancellationToken);

        await using var lease = await authenticationLock.AcquireAsync(user.Id, cancellationToken);
        unitOfWork.ClearTracking();
        user = await userRepository.GetByEmailAsync(email, cancellationToken);
        if (user is null || !user.IsActive)
            return Result.Failure<RegistrationOutcome>(new Error("Auth.UserInactive", "Hesabınız aktif durumda değil."));

        if (user.HasProductAccess(PlatformProduct.SiteManagement))
        {
            return Result.Failure<RegistrationOutcome>(new Error(
                "Identity.UserExists",
                "Bu e-posta adresi Site Yönetimi'nde zaten kayıtlı. Lütfen giriş yapın."));
        }

        // Mevcut kullanıcıya sadece SiteManagement erişimi ve kapsamlı SiteMember rolü ekle (diğer ürünlere dokunmadan)
        if (!user.Roles.Any(r => r.Product == PlatformProduct.SiteManagement && r.RoleId == siteMemberRole.Id))
        {
            user.AddRole(new Identity.Domain.Entities.UserRole(user.Id, siteMemberRole.Id, PlatformProduct.SiteManagement));
        }

        if (user.GrantProductAccess(PlatformProduct.SiteManagement, accessSource, grantedByUserId: null, DateTimeOffset.UtcNow))
        {
            userRepository.TrackProductAccessIfNew(user, PlatformProduct.SiteManagement);
        }

        if (verifiedByInvite && !user.EmailConfirmed)
        {
            user.ConfirmEmail();
        }

        if (!user.EmailConfirmed)
        {
            user.GenerateEmailVerificationToken();
            await publishEndpoint.Publish(new UserRegisteredEvent(
                user.Id,
                user.Email,
                user.FirstName,
                user.LastName,
                user.EmailVerificationToken ?? string.Empty,
                SiteMemberRoleName)
            {
                Product = PlatformProduct.SiteManagement.ToRouteValue()
            }, cancellationToken);

            await unitOfWork.SaveChangesAsync(cancellationToken);
            return Result.Success(RegistrationOutcome.EmailSent(user.Id));
        }

        await unitOfWork.SaveChangesAsync(cancellationToken);
        return Result.Success(RegistrationOutcome.AlreadyVerified(user.Id));
    }

    private async Task<Role> EnsureSiteMemberRoleAsync(CancellationToken cancellationToken)
    {
        var role = await roleRepository.GetByNameAsync(SiteMemberRoleName, cancellationToken);
        if (role is not null && !role.IsDeleted)
            return role;

        if (role is not null && role.IsDeleted)
        {
            role.Restore();
            await unitOfWork.SaveChangesAsync(cancellationToken);
            return role;
        }

        var created = Role.Create(SiteMemberRoleName, "Site Yönetimi ürününe özel standart kullanıcı rolü", isSystemRole: true);
        await roleRepository.AddAsync(created, cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return created;
    }
}
