using Microsoft.EntityFrameworkCore;
using SiteManagement.Application;
using SiteManagement.Domain;

namespace SiteManagement.Infrastructure;

public sealed class SiteManagementStore(SiteManagementDbContext db) : ISiteManagementStore
{
    public async Task<SiteManagementAdminOverviewDto> GetAdminOverviewAsync(CancellationToken cancellationToken)
    {
        var propertyCount = await db.Properties.CountAsync(cancellationToken);
        var apartmentCount = await db.Properties.CountAsync(x => x.PropertyType == PropertyType.Apartment, cancellationToken);
        var complexCount = await db.Properties.CountAsync(x => x.PropertyType != PropertyType.Apartment, cancellationToken);
        var activeUnitCount = await db.Units.CountAsync(x => x.IsActive, cancellationToken);
        var activeMembershipCount = await db.PropertyMemberships.CountAsync(x => x.IsActive, cancellationToken);
        var publishedCmsCount = await db.CmsPageContents.CountAsync(x => x.IsPublished, cancellationToken);
        var pendingInquiryCount = await db.ContactInquiries.CountAsync(x => !x.IsReviewed, cancellationToken);

        return new SiteManagementAdminOverviewDto(
            propertyCount,
            apartmentCount,
            complexCount,
            activeUnitCount,
            activeMembershipCount,
            publishedCmsCount,
            pendingInquiryCount);
    }

    public async Task<IReadOnlyList<PublicCmsSectionDto>> GetPublishedCmsSectionsAsync(CancellationToken cancellationToken)
    {
        return await db.CmsPageContents
            .AsNoTracking()
            .Where(x => x.IsPublished)
            .OrderBy(x => x.DisplayOrder)
            .Select(x => new PublicCmsSectionDto(
                x.SectionKey,
                x.Title,
                x.Subtitle,
                x.PayloadJson,
                x.DisplayOrder))
            .ToListAsync(cancellationToken);
    }
}

public sealed class ManualPaymentProvider : IPaymentGatewayProvider
{
    public string ProviderKey => "manual";
    public bool SupportsOnlineCheckout => false;

    public Task<PaymentInitiationResult> InitiateAsync(PaymentInitiationRequest request, CancellationToken cancellationToken)
    {
        return Task.FromResult(new PaymentInitiationResult(
            Succeeded: true,
            ProviderKey: ProviderKey,
            ExternalReference: $"MAN-{Guid.NewGuid():N}"[..16],
            RedirectUrl: null,
            ErrorMessage: null));
    }
}

public sealed class StatementFileBankFeedProvider : IBankFeedProvider
{
    public string ProviderKey => "statement-file";
    public bool SupportsAutomaticSync => false;

    public Task<IReadOnlyList<BankFeedLineDto>> ParseOrFetchAsync(Stream? statementStream, string? fileName, CancellationToken cancellationToken)
    {
        // Faz 2'de CSV/Excel çift yönlü parser (gelen ödeme + giden harcama) buraya eklenecek.
        IReadOnlyList<BankFeedLineDto> empty = [];
        return Task.FromResult(empty);
    }
}
