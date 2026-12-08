using Coaching.Domain.Entities;
using Coaching.Infrastructure.Catalogs;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Configuration;

namespace Coaching.Curriculum.IntegrationTests;

/// <summary>ADR-003, step 4c: Koçluk gives the curriculum to the curriculum service only while the feed is on and started.</summary>
public sealed class CurriculumOwnershipPostgresTests
{
    private static IConfiguration Settings(bool enabled) =>
        new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Curriculum:Sync:Enabled"] = enabled ? "true" : "false" }).Build();

    [CurriculumPostgresTests.LocalPostgresFact]
    public async Task The_curriculum_service_owns_the_curriculum_only_when_the_feed_is_on_and_started()
    {
        await using var pg = await CurriculumPostgresTests.Pg.Create(); var f = pg.Data;
        Assert.False(await new CurriculumOwnership(f.Db, Settings(true), new MemoryCache(new MemoryCacheOptions())).CurriculumServiceOwnsAsync(default));

        f.Db.Add(CurriculumSyncEntry.Started(4, DateTime.UtcNow, null));
        await f.Db.SaveChangesAsync();
        Assert.True(await new CurriculumOwnership(f.Db, Settings(true), new MemoryCache(new MemoryCacheOptions())).CurriculumServiceOwnsAsync(default));
        // The rollback: turning the feed off gives the editing back to Koçluk at once.
        Assert.False(await new CurriculumOwnership(f.Db, Settings(false), new MemoryCache(new MemoryCacheOptions())).CurriculumServiceOwnsAsync(default));
    }
}
