using System.Text.Json;
using System.Text.Json.Serialization;
using Content.Domain;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Content.Infrastructure;

/// <summary>
/// The content service's own database (schema "content"): libraries, and the content items with their numbered
/// versions (F1). Reviews, assets and alignments follow (ADR-002).
/// </summary>
public sealed class ContentDbContext(DbContextOptions<ContentDbContext> options) : DbContext(options)
{
    public const string Schema = "content";

    public DbSet<ContentLibrary> Libraries => Set<ContentLibrary>();
    public DbSet<ContentItem> Items => Set<ContentItem>();
    public DbSet<ContentVersion> Versions => Set<ContentVersion>();
    public DbSet<ContentAsset> Assets => Set<ContentAsset>();
    public DbSet<AssessmentTemplate> Templates => Set<AssessmentTemplate>();
    public DbSet<MediaJob> MediaJobs => Set<MediaJob>();
    public DbSet<ContentPackage> Packages => Set<ContentPackage>();
    public DbSet<ItemStatistic> ItemStatistics => Set<ItemStatistic>();
    public DbSet<ContentStudioSettings> StudioSettings => Set<ContentStudioSettings>();

    /// <summary>The statuses of a version that is still open for editing or review; one per item at most.</summary>
    public const string OpenVersionFilter = "\"Status\" IN ('Draft', 'InReview', 'Approved')";

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDefaultSchema(Schema);

