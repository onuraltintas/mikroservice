using Coaching.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Coaching.Infrastructure.Data.Configurations;

public sealed class CurriculumShadowRunConfiguration : IEntityTypeConfiguration<CurriculumShadowRun>
{
    public void Configure(EntityTypeBuilder<CurriculumShadowRun> builder)
    {
        builder.ToTable("curriculum_shadow_runs", table =>
        {
            table.HasCheckConstraint("ck_curriculum_shadow_outcome",
                "(\"Outcome\" IN ('Match', 'Differences') AND \"CurriculumSequence\" >= 0 AND \"Error\" IS NULL AND (\"Outcome\" = 'Match') = (\"DifferenceCount\" = 0)) OR (\"Outcome\" = 'Failed' AND \"CurriculumSequence\" IS NULL AND \"DifferenceCount\" = 0 AND \"Error\" IS NOT NULL)");
            table.HasCheckConstraint("ck_curriculum_shadow_times", "\"FinishedAt\" >= \"StartedAt\" AND \"DifferenceCount\" >= 0");
        });
        builder.HasKey(run => run.Id);
        builder.Property(run => run.Id).ValueGeneratedNever();
        builder.Property(run => run.Outcome).HasMaxLength(20).IsRequired();
        builder.Property(run => run.Summary).HasColumnType("jsonb").IsRequired();
        builder.Property(run => run.Error).HasMaxLength(CurriculumShadowRun.MaxErrorLength);
        builder.HasIndex(run => run.StartedAt);
    }
}
