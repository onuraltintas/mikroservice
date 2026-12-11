using Content.Application;
using Content.Domain;
using Microsoft.EntityFrameworkCore;

namespace Content.Infrastructure;

/// <summary>
/// 11.12.2026: the studio settings row. The system admin turns self-approval on (one-person team, tests) or off (four-eyes rule)
/// in the panel; Content:Review:AllowSelfApproval on the server keeps it on whatever the panel says.
/// </summary>
public sealed class ContentStudioSettingsStore(ContentDbContext db, TimeProvider clock, ContentReviewOptions? review = null) : IContentStudioSettings
{
    private bool Forced => review?.AllowSelfApproval ?? false;

    public async Task<StudioSettingsResponse> GetAsync(CancellationToken cancellationToken)
    {
        var row = await db.StudioSettings.AsNoTracking().SingleOrDefaultAsync(settings => settings.Id == ContentStudioSettings.SingletonId, cancellationToken);
        return Map(row ?? ContentStudioSettings.Default());
    }

    public async Task<StudioSettingsResponse> SetAsync(StudioSettingsRequest request, Guid by, CancellationToken cancellationToken)
    {
        var row = await db.StudioSettings.SingleOrDefaultAsync(settings => settings.Id == ContentStudioSettings.SingletonId, cancellationToken);
        if (row is null) db.StudioSettings.Add(row = ContentStudioSettings.Default());
        row.SetSelfApproval(request.AllowSelfApproval, by, clock.GetUtcNow().UtcDateTime);
        await db.SaveChangesAsync(cancellationToken);
        return Map(row);
    }

    public async Task<bool> AllowSelfApprovalAsync(CancellationToken cancellationToken) =>
        Forced || await db.StudioSettings.AsNoTracking().AnyAsync(settings => settings.AllowSelfApproval, cancellationToken);

    private StudioSettingsResponse Map(ContentStudioSettings row) => new(Forced || row.AllowSelfApproval, Forced, row.UpdatedAt);
}
