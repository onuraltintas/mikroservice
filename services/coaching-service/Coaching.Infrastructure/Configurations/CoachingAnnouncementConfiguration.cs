using Coaching.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Coaching.Infrastructure.Configurations;

public sealed class CoachingAnnouncementConfiguration : IEntityTypeConfiguration<CoachingAnnouncement>
{
    public void Configure(EntityTypeBuilder<CoachingAnnouncement> builder)
    {
        builder.ToTable("coaching_announcements");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).ValueGeneratedNever();
        builder.Property(x => x.Title).HasMaxLength(CoachingAnnouncement.MaxTitleLength).IsRequired();
        builder.Property(x => x.Body).HasMaxLength(CoachingAnnouncement.MaxBodyLength).IsRequired();
        builder.HasIndex(x => new { x.InstitutionId, x.SentAt });
        builder.HasIndex(x => x.SentAt);
        builder.HasIndex(x => x.SentByUserId);
    }
}

public sealed class CoachingAnnouncementRecipientConfiguration : IEntityTypeConfiguration<CoachingAnnouncementRecipient>
{
    public void Configure(EntityTypeBuilder<CoachingAnnouncementRecipient> builder)
    {
        builder.ToTable("coaching_announcement_recipients");
        builder.HasKey(x => new { x.AnnouncementId, x.ParentUserId });
        builder.HasOne<CoachingAnnouncement>().WithMany().HasForeignKey(x => x.AnnouncementId).OnDelete(DeleteBehavior.Cascade);
        builder.HasIndex(x => x.ParentUserId);
    }
}
