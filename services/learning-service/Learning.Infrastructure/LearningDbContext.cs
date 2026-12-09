using Learning.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Learning.Infrastructure;

/// <summary>
/// maxöğren's own database (ADR-004 3): topic packages, access, study records, tests, assignments and notes. Content and
/// the curriculum are read from their services, never copied here.
/// </summary>
public sealed class LearningDbContext(DbContextOptions<LearningDbContext> options) : DbContext(options)
{
    public const string Schema = "learning";

    public DbSet<TopicPackage> Packages => Set<TopicPackage>();
    public DbSet<TopicPackageItem> PackageItems => Set<TopicPackageItem>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDefaultSchema(Schema);

        modelBuilder.Entity<TopicPackage>(entity =>
        {
            entity.ToTable("topic_packages");
            entity.HasKey(item => item.Id);
            entity.Property(item => item.Id).ValueGeneratedNever();
            entity.Property(item => item.Status).HasConversion<string>().HasMaxLength(20);
            entity.Property(item => item.Revision).IsConcurrencyToken();
            entity.HasIndex(item => item.TopicId).IsUnique();
            entity.HasIndex(item => new { item.LessonId, item.Status });
            entity.HasMany(item => item.Items).WithOne().HasForeignKey(item => item.PackageId).OnDelete(DeleteBehavior.Cascade);
            entity.Navigation(item => item.Items).UsePropertyAccessMode(PropertyAccessMode.Field).HasField("_items");
        });

        modelBuilder.Entity<TopicPackageItem>(entity =>
        {
            entity.ToTable("topic_package_items");
            entity.HasKey(item => item.Id);
            entity.Property(item => item.Id).ValueGeneratedNever();
            entity.Property(item => item.ContentType).HasMaxLength(40).IsRequired();
            entity.Property(item => item.Title).HasMaxLength(300).IsRequired();
            entity.Property(item => item.Role).HasConversion<string>().HasMaxLength(30);
            entity.HasIndex(item => new { item.PackageId, item.ContentId }).IsUnique();
            entity.HasIndex(item => item.ContentId);
        });
    }
}

public static class LearningDatabase
{
    /// <summary>The history table is named with its schema, as in billing and the curriculum service.</summary>
    public const string HistoryTable = "__EFMigrationsHistory";

    public static DbContextOptionsBuilder UseLearningDatabase(this DbContextOptionsBuilder options, string connectionString) =>
        options.UseNpgsql(connectionString, npgsql => npgsql.MigrationsHistoryTable(HistoryTable, LearningDbContext.Schema));

    public static DbContextOptionsBuilder<LearningDbContext> UseLearningDatabase(this DbContextOptionsBuilder<LearningDbContext> options, string connectionString)
    {
        ((DbContextOptionsBuilder)options).UseLearningDatabase(connectionString);
        return options;
    }
}

/// <summary>Lets the EF tools build the model without the web host (migrations and the CI drift check).</summary>
public sealed class LearningDbContextFactory : IDesignTimeDbContextFactory<LearningDbContext>
{
    public LearningDbContext CreateDbContext(string[] args)
    {
        var connectionString = Environment.GetEnvironmentVariable("LEARNING_CONNECTION_STRING")
            ?? "Host=127.0.0.1;Database=learning_design;Username=learning;Password=design-time-only";
        return new LearningDbContext(new DbContextOptionsBuilder<LearningDbContext>().UseLearningDatabase(connectionString).Options);
    }
}
