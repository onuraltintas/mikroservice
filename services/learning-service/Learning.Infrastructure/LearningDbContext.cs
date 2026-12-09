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

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDefaultSchema(Schema);
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(LearningDbContext).Assembly);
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
