using EduPlatform.Shared.Kernel.Results;
using Identity.Application.Services;
using Identity.Application.Interfaces;
using Identity.Application.LegalPages;
using Identity.Domain.Entities;
using Identity.Domain.Enums;
using Identity.Application.Registration;
using MediatR;
using MassTransit;
using EduPlatform.Shared.Contracts.Events.Identity;
using EduPlatform.Shared.Contracts.Coaching;

namespace Identity.Application.Commands.RegisterStudent;

public class RegisterStudentCommandHandler : IRequestHandler<RegisterStudentCommand, Result<RegistrationOutcome>>
{
    private readonly IIdentityService _identityService;
    private readonly IUserRepository _userRepository;
    private readonly IUnitOfWork _unitOfWork;
    private readonly IPublishEndpoint _publishEndpoint;
    private readonly IConfigurationService _configurationService;
    private readonly IRegistrationLegalConsentService _registrationLegalConsentService;
    private readonly ExistingAccountEnrollment _enrollment;

    public RegisterStudentCommandHandler(
        IIdentityService identityService,
        IUserRepository userRepository,
        IStudentRepository studentRepository,
        IUnitOfWork unitOfWork,
        IPublishEndpoint publishEndpoint,
        IConfigurationService configurationService,
        IRegistrationLegalConsentService registrationLegalConsentService,
        ExistingAccountEnrollment enrollment)
    {
        _identityService = identityService;
        _userRepository = userRepository;
        _unitOfWork = unitOfWork;
        _publishEndpoint = publishEndpoint;
        _configurationService = configurationService;
        _registrationLegalConsentService = registrationLegalConsentService;
        _enrollment = enrollment;
    }

    public async Task<Result<RegistrationOutcome>> Handle(RegisterStudentCommand request, CancellationToken cancellationToken)
    {
        if (request.Product is not { } product || !Enum.IsDefined(product))
        {
            return Result.Failure<RegistrationOutcome>(new Error("Auth.ProductRequired", "Kayıt yapılacak platform belirtilmelidir."));
        }

        // Global Registration Switch Check
        var allowRegistration = await _configurationService.GetConfigurationValueAsync("auth.allowregistration", cancellationToken);
        if (!string.Equals(allowRegistration, "true", StringComparison.OrdinalIgnoreCase))
        {
            return Result.Failure<RegistrationOutcome>(new Error("Identity.RegistrationDisabled", "Yeni kullanıcı kayıtları sistem yöneticisi tarafından geçici olarak durdurulmuştur."));
        }

        var legalValidation = await _registrationLegalConsentService.ValidateAsync(
            product,
            request.LegalAcceptances,
            cancellationToken);
        if (legalValidation.IsFailure)
            return Result.Failure<RegistrationOutcome>(legalValidation.Error);

        var identityResult = await _identityService.RegisterUserAsync(
            request.Email,
            request.Password,
            request.FirstName,
            request.LastName,
            cancellationToken);

        if (identityResult.IsFailure)
        {
            if (product is PlatformProduct.Coaching or PlatformProduct.SpeedReading or PlatformProduct.Learning && identityResult.Error.Code == "Identity.UserExists")
                return await _enrollment.JoinAsync(request.Email, request.Password, product, "student",
                    legalValidation.Value, null, cancellationToken);

            return Result.Failure<RegistrationOutcome>(identityResult.Error);
        }

        var userId = identityResult.Value;

        // Assign Role
        var roleResult = await _identityService.AssignRoleForProductAsync(
            userId,
            Identity.Domain.Enums.UserRole.Student.ToString(),
            product,
            cancellationToken,
            UserProductAccessSource.SelfRegistration);
        if (roleResult.IsFailure)
        {
             await _identityService.DeleteUserAsync(userId, cancellationToken);
             return Result.Failure<RegistrationOutcome>(roleResult.Error);
        }

        try
        {
            var user = await _userRepository.GetByIdAsync(userId, cancellationToken);
            if (user is null)
            {
                await _identityService.DeleteUserAsync(userId, cancellationToken);
                return Result.Failure<RegistrationOutcome>(new Error("Registration.Failed", "Hesap kaydı tamamlanamadı."));
            }

            if (user.GrantProductAccess(
                product,
                UserProductAccessSource.SelfRegistration,
                grantedByUserId: null,
                DateTimeOffset.UtcNow))
            {
                _userRepository.TrackProductAccessIfNew(user, product);
            }
            if (request.Phone != null)
            {
                user.SetPhoneNumber(request.Phone);
            }
            user.GenerateEmailVerificationToken();
            _registrationLegalConsentService.TrackAcceptedDocuments(
                userId, product, legalValidation.Value, "password");
            _registrationLegalConsentService.TrackSource(userId, product, request.Utm, "password");

            // await _userRepository.AddAsync(user, cancellationToken); // REMOVED: User already exists
            if (product == PlatformProduct.Coaching)
            {
                await _publishEndpoint.Publish(new CoachingProfileProvisioningRequested(userId, "Student", DateTime.UtcNow) { BirthDate = request.BirthDate }, cancellationToken);
            }

            // Publish Event for Notification Service (Verification)
            await _publishEndpoint.Publish(new UserRegisteredEvent(
                userId,
                request.Email,
                request.FirstName,
                request.LastName,
                user?.EmailVerificationToken ?? "",
                Identity.Domain.Enums.UserRole.Student.ToString()
            ) { Product = product.ToRouteValue() }, cancellationToken);
            await _unitOfWork.SaveChangesAsync(cancellationToken);

            return Result.Success(RegistrationOutcome.EmailSent(userId));
        }
        catch (Exception)
        {
            await _identityService.DeleteUserAsync(userId, cancellationToken);
            return Result.Failure<RegistrationOutcome>(new Error("Registration.Failed", "Kayıt tamamlanamadı. Lütfen biraz sonra yeniden deneyin."));
        }
    }

}
