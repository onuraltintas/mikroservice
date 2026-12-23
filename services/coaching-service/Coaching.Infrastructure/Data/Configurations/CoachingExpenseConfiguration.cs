using Coaching.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Coaching.Infrastructure.Data.Configurations;

public sealed class CoachingExpenseConfiguration : IEntityTypeConfiguration<CoachingExpense>
{
    public void Configure(EntityTypeBuilder<CoachingExpense> b)
    {
        b.ToTable("expenses", table => {
            table.HasCheckConstraint("ck_expense_owner", "(\"InstitutionId\" IS NOT NULL) <> (\"CoachId\" IS NOT NULL)");
            table.HasCheckConstraint("ck_expense_values", "\"Amount\" > 0 AND \"Amount\" <= 999999999.99 AND \"Sequence\" BETWEEN 1 AND 12 AND \"Category\" BETWEEN 1 AND 9");
            table.HasCheckConstraint("ck_expense_cancelled", "NOT \"IsCancelled\" OR (\"CancelledAt\" IS NOT NULL AND \"CancelledByUserId\" IS NOT NULL AND \"CancellationReason\" IS NOT NULL)");
        });
        b.HasKey(x => x.Id); b.Property(x => x.Version).IsConcurrencyToken();
        b.Property(x => x.Description).HasMaxLength(200); b.Property(x => x.CancellationReason).HasMaxLength(300);
        b.Property(x => x.Amount).HasPrecision(11, 2);
        b.HasIndex(x => new { x.SeriesId, x.Sequence }).IsUnique();
        b.HasIndex(x => new { x.InstitutionId, x.SpentOn }); b.HasIndex(x => new { x.CoachId, x.SpentOn });
    }
}
