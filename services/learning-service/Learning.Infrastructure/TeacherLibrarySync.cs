using Learning.Application;
using Microsoft.Extensions.Logging;

namespace Learning.Infrastructure;

/// <summary>
/// ADR-004 decision 8 (L4.1): a teacher's library on the content service stays open while the teacher (or their kurum) has a
/// running maxöğren package and closes when it ends; the content service erases it 90 days after it closed. Where billing is
/// off nothing closes.
/// </summary>
public sealed class TeacherLibrarySync(IContentCatalog content, ILearningSeatPools pools, ILogger<TeacherLibrarySync> logger)
{
    /// <summary>Returns how many libraries changed.</summary>
    public async Task<int> RunAsync(CancellationToken cancellationToken)
    {
        if (!pools.Enabled) return 0;
        var changed = 0;
        foreach (var library in await content.TeacherLibrariesAsync(cancellationToken))
        {
            var pool = await pools.FindAsync(library.OwnerUserId, cancellationToken);
            var running = pool is not null && pool.EndsAt > DateTime.UtcNow;
            if (running == (library.ClosedAt is null)) continue;
            await content.SetTeacherLibraryOpenAsync(library.OwnerUserId, running, cancellationToken);
            changed++;
        }
        if (changed > 0) logger.LogInformation("{Count} teacher libraries opened or closed after their packages", changed);
        return changed;
    }
}
