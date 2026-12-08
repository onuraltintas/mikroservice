using Coaching.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Coaching.Infrastructure.Data.Configurations;

public sealed class CurriculumSyncEntryConfiguration : IEntityTypeConfiguration<CurriculumSyncEntry>
{
    public void Configure(EntityTypeBuilder<CurriculumSyncEntry> builder)
    {
        builder.ToTable("curriculum_sync_log", table =>
            table.HasCheckConstraint("ck_curriculum_sync_entry", "\"Kind\" IN ('Start', 'Applied') AND \"Sequence\" >= 0 AND \"Upserted\" >= 0 AND \"Deleted\" >= 0"));
        builder.HasKey(entry => entry.Sequence);
        builder.Property(entry => entry.Sequence).ValueGeneratedNever();
        builder.Property(entry => entry.Kind).HasMaxLength(10).IsRequired();
        builder.Property(entry => entry.Summary).HasMaxLength(500).IsRequired();
    }
}
