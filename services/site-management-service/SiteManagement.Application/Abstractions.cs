namespace SiteManagement.Application;

public sealed record PaymentInitiationRequest(
    Guid PropertyId,
    Guid UnitId,
    Guid? UnitOccupancyId,
    long AmountMinorUnits,
    string Currency,
    string Description);

public sealed record PaymentInitiationResult(
    bool Succeeded,
    string ProviderKey,
    string? ExternalReference,
    string? RedirectUrl,
    string? ErrorMessage);

/// <summary>
/// V2'de BDDK lisanslı ödeme kuruluşları (iyzico, PayTR, Banka Sanal POS) bu arayüzü uygular.
/// MVP'de ManualPaymentProvider aktif olarak çalışır.
/// </summary>
public interface IPaymentGatewayProvider
{
    string ProviderKey { get; }
    bool SupportsOnlineCheckout { get; }
    Task<PaymentInitiationResult> InitiateAsync(PaymentInitiationRequest request, CancellationToken cancellationToken);
}

public sealed record BankFeedLineDto(
    DateOnly TransactionDate,
    bool IsIncoming,
    long AmountMinorUnits,
    string Description,
    string? CounterpartyName,
    string? CounterpartyIban,
    string ExternalTransactionHash);

/// <summary>
/// MVP'de CSV/Excel ekstre yükleme; V2'de Açık Bankacılık / MT940 / Banka API entegrasyonu bu arayüzü uygular.
/// </summary>
public interface IBankFeedProvider
{
    string ProviderKey { get; }
    bool SupportsAutomaticSync { get; }
    Task<IReadOnlyList<BankFeedLineDto>> ParseOrFetchAsync(Stream? statementStream, string? fileName, CancellationToken cancellationToken);
}

public sealed record SiteManagementAdminOverviewDto(
    int PropertyCount,
    int ApartmentCount,
    int ComplexCount,
    int ActiveUnitCount,
    int ActiveMembershipCount,
    int PublishedCmsSectionCount,
    int PendingInquiryCount);

public sealed record PublicCmsSectionDto(
    string SectionKey,
    string Title,
    string? Subtitle,
    string PayloadJson,
    int DisplayOrder);

public interface ISiteManagementStore
{
    Task<SiteManagementAdminOverviewDto> GetAdminOverviewAsync(CancellationToken cancellationToken);
    Task<IReadOnlyList<PublicCmsSectionDto>> GetPublishedCmsSectionsAsync(CancellationToken cancellationToken);
}
