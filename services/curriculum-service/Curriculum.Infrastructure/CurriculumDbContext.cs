using Curriculum.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Curriculum.Infrastructure;

/// <summary>
/// The curriculum service's own database (schema "curriculum", ADR-003). The model is configured in
/// <see cref="CurriculumModel"/>.
/// </summary>
public sealed class CurriculumDbContext(DbContextOptions<CurriculumDbContext> options) : DbContext(options)
{
    public const string Schema = "curriculum";

    public DbSet<CurriculumExam> Exams => Set<CurriculumExam>();
    public DbSet<CurriculumVersion> Versions => Set<CurriculumVersion>();
    public DbSet<CurriculumLesson> Lessons => Set<CurriculumLesson>();
    public DbSet<CurriculumUnit> Units => Set<CurriculumUnit>();
    public DbSet<CurriculumTopic> Topics => Set<CurriculumTopic>();
    public DbSet<OfficialEdition> OfficialEditions => Set<OfficialEdition>();
    public DbSet<OfficialTopic> OfficialTopics => Set<OfficialTopic>();
    public DbSet<CurriculumOutcome> Outcomes => Set<CurriculumOutcome>();
    public DbSet<OutcomeSource> OutcomeSources => Set<OutcomeSource>();
    public DbSet<TopicOutcome> TopicOutcomes => Set<TopicOutcome>();
    public DbSet<YksScope> YksScopes => Set<YksScope>();
    public DbSet<EditionLessonBinding> EditionLessonBindings => Set<EditionLessonBinding>();
    public DbSet<CurriculumChangeSet> ChangeSets => Set<CurriculumChangeSet>();
    public DbSet<CurriculumExamSession> ExamSessions => Set<CurriculumExamSession>();
    public DbSet<OutcomeDurationEstimate> DurationEstimates => Set<OutcomeDurationEstimate>();
    public DbSet<TopicOutcomeShare> TopicOutcomeShares => Set<TopicOutcomeShare>();
    public DbSet<TargetUniversityProgram> TargetPrograms => Set<TargetUniversityProgram>();
    public DbSet<TargetSchool> TargetSchools => Set<TargetSchool>();
    public DbSet<ScoreModel> ScoreModels => Set<ScoreModel>();
    public DbSet<ScoreModelVersion> ScoreModelVersions => Set<ScoreModelVersion>();
    public DbSet<TargetAuditEntry> TargetAudit => Set<TargetAuditEntry>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDefaultSchema(Schema);
        CurriculumModel.Configure(modelBuilder);
    }
}

public static class CurriculumDatabase
{
    public const string HistoryTable = "__EFMigrationsHistory";

    public static DbContextOptionsBuilder UseCurriculumDatabase(this DbContextOptionsBuilder options, string connectionString) =>
        options.UseNpgsql(connectionString, npgsql => npgsql.MigrationsHistoryTable(HistoryTable, CurriculumDbContext.Schema));

    public static DbContextOptionsBuilder<CurriculumDbContext> UseCurriculumDatabase(this DbContextOptionsBuilder<CurriculumDbContext> options, string connectionString)
    {
        ((DbContextOptionsBuilder)options).UseCurriculumDatabase(connectionString);
        return options;
    }
}

/// <summary>Lets the EF tools build the model without the web host (migrations and the CI drift check).</summary>
public sealed class CurriculumDbContextFactory : IDesignTimeDbContextFactory<CurriculumDbContext>
{
    public CurriculumDbContext CreateDbContext(string[] args)
    {
        var connectionString = Environment.GetEnvironmentVariable("CURRICULUM_CONNECTION_STRING")
            ?? "Host=127.0.0.1;Database=curriculum_design;Username=curriculum;Password=design-time-only";
        return new CurriculumDbContext(new DbContextOptionsBuilder<CurriculumDbContext>().UseCurriculumDatabase(connectionString).Options);
    }
}
