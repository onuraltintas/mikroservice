using Content.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Content.Infrastructure;

/// <summary>
/// The content service's own database (schema "content"). F0 holds the libraries; content items, versions, reviews,
/// assets and alignments arrive with F1 (ADR-002).
/// </summary>
public sealed class ContentDbContext(DbContextOptions<ContentDbContext> options) : DbContext(options)
{
    public const string Schema = "content";

    public DbSet<ContentLibrary> Libraries => Set<ContentLibrary>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDefaultSchema(Schema);

        modelBuilder.Entity<ContentLibrary>(entity =>
        {
            entity.ToTable("libraries", table => table.HasCheckConstraint("ck_library_owner",
                "(\"OwnerType\" = 'Platform' AND \"InstitutionId\" IS NULL) OR (\"OwnerType\" = 'Institution' AND \"InstitutionId\" IS NOT NULL)"));
            entity.HasKey(item => item.Id);
            entity.Property(item => item.Code).HasMaxLength(ContentLibrary.MaxCodeLength).IsRequired();
            entity.Property(item => item.Name).HasMaxLength(ContentLibrary.MaxNameLength).IsRequired();
            entity.Property(item => item.OwnerType).HasConversion<string>().HasMaxLength(20);
            entity.HasIndex(item => item.Code).IsUnique();
            entity.HasIndex(item => item.InstitutionId);
            entity.HasData(new
            {
                Id = ContentSeed.EduivmeLibraryId,
                Code = "eduivme",
                Name = "eduivme",
                OwnerType = LibraryOwnerType.Platform,
                IsActive = true,
                CreatedAt = ContentSeed.CreatedAt
            });
        });
    }
}

public static class ContentSeed
{
    /// <summary>The platform library every first-release item goes into.</summary>
    public static readonly Guid EduivmeLibraryId = Guid.Parse("c0e70000-0000-4000-8000-000000000001");
    public static readonly DateTime CreatedAt = new(2026, 12, 7, 0, 0, 0, DateTimeKind.Utc);
}

public static class ContentDatabase
{
    public const string HistoryTable = "__EFMigrationsHistory";

    public static DbContextOptionsBuilder UseContentDatabase(this DbContextOptionsBuilder options, string connectionString) =>
        options.UseNpgsql(connectionString, npgsql => npgsql.MigrationsHistoryTable(HistoryTable, ContentDbContext.Schema));

    public static DbContextOptionsBuilder<ContentDbContext> UseContentDatabase(this DbContextOptionsBuilder<ContentDbContext> options, string connectionString)
    {
        ((DbContextOptionsBuilder)options).UseContentDatabase(connectionString);
        return options;
    }
}

/// <summary>Lets the EF tools build the model without the web host (migrations and the CI drift check).</summary>
public sealed class ContentDbContextFactory : IDesignTimeDbContextFactory<ContentDbContext>
{
    public ContentDbContext CreateDbContext(string[] args)
    {
        var connectionString = Environment.GetEnvironmentVariable("CONTENT_CONNECTION_STRING")
            ?? "Host=127.0.0.1;Database=content_design;Username=content;Password=design-time-only";
        return new ContentDbContext(new DbContextOptionsBuilder<ContentDbContext>().UseContentDatabase(connectionString).Options);
    }
}
