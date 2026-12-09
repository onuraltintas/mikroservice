using Ai.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Ai.Infrastructure;

/// <summary>
/// The AI service's own database (schema "ai", ADR-005): providers and their models, uses with their numbered
/// prompts, and the usage ledger. No prompt or answer text is stored here in A1.
/// </summary>
public sealed class AiDbContext(DbContextOptions<AiDbContext> options) : DbContext(options)
{
    public const string Schema = "ai";

    public DbSet<AiProvider> Providers => Set<AiProvider>();
    public DbSet<AiModel> Models => Set<AiModel>();
    public DbSet<AiUse> Uses => Set<AiUse>();
    public DbSet<AiPromptVersion> Prompts => Set<AiPromptVersion>();
    public DbSet<AiUsageRecord> Usage => Set<AiUsageRecord>();
    public DbSet<AiJob> Jobs => Set<AiJob>();
    public DbSet<AiSettings> Settings => Set<AiSettings>();
    public DbSet<AiEvalCase> EvalCases => Set<AiEvalCase>();
    public DbSet<AiEvalRun> EvalRuns => Set<AiEvalRun>();
    public DbSet<AiConversation> Conversations => Set<AiConversation>();
    public DbSet<AiConversationMessage> ConversationMessages => Set<AiConversationMessage>();
    public DbSet<AiAlert> Alerts => Set<AiAlert>();
    public DbSet<AiAccessLogEntry> AccessLog => Set<AiAccessLogEntry>();
    public DbSet<AiInstitutionSetting> InstitutionSettings => Set<AiInstitutionSetting>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDefaultSchema(Schema);

        modelBuilder.Entity<AiProvider>(entity =>
        {
            entity.ToTable("providers");
            entity.HasKey(item => item.Id);
            // Ids are made in the domain.
            entity.Property(item => item.Id).ValueGeneratedNever();
            entity.Property(item => item.Name).HasMaxLength(AiProvider.MaxNameLength).IsRequired();
            entity.Property(item => item.Kind).HasConversion<string>().HasMaxLength(30);
            entity.Property(item => item.Hosting).HasConversion<string>().HasMaxLength(20);
            entity.Property(item => item.BaseUrl).HasMaxLength(AiProvider.MaxUrlLength).IsRequired();
            entity.Property(item => item.ApiKeyCipher).HasMaxLength(2000);
            entity.Ignore(item => item.HasApiKey);
            entity.HasIndex(item => item.Name).IsUnique();
        });

