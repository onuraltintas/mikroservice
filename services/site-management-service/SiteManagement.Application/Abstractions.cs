namespace SiteManagement.Application;

public sealed record BankFeedLineDto(
    DateOnly TransactionDate,
    bool IsIncoming,
    long AmountMinorUnits,
    string Description,
    string? CounterpartyName,
    string? CounterpartyIban,
    string ExternalTransactionHash);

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
