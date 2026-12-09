using Content.Application;
using Content.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Content.Infrastructure;

/// <summary>A teacher library as maxöğren checks it against the teacher's package.</summary>
public sealed record TeacherLibraryState(Guid OwnerUserId, DateTime? ClosedAt);

/// <summary>
/// ADR-004 decision 8 (L4.1): when a teacher's maxöğren package ends their library closes (students no longer see it); a
/// package bought within 90 days opens it again; after 90 days the library, its items and its files are erased. A file
/// another library also holds (the same bytes) stays in storage.
/// </summary>
public sealed class TeacherLibraryRetention(ContentDbContext db, IAssetStorage storage, TimeProvider clock, ILogger<TeacherLibraryRetention> logger)
{
    private DateTime Now => clock.GetUtcNow().UtcDateTime;

    public async Task<IReadOnlyList<TeacherLibraryState>> ListAsync(CancellationToken cancellationToken) =>
        await db.Libraries.AsNoTracking().Where(library => library.OwnerType == LibraryOwnerType.Teacher && library.OwnerUserId != null)
            .OrderBy(library => library.CreatedAt).Select(library => new TeacherLibraryState(library.OwnerUserId!.Value, library.ClosedAt))
            .ToListAsync(cancellationToken);

    /// <summary>True when the library changed.</summary>
    public async Task<bool> SetOpenAsync(Guid ownerUserId, bool open, CancellationToken cancellationToken)
    {
        var library = await db.Libraries.FirstOrDefaultAsync(item => item.OwnerUserId == ownerUserId, cancellationToken);
        if (library is null || (library.ClosedAt is null) == open) return false;
        if (open) library.Reopen(Now); else library.Close(Now);
        await db.SaveChangesAsync(cancellationToken);
        return true;
    }

    /// <summary>Erases the libraries closed 90 days ago or more; returns how many.</summary>
    public async Task<int> EraseExpiredAsync(CancellationToken cancellationToken)
    {
        var limit = Now.AddDays(-ContentLibrary.RetentionDays);
        var libraries = await db.Libraries.Where(library => library.OwnerType == LibraryOwnerType.Teacher && library.ClosedAt != null
            && library.ClosedAt <= limit).Take(50).ToListAsync(cancellationToken);
        foreach (var library in libraries)
        {
            var assets = await db.Assets.Where(asset => asset.LibraryId == library.Id).ToListAsync(cancellationToken);
            await db.Items.Where(item => item.LibraryId == library.Id).ExecuteDeleteAsync(cancellationToken);
            db.Assets.RemoveRange(assets);
            db.Libraries.Remove(library);
            await db.SaveChangesAsync(cancellationToken);
            foreach (var asset in assets.DistinctBy(asset => asset.Sha256))
                if (!await db.Assets.AnyAsync(other => other.Sha256 == asset.Sha256, cancellationToken))
                {
                    try { await storage.DeleteAsync(asset.StorageKey, cancellationToken); }
                    catch (Exception exception) when (exception is not OperationCanceledException)
                    {
                        logger.LogWarning(exception, "A file of an erased teacher library could not be removed from storage");
                    }
                }
            logger.LogInformation("Teacher library erased 90 days after it closed ({Items} files)", assets.Count);
        }
        return libraries.Count;
    }
}
