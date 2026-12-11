using Learning.Application;
using Microsoft.Extensions.Logging;

namespace Learning.Infrastructure;

/// <summary>
/// ADR-004 decision 8 (L4.1): a teacher's library on the content service stays open while the teacher (or their kurum) has a
/// running maxöğren package and closes when it ends; the content service erases it 90 days after it closed. Where billing is
/// off nothing closes; where the product's "abonelik iste / öğretmen ve kurumlar paket alsın" switch is off closed libraries open again.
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
            // The "abonelik iste / öğretmen ve kurumlar paket alsın" switch off: no package is needed, so every library stays open.
            var running = !await pools.RequiredAsync(library.OwnerUserId, cancellationToken)
                || await pools.FindAsync(library.OwnerUserId, cancellationToken) is { } pool && pool.EndsAt > DateTime.UtcNow;
            if (running == (library.ClosedAt is null)) continue;
            await content.SetTeacherLibraryOpenAsync(library.OwnerUserId, running, cancellationToken);
            changed++;
        }
        if (changed > 0) logger.LogInformation("{Count} teacher libraries opened or closed after their packages", changed);
        return changed;
    }
}