        modelBuilder.Entity<ContentLibrary>(entity =>
        {
            entity.ToTable("libraries", table => table.HasCheckConstraint("ck_library_owner",
                "(\"OwnerType\" = 'Platform' AND \"InstitutionId\" IS NULL AND \"OwnerUserId\" IS NULL) OR (\"OwnerType\" = 'Institution' AND \"InstitutionId\" IS NOT NULL AND \"OwnerUserId\" IS NULL) OR (\"OwnerType\" = 'Teacher' AND \"InstitutionId\" IS NULL AND \"OwnerUserId\" IS NOT NULL)"));
            entity.HasKey(item => item.Id);
            entity.Property(item => item.Code).HasMaxLength(ContentLibrary.MaxCodeLength).IsRequired();
            entity.Property(item => item.Name).HasMaxLength(ContentLibrary.MaxNameLength).IsRequired();
            entity.Property(item => item.OwnerType).HasConversion<string>().HasMaxLength(20);
            entity.HasIndex(item => item.Code).IsUnique();
            entity.HasIndex(item => item.InstitutionId);
            entity.HasIndex(item => item.OwnerUserId).IsUnique();
            entity.Ignore(item => item.PublishesWithoutReview);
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

        modelBuilder.Entity<ContentItem>(entity =>
        {
            entity.ToTable("items", table => table.HasCheckConstraint("ck_item_source",
                "(\"SourceKind\" = 'Original' AND \"SourceUrl\" IS NULL) OR (\"SourceKind\" = 'External' AND \"SourceUrl\" IS NOT NULL)"));
            entity.HasKey(item => item.Id);
            // Ids are made in the domain; a new version found through the navigation must be inserted, not updated.
            entity.Property(item => item.Id).ValueGeneratedNever();
            entity.Property(item => item.Type).HasConversion<string>().HasMaxLength(30);
            entity.Property(item => item.Title).HasMaxLength(ContentItem.MaxTitleLength).IsRequired();
            entity.Property(item => item.SourceKind).HasConversion<string>().HasMaxLength(20);
            entity.Property(item => item.SourceUrl).HasMaxLength(ContentItem.MaxSourceUrlLength);
            entity.Property(item => item.License).HasMaxLength(ContentItem.MaxLicenseLength).IsRequired();
            entity.Property(item => item.Revision).IsConcurrencyToken();
            entity.Ignore(item => item.OpenVersion);
            entity.Ignore(item => item.PublishedVersion);
            entity.HasOne<ContentLibrary>().WithMany().HasForeignKey(item => item.LibraryId).OnDelete(DeleteBehavior.Restrict);
            entity.HasMany(item => item.Versions).WithOne().HasForeignKey(version => version.ContentItemId).OnDelete(DeleteBehavior.Cascade);
            entity.Navigation(item => item.Versions).UsePropertyAccessMode(PropertyAccessMode.Field);
            entity.HasIndex(item => new { item.LibraryId, item.Type });
            entity.HasIndex(item => item.OriginContentId);
            entity.Property(item => item.Classification).HasColumnType("jsonb").IsRequired()
                .HasDefaultValueSql(ClassificationJson.EmptySql)
                .HasConversion(value => ClassificationJson.Write(value), json => ClassificationJson.Read(json),
                    new ValueComparer<ContentClassification>((a, b) => ClassificationJson.Write(a!) == ClassificationJson.Write(b!),
                        value => ClassificationJson.Write(value).GetHashCode(), value => ClassificationJson.Read(ClassificationJson.Write(value))));
            entity.HasIndex(item => new { item.LessonId, item.TopicId });
            entity.HasIndex(item => new { item.Grade, item.Difficulty });
            entity.HasIndex(item => item.PrimaryOutcomeId);
            entity.HasIndex(item => item.OutcomeIds).HasMethod("gin");
        });

        modelBuilder.Entity<ContentVersion>(entity =>
        {
            entity.ToTable("versions");
            entity.HasKey(version => version.Id);
            entity.Property(version => version.Id).ValueGeneratedNever();
            entity.Property(version => version.Body).HasColumnType("jsonb").IsRequired();
            entity.Property(version => version.ContentHash).HasMaxLength(64).IsFixedLength().IsRequired();
            entity.Property(version => version.Status).HasConversion<string>().HasMaxLength(20);
            entity.Property(version => version.ReviewNote).HasMaxLength(ContentVersion.MaxReviewNoteLength);
            entity.HasIndex(version => new { version.ContentItemId, version.VersionNo }).IsUnique();
            entity.HasIndex(version => version.ContentItemId, "ux_versions_one_open").IsUnique().HasFilter(OpenVersionFilter);
            entity.HasIndex(version => version.ContentHash);
        });

        modelBuilder.Entity<ContentAsset>(entity =>
        {
            entity.ToTable("assets", table => table.HasCheckConstraint("ck_asset_size", "\"SizeBytes\" > 0"));
            entity.HasKey(asset => asset.Id);
            entity.Property(asset => asset.Id).ValueGeneratedNever();
            entity.Property(asset => asset.Sha256).HasMaxLength(64).IsFixedLength().IsRequired();
            entity.Property(asset => asset.MediaType).HasMaxLength(100).IsRequired();
            entity.Property(asset => asset.OriginalName).HasMaxLength(ContentAsset.MaxNameLength).IsRequired();
            entity.Ignore(asset => asset.StorageKey);
            entity.HasIndex(asset => new { asset.LibraryId, asset.Sha256 }).IsUnique();
            entity.HasIndex(asset => new { asset.LibraryId, asset.CreatedAt });
            entity.HasOne<ContentLibrary>().WithMany().HasForeignKey(asset => asset.LibraryId).OnDelete(DeleteBehavior.Restrict);
        });

        // ADR-002 F2: test and mock-exam templates; sections are a small JSON list.
        modelBuilder.Entity<AssessmentTemplate>(entity =>
        {
            entity.ToTable("templates", table => table.HasCheckConstraint("ck_template_penalty", "\"WrongPenalty\" >= 0 AND \"WrongPenalty\" <= 1"));
            entity.HasKey(template => template.Id);
            entity.Property(template => template.Id).ValueGeneratedNever();
            entity.Property(template => template.Code).HasMaxLength(AssessmentTemplate.MaxCodeLength).IsRequired();
            entity.Property(template => template.Name).HasMaxLength(AssessmentTemplate.MaxNameLength).IsRequired();
            entity.Property(template => template.ExamCode).HasMaxLength(20);
            entity.Property(template => template.Sections).HasColumnType("jsonb").HasConversion(
                sections => System.Text.Json.JsonSerializer.Serialize(sections, (System.Text.Json.JsonSerializerOptions?)null),
                json => System.Text.Json.JsonSerializer.Deserialize<List<TemplateSection>>(json, (System.Text.Json.JsonSerializerOptions?)null) ?? new List<TemplateSection>(),
                new Microsoft.EntityFrameworkCore.ChangeTracking.ValueComparer<IReadOnlyList<TemplateSection>>(
                    (a, b) => a!.SequenceEqual(b!), list => list.Aggregate(0, (hash, s) => HashCode.Combine(hash, s.GetHashCode())), list => list.ToList()));
            entity.Ignore(template => template.QuestionCount);
            entity.HasIndex(template => template.Code).IsUnique();
        });

        // ADR-002 F3: the content worker's video jobs (one per uploaded video).
        modelBuilder.Entity<MediaJob>(entity =>
        {
            entity.ToTable("media_jobs");
            entity.HasKey(job => job.Id);
            entity.Property(job => job.Id).ValueGeneratedNever();
            entity.Property(job => job.Status).HasConversion<string>().HasMaxLength(20);
            entity.Property(job => job.Error).HasMaxLength(MediaJob.MaxErrorLength);
            entity.Property(job => job.Renditions).HasMaxLength(100);
            entity.HasIndex(job => job.AssetId).IsUnique();
            entity.HasIndex(job => new { job.Status, job.CreatedAt });
            entity.HasOne<ContentAsset>().WithMany().HasForeignKey(job => job.AssetId).OnDelete(DeleteBehavior.Cascade);
        });

        // ADR-002 F4: unpacked activity packages (one per ZIP asset).
        modelBuilder.Entity<ContentPackage>(entity =>
        {
            entity.ToTable("packages");
            entity.HasKey(package => package.AssetId);
            entity.Property(package => package.AssetId).ValueGeneratedNever();
            entity.Property(package => package.Kind).HasConversion<string>().HasMaxLength(10);
            entity.Property(package => package.EntryFile).HasMaxLength(PackageRules.MaxPathLength).IsRequired();
            entity.Property(package => package.MainLibrary).HasMaxLength(100);
            entity.Property(package => package.Title).HasMaxLength(200);
            entity.HasOne<ContentAsset>().WithOne().HasForeignKey<ContentPackage>(package => package.AssetId).OnDelete(DeleteBehavior.Cascade);
        });

        // 11.12.2026: studio settings, one row; the system admin turns self-approval on or off in the panel.
        modelBuilder.Entity<ContentStudioSettings>(entity =>
        {
            entity.ToTable("studio_settings");
            entity.HasKey(settings => settings.Id);
            entity.Property(settings => settings.Id).ValueGeneratedNever();
            entity.HasData(new { Id = ContentStudioSettings.SingletonId, AllowSelfApproval = false });
        });

        // ADR-002 F5: item statistics per published question version.
        modelBuilder.Entity<ItemStatistic>(entity =>
        {
            entity.ToTable("item_statistics");
            entity.HasKey(stat => new { stat.ContentItemId, stat.VersionNo });
            entity.Property(stat => stat.ChoiceCounts).HasColumnType("jsonb").IsRequired();
            entity.Ignore(stat => stat.Difficulty);
            entity.Ignore(stat => stat.MeanSeconds);
            entity.HasOne<ContentItem>().WithMany().HasForeignKey(stat => stat.ContentItemId).OnDelete(DeleteBehavior.Cascade);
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

/// <summary>The classification as JSON in the items table (enums by name, so the column reads well in SQL).</summary>
public static class ClassificationJson
{
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }
    };

    public static string Write(ContentClassification value) => JsonSerializer.Serialize(value, Options);

    public static ContentClassification Read(string json)
    {
        var value = JsonSerializer.Deserialize<ContentClassification>(json, Options) ?? ContentClassification.Empty;
        return value with
        {
            ExamCodes = value.ExamCodes ?? [],
            Outcomes = value.Outcomes ?? [],
            Keywords = value.Keywords ?? []
        };
    }

    /// <summary>The column default for rows written before the column existed.</summary>
    public const string EmptySql = "'{}'::jsonb";
}
