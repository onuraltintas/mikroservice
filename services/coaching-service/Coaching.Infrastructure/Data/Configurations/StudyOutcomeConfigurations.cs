using Coaching.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Coaching.Infrastructure.Data.Configurations;

public sealed class StudyPlanTaskOutcomeConfiguration : IEntityTypeConfiguration<StudyPlanTaskOutcome>
{
    public void Configure(EntityTypeBuilder<StudyPlanTaskOutcome> b)
    {
        b.ToTable("study_plan_task_outcomes", t => t.HasCheckConstraint("ck_task_outcome_minutes", "\"AllocatedMinutes\" BETWEEN 1 AND 1440 AND \"Origin\" IN ('Catalog','StudentOverride')"));
        b.HasKey(x => new { x.TaskId, x.OutcomeId }); b.Property(x => x.Origin).HasMaxLength(30);
        b.Property(x => x.CodeSnapshot).HasMaxLength(100); b.Property(x => x.NameSnapshot).HasMaxLength(2000);
        b.HasOne<StudyPlanTask>().WithMany().HasForeignKey(x => x.TaskId).OnDelete(DeleteBehavior.Cascade);
        // ADR-003 B3.5: the curriculum is the curriculum service's; Koçluk keeps the id without a database link (the index stays).
        b.HasIndex(x => new { x.EstimateId, x.OutcomeId });
    }
}
