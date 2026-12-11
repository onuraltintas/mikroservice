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
    public DbSet<StudyRecord> StudyRecords => Set<StudyRecord>();
    public DbSet<TopicProgress> TopicProgress => Set<TopicProgress>();
    public DbSet<TestSession> TestSessions => Set<TestSession>();
    public DbSet<TestAnswer> TestAnswers => Set<TestAnswer>();
    public DbSet<Favorite> Favorites => Set<Favorite>();
    public DbSet<ContentReport> Reports => Set<ContentReport>();
    public DbSet<TeacherItemAnswer> TeacherAnswers => Set<TeacherItemAnswer>();
    public DbSet<TutorConsent> TutorConsents => Set<TutorConsent>();
    public DbSet<StudyGoal> Goals => Set<StudyGoal>();
    public DbSet<TutorConversation> TutorConversations => Set<TutorConversation>();
    public DbSet<StudyNote> Notes => Set<StudyNote>();
    public DbSet<ContentRating> Ratings => Set<ContentRating>();
    public DbSet<LearningClass> Classes => Set<LearningClass>();
    public DbSet<ClassMember> ClassMembers => Set<ClassMember>();
    public DbSet<Assignment> Assignments => Set<Assignment>();
    public DbSet<AssignmentItem> AssignmentItems => Set<AssignmentItem>();
    public DbSet<AssignmentRecipient> AssignmentRecipients => Set<AssignmentRecipient>();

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

        modelBuilder.Entity<StudyRecord>(entity =>
        {
            entity.ToTable("study_records");
            entity.HasKey(item => item.Id);
            entity.Property(item => item.Id).ValueGeneratedNever();
            entity.HasIndex(item => new { item.StudentId, item.PackageItemId }).IsUnique();
            entity.HasIndex(item => new { item.StudentId, item.TopicId });
        });

        modelBuilder.Entity<TopicProgress>(entity =>
        {
            entity.ToTable("topic_progress");
            entity.HasKey(item => item.Id);
            entity.Property(item => item.Id).ValueGeneratedNever();
            entity.Property(item => item.Status).HasConversion<string>().HasMaxLength(20);
            entity.HasIndex(item => new { item.StudentId, item.TopicId }).IsUnique();
            entity.HasIndex(item => new { item.StudentId, item.LessonId });
        });

        modelBuilder.Entity<TestSession>(entity =>
        {
            entity.ToTable("test_sessions");
            entity.HasKey(item => item.Id);
            entity.Property(item => item.Id).ValueGeneratedNever();
            entity.Property(item => item.Kind).HasConversion<string>().HasMaxLength(20);
            entity.Property(item => item.Status).HasConversion<string>().HasMaxLength(20);
            entity.Ignore(item => item.Percent);
            entity.Ignore(item => item.Net);
            entity.HasIndex(item => new { item.StudentId, item.PackageItemId, item.Status });
            entity.HasIndex(item => new { item.StudentId, item.SubmittedAt });
            entity.HasIndex(item => new { item.AssignmentId, item.StudentId });
            entity.HasMany(item => item.Answers).WithOne().HasForeignKey(item => item.SessionId).OnDelete(DeleteBehavior.Cascade);
            entity.Navigation(item => item.Answers).UsePropertyAccessMode(PropertyAccessMode.Field).HasField("_answers");
        });

        modelBuilder.Entity<TestAnswer>(entity =>
        {
            entity.ToTable("test_answers");
            entity.HasKey(item => item.Id);
            entity.Property(item => item.Id).ValueGeneratedNever();
            entity.Property(item => item.ResponseJson).HasColumnType("jsonb");
            entity.Property(item => item.Outcome).HasConversion<string>().HasMaxLength(20);
            entity.HasIndex(item => new { item.SessionId, item.Index }).IsUnique();
            entity.HasIndex(item => item.ContentId);
        });

        modelBuilder.Entity<StudyGoal>(entity =>
        {
            entity.ToTable("study_goals");
            entity.HasKey(item => item.StudentId);
            entity.Property(item => item.Stage).HasMaxLength(20).IsRequired();
        });

        modelBuilder.Entity<TutorConsent>(entity =>
        {
            entity.ToTable("tutor_consents");
            entity.HasKey(item => item.StudentId);
            entity.Property(item => item.Version).HasMaxLength(40).IsRequired();
        });

        modelBuilder.Entity<TutorConversation>(entity =>
        {
            entity.ToTable("tutor_conversations");
            entity.HasKey(item => item.Id);
            entity.Property(item => item.Id).ValueGeneratedNever();
            entity.HasIndex(item => new { item.StudentId, item.StartedAt });
        });

        modelBuilder.Entity<ContentReport>(entity =>
        {
            entity.ToTable("content_reports");
            entity.HasKey(item => item.Id);
            entity.Property(item => item.Id).ValueGeneratedNever();
            entity.Property(item => item.Reason).HasMaxLength(60).IsRequired();
            entity.Property(item => item.Note).HasMaxLength(ContentReport.MaxNoteLength);
            entity.Property(item => item.Resolution).HasMaxLength(ContentReport.MaxNoteLength);
            entity.Property(item => item.Status).HasConversion<string>().HasMaxLength(10);
            entity.HasIndex(item => new { item.Status, item.CreatedAt });
            entity.HasIndex(item => new { item.StudentId, item.ContentId }).IsUnique().HasFilter("\"Status\" = 'Open'");
        });

        modelBuilder.Entity<TeacherItemAnswer>(entity =>
        {
            entity.ToTable("teacher_item_answers");
            entity.HasKey(item => item.Id);
            entity.Property(item => item.Id).ValueGeneratedNever();
            entity.Property(item => item.Title).HasMaxLength(200).IsRequired();
            entity.Property(item => item.Response).HasColumnType("jsonb").IsRequired();
            entity.Property(item => item.GradeNote).HasMaxLength(TeacherItemAnswer.MaxNoteLength);
            entity.Ignore(item => item.Correct);
            entity.HasIndex(item => new { item.StudentId, item.ContentId }).IsUnique();
            entity.HasIndex(item => new { item.TeacherId, item.AnsweredAt });
        });

        modelBuilder.Entity<Favorite>(entity =>
        {
            entity.ToTable("favorites");
            entity.HasKey(item => item.Id);
            entity.Property(item => item.Id).ValueGeneratedNever();
            entity.Property(item => item.Kind).HasConversion<string>().HasMaxLength(20);
            entity.HasIndex(item => new { item.StudentId, item.Kind, item.TargetId }).IsUnique();
        });

        modelBuilder.Entity<StudyNote>(entity =>
        {
            entity.ToTable("study_notes");
            entity.HasKey(item => item.Id);
            entity.Property(item => item.Id).ValueGeneratedNever();
            entity.Property(item => item.Text).HasMaxLength(StudyNote.MaxLength).IsRequired();
            entity.HasIndex(item => new { item.StudentId, item.PackageItemId });
            entity.HasIndex(item => new { item.StudentId, item.TopicId });
        });

        modelBuilder.Entity<LearningClass>(entity =>
        {
            entity.ToTable("classes");
            entity.HasKey(item => item.Id);
            entity.Property(item => item.Id).ValueGeneratedNever();
            entity.Property(item => item.OwnerProduct).HasMaxLength(40).IsRequired();
            entity.Property(item => item.Name).HasMaxLength(80).IsRequired();
            entity.Property(item => item.Code).HasMaxLength(12).IsRequired();
            entity.HasIndex(item => item.Code).IsUnique();
            entity.HasIndex(item => item.OwnerId);
        });

        modelBuilder.Entity<ClassMember>(entity =>
        {
            entity.ToTable("class_members");
            entity.HasKey(item => item.Id);
            entity.Property(item => item.Id).ValueGeneratedNever();
            entity.Property(item => item.DisplayName).HasMaxLength(120).IsRequired();
            entity.HasIndex(item => new { item.ClassId, item.StudentId }).IsUnique();
            entity.HasIndex(item => item.StudentId);
            entity.HasOne<LearningClass>().WithMany().HasForeignKey(item => item.ClassId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<Assignment>(entity =>
        {
            entity.ToTable("assignments");
            entity.HasKey(item => item.Id);
            entity.Property(item => item.Id).ValueGeneratedNever();
            entity.Property(item => item.Title).HasMaxLength(150).IsRequired();
            entity.Property(item => item.Instructions).HasMaxLength(4_000);
            entity.Property(item => item.Status).HasConversion<string>().HasMaxLength(20);
            entity.HasIndex(item => new { item.ClassId, item.Status });
            entity.HasIndex(item => item.OwnerId);
            entity.HasOne<LearningClass>().WithMany().HasForeignKey(item => item.ClassId).OnDelete(DeleteBehavior.Cascade);
            entity.HasMany(item => item.Items).WithOne().HasForeignKey(item => item.AssignmentId).OnDelete(DeleteBehavior.Cascade);
            entity.Navigation(item => item.Items).UsePropertyAccessMode(PropertyAccessMode.Field).HasField("_items");
        });

        modelBuilder.Entity<AssignmentItem>(entity =>
        {
            entity.ToTable("assignment_items");
            entity.HasKey(item => item.Id);
            entity.Property(item => item.Id).ValueGeneratedNever();
            entity.Property(item => item.ContentType).HasMaxLength(40).IsRequired();
            entity.Property(item => item.Title).HasMaxLength(300).IsRequired();
            entity.Property(item => item.Role).HasConversion<string>().HasMaxLength(30);
            entity.Ignore(item => item.IsTest);
            entity.HasIndex(item => new { item.AssignmentId, item.PackageItemId }).IsUnique();
            entity.HasIndex(item => item.PackageItemId);
        });

        modelBuilder.Entity<AssignmentRecipient>(entity =>
        {
            entity.ToTable("assignment_recipients");
            entity.HasKey(item => item.Id);
            entity.Property(item => item.Id).ValueGeneratedNever();
            entity.Property(item => item.Status).HasConversion<string>().HasMaxLength(20);
            entity.Property(item => item.TeacherNote).HasMaxLength(2_000);
            entity.Ignore(item => item.Percent);
            entity.HasIndex(item => new { item.AssignmentId, item.StudentId }).IsUnique();
            entity.HasIndex(item => item.StudentId);
            entity.HasOne<Assignment>().WithMany().HasForeignKey(item => item.AssignmentId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<ContentRating>(entity =>
        {
            entity.ToTable("content_ratings");
            entity.HasKey(item => item.Id);
            entity.Property(item => item.Id).ValueGeneratedNever();
            entity.HasIndex(item => new { item.StudentId, item.ContentId }).IsUnique();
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
