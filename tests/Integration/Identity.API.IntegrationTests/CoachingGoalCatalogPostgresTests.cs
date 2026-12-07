using Coaching.Domain.Entities;
using Coaching.Domain.Enums;
using Coaching.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Shared.IntegrationTests.Fixtures;

namespace Identity.API.IntegrationTests;

[Collection("Database")]
public sealed class CoachingGoalCatalogPostgresTests(PostgresFixture postgres)
{
    [Fact]
    public async Task GoalKeepsTheCurriculumTargetIdWithoutADatabaseLink()
    {
        await using var db = new CoachingDbContext(new DbContextOptionsBuilder<CoachingDbContext>()
            .UseNpgsql(postgres.ConnectionString, x => x.EnableRetryOnFailure()).Options);
        await db.Database.EnsureDeletedAsync();
        await db.Database.EnsureCreatedAsync();
        try
        {
            // ADR-003 B3.2b: the school and programme catalog is the curriculum service's; the goal keeps the target's id without
            // a foreign key, so a target Koçluk does not hold is stored as it is (the curriculum switches targets off, never deletes).
            var schoolId = Guid.NewGuid();
            var goal = AcademicGoal.Create(Guid.NewGuid(), "Target", GoalCategory.ExamPreparation);
            goal.SetCatalogTarget(null, schoolId);
            db.AcademicGoals.Add(goal);
            await db.SaveChangesAsync();
            db.ChangeTracker.Clear();
            var stored = await db.AcademicGoals.SingleAsync();
            Assert.Equal(schoolId, stored.TargetSchoolId);
            var programId = Guid.NewGuid();
            stored.SetCatalogTarget(programId, null);
            await db.SaveChangesAsync();
            db.ChangeTracker.Clear();
            Assert.Equal(programId, (await db.AcademicGoals.SingleAsync()).TargetUniversityProgramId);
            Assert.Empty(db.Model.FindEntityType(typeof(AcademicGoal))!.GetForeignKeys());
        }
        finally { await db.Database.EnsureDeletedAsync(); }
    }
}