        modelBuilder.Entity<AiModel>(entity =>
        {
            entity.ToTable("models");
            entity.HasKey(item => item.Id);
            entity.Property(item => item.Id).ValueGeneratedNever();
            entity.Property(item => item.Name).HasMaxLength(AiModel.MaxNameLength).IsRequired();
            entity.Property(item => item.ModelId).HasMaxLength(AiModel.MaxModelIdLength).IsRequired();
            entity.Property(item => item.Json).HasConversion<string>().HasMaxLength(20);
            entity.Property(item => item.InputPricePerMillion).HasPrecision(18, 6);
            entity.Property(item => item.OutputPricePerMillion).HasPrecision(18, 6);
            entity.Property(item => item.CachedInputPricePerMillion).HasPrecision(18, 6);
            entity.Property(item => item.AllowedDataClasses).HasMaxLength(40).IsRequired();
            entity.Ignore(item => item.Capabilities);
            entity.Ignore(item => item.Prices);
            entity.Ignore(item => item.Allowed);
            entity.HasIndex(item => new { item.ProviderId, item.ModelId }).IsUnique();
            entity.HasOne<AiProvider>().WithMany().HasForeignKey(item => item.ProviderId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<AiUse>(entity =>
        {
            entity.ToTable("uses");
            entity.HasKey(item => item.Id);
            entity.Property(item => item.Id).ValueGeneratedNever();
            entity.Property(item => item.Key).HasMaxLength(AiUse.MaxKeyLength).IsRequired();
            entity.Property(item => item.Name).HasMaxLength(AiUse.MaxNameLength).IsRequired();
            entity.Property(item => item.OwnerService).HasMaxLength(60).IsRequired();
            entity.Property(item => item.DataClass).HasConversion<string>().HasMaxLength(10);
            entity.Property(item => item.DefaultRoute).HasConversion<string>().HasMaxLength(20);
            entity.Property(item => item.ModelOrder).HasMaxLength(400).IsRequired();
            entity.Property(item => item.RequiredOutputPaths).HasMaxLength(4000).IsRequired();
            entity.Property(item => item.OwnerOutputPaths).HasMaxLength(4000).IsRequired();
            entity.Ignore(item => item.Models);
            entity.Ignore(item => item.RequiredPaths);
            entity.Ignore(item => item.OwnerPaths);
            entity.Property(item => item.MonthlyApiBudget).HasPrecision(18, 6);
            entity.HasIndex(item => item.Key).IsUnique();
        });

        modelBuilder.Entity<AiPromptVersion>(entity =>
        {
            entity.Property(item => item.VariantsJson).IsRequired();
            entity.Ignore(item => item.Variants);
            entity.ToTable("prompt_versions");
            entity.HasKey(item => item.Id);
            entity.Property(item => item.Id).ValueGeneratedNever();
            entity.Property(item => item.SystemText).IsRequired();
            entity.Property(item => item.UserTemplate).IsRequired();
            entity.Property(item => item.Status).HasConversion<string>().HasMaxLength(20);
            entity.Property(item => item.Note).HasMaxLength(500);
            entity.HasIndex(item => new { item.UseId, item.Version }).IsUnique();
            // One published prompt per use at a time.
            entity.HasIndex(item => item.UseId).IsUnique().HasFilter("\"Status\" = 'Published'").HasDatabaseName("ux_prompt_versions_published");
            entity.HasOne<AiUse>().WithMany().HasForeignKey(item => item.UseId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<AiUsageRecord>(entity =>
        {
            entity.ToTable("usage_records");
            entity.HasKey(item => item.Id);
            entity.Property(item => item.Id).ValueGeneratedNever();
            entity.Property(item => item.CallerService).HasMaxLength(60).IsRequired();
            entity.Property(item => item.UseKey).HasMaxLength(AiUse.MaxKeyLength).IsRequired();
            entity.Property(item => item.ProviderName).HasMaxLength(AiProvider.MaxNameLength).IsRequired();
            entity.Property(item => item.ModelName).HasMaxLength(AiModel.MaxNameLength).IsRequired();
            entity.Property(item => item.Hosting).HasConversion<string>().HasMaxLength(20);
            entity.Property(item => item.DataClass).HasConversion<string>().HasMaxLength(10);
            entity.Property(item => item.Cost).HasPrecision(18, 6);
            entity.Property(item => item.Outcome).HasConversion<string>().HasMaxLength(20);
            entity.Property(item => item.ErrorCode).HasMaxLength(80);
            entity.Property(item => item.TraceId).HasMaxLength(64);
            entity.HasIndex(item => item.At);
            entity.HasIndex(item => new { item.UseKey, item.At });
        });

        modelBuilder.Entity<AiJob>(entity =>
        {
            entity.ToTable("jobs");
            entity.HasKey(item => item.Id);
            entity.Property(item => item.Id).ValueGeneratedNever();
            entity.Property(item => item.CallerService).HasMaxLength(60).IsRequired();
            entity.Property(item => item.UseKey).HasMaxLength(AiUse.MaxKeyLength).IsRequired();
            entity.Property(item => item.Priority).HasConversion<string>().HasMaxLength(10);
            entity.Property(item => item.Status).HasConversion<string>().HasMaxLength(20);
            entity.Property(item => item.RequestJson).IsRequired();
            entity.Property(item => item.ErrorCode).HasMaxLength(80);
            entity.Property(item => item.ErrorMessage).HasMaxLength(500);
            entity.Property(item => item.IdempotencyKey).HasMaxLength(AiJob.MaxIdempotencyKeyLength).IsRequired();
            entity.Property(item => item.CorrelationId).HasMaxLength(100);
            entity.Ignore(item => item.IsFinished);
            entity.HasIndex(item => new { item.CallerService, item.IdempotencyKey }).IsUnique();
            entity.HasIndex(item => new { item.Status, item.Priority, item.CreatedAt });
            entity.HasIndex(item => new { item.CallerService, item.FinishedAt });
        });

        modelBuilder.Entity<AiSettings>(entity =>
        {
            entity.ToTable("settings");
            entity.HasKey(item => item.Id);
            entity.Property(item => item.Id).ValueGeneratedNever();
            entity.Property(item => item.MonthlyApiBudget).HasPrecision(18, 6);
            entity.Property(item => item.AlertEmails).HasMaxLength(4000).IsRequired();
            entity.Property(item => item.SafeReply).HasMaxLength(1500).IsRequired();
            entity.Ignore(item => item.AlertEmailList);
            entity.Ignore(item => item.SafeReplyText);
        });

        // ----- A4: conversations -----
        modelBuilder.Entity<AiConversation>(entity =>
        {
            entity.ToTable("conversations");
            entity.HasKey(item => item.Id);
            entity.Property(item => item.Id).ValueGeneratedNever();
            entity.Property(item => item.CallerService).HasMaxLength(60).IsRequired();
            entity.Property(item => item.UseKey).HasMaxLength(AiUse.MaxKeyLength).IsRequired();
            entity.Ignore(item => item.Pseudonym);
            entity.HasIndex(item => item.SubjectUserId);
            entity.HasIndex(item => item.DeleteAfter);
            entity.HasIndex(item => item.LastMessageAt);
        });

        modelBuilder.Entity<AiConversationMessage>(entity =>
        {
            entity.ToTable("conversation_messages");
            entity.HasKey(item => item.Id);
            entity.Property(item => item.Id).ValueGeneratedNever();
            entity.Property(item => item.Role).HasConversion<string>().HasMaxLength(12);
            entity.Property(item => item.Text).IsRequired();
            entity.Property(item => item.MaskedText).IsRequired();
            entity.Property(item => item.ModelName).HasMaxLength(80);
            entity.Property(item => item.Hosting).HasConversion<string>().HasMaxLength(20);
            entity.Property(item => item.Categories).HasMaxLength(200);
            entity.HasIndex(item => new { item.ConversationId, item.Order }).IsUnique();
            // The words go with the conversation: one delete removes both.
            entity.HasOne<AiConversation>().WithMany().HasForeignKey(item => item.ConversationId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<AiAlert>(entity =>
        {
            entity.ToTable("alerts");
            entity.HasKey(item => item.Id);
            entity.Property(item => item.Id).ValueGeneratedNever();
            entity.Property(item => item.Kind).HasConversion<string>().HasMaxLength(20);
            entity.Property(item => item.Summary).HasMaxLength(300).IsRequired();
            entity.Property(item => item.ReviewNote).HasMaxLength(500);
            entity.Ignore(item => item.Open);
            entity.HasIndex(item => item.At);
        });

        modelBuilder.Entity<AiAccessLogEntry>(entity =>
        {
            entity.ToTable("access_log");
            entity.HasKey(item => item.Id);
            entity.Property(item => item.Id).ValueGeneratedNever();
            entity.Property(item => item.Role).HasMaxLength(10).IsRequired();
            entity.Property(item => item.Action).HasMaxLength(40).IsRequired();
            entity.Property(item => item.Target).HasMaxLength(200);
            entity.Property(item => item.Reason).HasMaxLength(500);
            entity.HasIndex(item => item.At);
        });

        modelBuilder.Entity<AiInstitutionSetting>(entity =>
        {
            entity.ToTable("institution_settings");
            entity.HasKey(item => item.InstitutionId);
            entity.Property(item => item.InstitutionId).ValueGeneratedNever();
            entity.Property(item => item.Name).HasMaxLength(200).IsRequired();
        });

        modelBuilder.Entity<AiEvalCase>(entity =>
        {
            entity.ToTable("eval_cases");
            entity.HasKey(item => item.Id);
            entity.Property(item => item.Id).ValueGeneratedNever();
            entity.Property(item => item.Name).HasMaxLength(AiEvalCase.MaxNameLength).IsRequired();
            entity.Property(item => item.VariablesJson).IsRequired();
            entity.Property(item => item.MustContain).HasMaxLength(AiEvalCase.MaxListLength).IsRequired();
            entity.Property(item => item.MustNotContain).HasMaxLength(AiEvalCase.MaxListLength).IsRequired();
            entity.HasIndex(item => item.UseId);
            entity.HasOne<AiUse>().WithMany().HasForeignKey(item => item.UseId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<AiEvalRun>(entity =>
        {
            entity.ToTable("eval_runs");
            entity.HasKey(item => item.Id);
            entity.Property(item => item.Id).ValueGeneratedNever();
            entity.Property(item => item.PromptHash).HasMaxLength(64).IsRequired();
            entity.Property(item => item.ModelName).HasMaxLength(80).IsRequired();
            entity.Property(item => item.DetailsJson).IsRequired();
            entity.Ignore(item => item.AllPassed);
            entity.HasIndex(item => new { item.UseId, item.PromptVersion, item.At });
            entity.HasOne<AiUse>().WithMany().HasForeignKey(item => item.UseId).OnDelete(DeleteBehavior.Restrict);
        });
    }
}

public static class AiDatabase
{
    public const string HistoryTable = "__EFMigrationsHistory";

    public static DbContextOptionsBuilder UseAiDatabase(this DbContextOptionsBuilder options, string connectionString) =>
        options.UseNpgsql(connectionString, npgsql => npgsql.MigrationsHistoryTable(HistoryTable, AiDbContext.Schema));

    public static DbContextOptionsBuilder<AiDbContext> UseAiDatabase(this DbContextOptionsBuilder<AiDbContext> options, string connectionString)
    {
        ((DbContextOptionsBuilder)options).UseAiDatabase(connectionString);
        return options;
    }
}

/// <summary>Lets the EF tools build the model without the web host (migrations and the CI drift check).</summary>
public sealed class AiDbContextFactory : IDesignTimeDbContextFactory<AiDbContext>
{
    public AiDbContext CreateDbContext(string[] args)
    {
        var connectionString = Environment.GetEnvironmentVariable("AI_CONNECTION_STRING")
            ?? "Host=127.0.0.1;Database=ai_design;Username=ai;Password=design-time-only";
        return new AiDbContext(new DbContextOptionsBuilder<AiDbContext>().UseAiDatabase(connectionString).Options);
    }
}
