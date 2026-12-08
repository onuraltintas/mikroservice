using Coaching.Domain.Entities;
using Coaching.Domain.Enums;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Coaching.Curriculum.IntegrationTests;

public sealed class UnifiedTargetCatalogTests
{
    /// <summary>The last migration with Koçluk's target catalog in the coaching schema (ADR-003 B4c-2 moved it to the backup schema).</summary>
    private const string LastWithTargets = "20261209090000_CurriculumCopyToBackupSchema";

    [CoachingPostgres.LocalPostgresFact]
    public async Task MigrationCopiesBothCatalogsAndPlacementDetailsWithoutChangingGoalIdentityOrVersion()
    {
        await using var pg = await CoachingPostgres.Pg.Create("20261020065330_MebiLgsProgramCatalog");
        var db = pg.Db; var schoolId = Guid.NewGuid(); var programId = Guid.NewGuid();
        var batchId = Guid.NewGuid(); var recordId = Guid.NewGuid();
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO coaching.target_schools ("Id","Source","SourceId","Name","City","District","MinimumScore","ScoreYear","IsActive","Language","SchoolType")
            VALUES ({schoolId},'mebi-lgs','school-code','Test Fen Lisesi','ANKARA','ÇANKAYA',450,NULL,TRUE,'İngilizce','Fen Lisesi');
            INSERT INTO coaching.target_university_programs ("Id","UniversityName","Name","ProgramCode","ProgramType","ScoreType","IsActive")
            VALUES ({programId},'Test University','Program','program-code','Bachelor','YDT',TRUE);
            INSERT INTO coaching.target_admission_batches ("Id","ExamCode","Year","Stage","SourceUrl","DocumentHash","RetrievedAt","PublishedAt")
            VALUES ({batchId},'YKS',2026,'Main','https://osym.gov.tr/results',repeat('a',64),now(),now());
            INSERT INTO coaching.target_admission_records ("Id","BatchId","ProgramId","ExternalCode","Institution","Name","ScoreType","Quota","MinimumScore","Rank","MatchStatus")
            VALUES ({recordId},{batchId},{programId},'program-code','Test University','Program','YDT',30,400,12345,'Verified');
            """);
        var goal = AcademicGoal.Create(Guid.NewGuid(), "Korunacak hedef", GoalCategory.ExamPreparation);
        // Seed the historical schema without assuming fields added by later goal migrations.
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO coaching.academic_goals(id,student_id,title,category,current_progress,is_completed,target_school_id,created_at,"Version")
            VALUES({goal.Id},{goal.StudentId},{goal.Title},'ExamPreparation',0,FALSE,{schoolId},now(),0);
            """);
        var version = 0; DateTime? updated = null;
        await db.GetService<IMigrator>().MigrateAsync(LastWithTargets); db.ChangeTracker.Clear();
        // Koçluk's model no longer maps the catalog: its rows are read with SQL at this schema version.
        Assert.Equal("School|450|", await db.Database.SqlQuery<string>(
            $"SELECT concat_ws('|', \"CatalogType\", \"MinimumScore\"::int::text, coalesce(\"PlacementYear\"::text, '')) AS \"Value\" FROM coaching.target_catalog WHERE \"Id\" = {schoolId}").SingleAsync());
        Assert.Equal("UniversityProgram|30|400|12345|2026|Main", await db.Database.SqlQuery<string>(
            $"SELECT concat_ws('|', \"CatalogType\", \"Quota\", \"MinimumScore\"::int, \"Rank\", \"PlacementYear\", \"PlacementStage\") AS \"Value\" FROM coaching.target_catalog WHERE \"Id\" = {programId}").SingleAsync());
        var savedGoal = await db.AcademicGoals.SingleAsync();
        Assert.Equal(schoolId, savedGoal.TargetSchoolId); Assert.Equal(version, savedGoal.Version); Assert.Equal(updated, savedGoal.UpdatedAt);
        Assert.Equal(2, await Count(db, "coaching"));
        await Assert.ThrowsAsync<Npgsql.PostgresException>(() => db.Database.ExecuteSqlInterpolatedAsync(
            $"UPDATE coaching.target_catalog SET \"ScoreType\"='LGS' WHERE \"Id\"={programId}"));
        await Assert.ThrowsAsync<Npgsql.PostgresException>(() => db.Database.ExecuteSqlInterpolatedAsync(
            $"UPDATE coaching.target_catalog SET \"Degree\"='Invalid' WHERE \"Id\"={programId}"));
        await Assert.ThrowsAsync<Npgsql.PostgresException>(() => db.Database.ExecuteSqlInterpolatedAsync(
            $"UPDATE coaching.target_catalog SET \"ProvinceId\"='06' WHERE \"Id\"={schoolId}"));
        var oldTables = await db.Database.SqlQueryRaw<int>("SELECT count(*)::int AS \"Value\" FROM information_schema.tables WHERE table_schema='coaching' AND table_name IN ('target_schools','target_university_programs','target_admission_batches','target_admission_records')").SingleAsync();
        Assert.Equal(0, oldTables);
        // B4c-2: the catalog moves whole to the backup schema; the goal keeps its target id.
        await db.GetService<IMigrator>().MigrateAsync();
        Assert.Equal(2, await Count(db, "coaching_curriculum_backup"));
        Assert.Equal(schoolId, (await db.AcademicGoals.AsNoTracking().SingleAsync()).TargetSchoolId);
        await db.GetService<IMigrator>().MigrateAsync(LastWithTargets);
        Assert.Equal(2, await Count(db, "coaching"));
    }

    private static Task<int> Count(DbContext db, string schema) =>
        db.Database.SqlQueryRaw<int>($"SELECT count(*)::int AS \"Value\" FROM {schema}.target_catalog").SingleAsync();

    [CoachingPostgres.LocalPostgresFact]
    public async Task SharedCatalogPreservesTargetOwnershipAndRejectsSelectingWrongCatalogKind()
    {
        await using var pg = await CoachingPostgres.Pg.Create(); var db = pg.Db;
        var user = pg.Data.User; user.UserId = Guid.NewGuid(); user.Roles = ["Student"];
        // ADR-003 B3.2b: the catalog is the curriculum service's (here in memory); the goal keeps the target's id.
        var curriculum = new Shared.Curriculum.Testing.InMemoryCurriculumClient();
        var school = curriculum.AddSchool("mebi-lgs", "school", "School", "ANKARA", "ÇANKAYA", null);
        var program = curriculum.AddProgram("program", "University", "Program", null, "Bachelor", "YDT");
        var goal = AcademicGoal.Create(user.UserId.Value, "Öğrenci hedefi", GoalCategory.ExamPreparation);
        var teacherGoal = AcademicGoal.Create(user.UserId.Value, "Öğretmen hedefi", GoalCategory.ExamPreparation, Guid.NewGuid());
        db.AddRange(goal, teacherGoal); await db.SaveChangesAsync();
        var service = new Coaching.Infrastructure.StudyPlanning.CoachingGoalTargetService(db,
            new Coaching.Application.Authorization.CoachingAccessPolicy(user), new CoachingFixtures.NoopPublisher(), curriculum);
        var initial = (await service.GetAsync(goal.Id))!;
        var linked = await service.ReplaceAsync(goal.Id, new(initial.Version, null, school.Id));
        Assert.Equal(school.Id, linked.TargetSchoolId); Assert.Equal("School", linked.CatalogTarget!.Name);
        await Assert.ThrowsAsync<ArgumentException>(() => service.ReplaceAsync(goal.Id, new(linked.Version, null, program.Id)));
        await Assert.ThrowsAsync<ArgumentException>(() => service.ReplaceAsync(goal.Id, new(linked.Version, school.Id, null)));
        var changed = await service.ReplaceAsync(goal.Id, new(linked.Version, program.Id, null));
        Assert.Equal(program.Id, changed.TargetUniversityProgramId); Assert.Null(changed.TargetSchoolId);
        await Assert.ThrowsAsync<EduPlatform.Shared.Kernel.Exceptions.BusinessRuleException>(() => service.ReplaceAsync(teacherGoal.Id, new(teacherGoal.Version, program.Id, null)));
    }
}
