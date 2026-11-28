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
