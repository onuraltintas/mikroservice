using Coaching.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql;

namespace Coaching.Curriculum.IntegrationTests;

public sealed class CatalogCleanStartTests
{
    [CoachingPostgres.LocalPostgresFact]
    public async Task MigrationRefusesToDiscardAnyRemainingGroupData()
    {
        await using var pg=await CoachingPostgres.Pg.Create("20261020065330_MebiLgsProgramCatalog");
        var migrator=pg.Db.GetService<IMigrator>();
        await migrator.MigrateAsync("20261018203437_TopicOutcomeScopeShares");
        var id=Guid.NewGuid();
        await pg.Db.Database.ExecuteSqlInterpolatedAsync($"INSERT INTO coaching.study_catalog_lesson_groups (\"Id\",\"Name\",\"DisplayOrder\",\"IsActive\") VALUES ({id},'Korunacak grup',0,true)");
        await Assert.ThrowsAsync<PostgresException>(()=>migrator.MigrateAsync());
        Assert.Equal(1,await pg.Db.Database.SqlQuery<int>($"SELECT count(*)::int AS \"Value\" FROM coaching.study_catalog_lesson_groups WHERE \"Id\"={id}").SingleAsync());
    }

    [Fact]
    public async Task ModelNoLongerExposesLegacyLessonGroups()
    {
        await using var f=new CoachingFixtures.Fixture();
        Assert.DoesNotContain(f.Db.Model.GetEntityTypes(),x=>x.GetTableName()=="study_catalog_lesson_groups");
        // ADR-003 B4c: Koçluk's model has no curriculum tables at all; lessons are the curriculum service's.
        Assert.Null(f.Db.Model.FindEntityType(typeof(StudyCatalogLesson)));
    }
}
