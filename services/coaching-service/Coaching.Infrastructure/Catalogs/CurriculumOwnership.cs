using Coaching.Application.CatalogAdministration;
using Coaching.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Configuration;

namespace Coaching.Infrastructure.Catalogs;

/// <summary>ADR-003, step 4c: the curriculum service owns the curriculum once the feed is on and started (asked at most every 15 seconds).</summary>
public sealed class CurriculumOwnership(CoachingDbContext db, IConfiguration configuration, IMemoryCache cache) : ICurriculumOwnership
{
    public static readonly TimeSpan RememberFor = TimeSpan.FromSeconds(15);
    private const string Key = "coaching:curriculum-ownership";

    public async Task<bool> CurriculumServiceOwnsAsync(CancellationToken cancellationToken)
    {
        if (!configuration.GetValue("Curriculum:Sync:Enabled", false)) return false;
        if (cache.TryGetValue(Key, out bool started)) return started;
        started = await db.CurriculumSyncEntries.AnyAsync(cancellationToken);
        cache.Set(Key, started, new MemoryCacheEntryOptions { AbsoluteExpirationRelativeToNow = RememberFor, Size = 1 });
        return started;
    }
}
