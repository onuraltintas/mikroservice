using Microsoft.EntityFrameworkCore;
using Notification.Domain.Entities;

using Notification.Application.Interfaces;
using MassTransit;
using EduPlatform.Shared.Infrastructure.Middleware;

namespace Notification.Infrastructure.Persistence;

public class NotificationDbContext : DbContext, INotificationDbContext
{
    public NotificationDbContext(DbContextOptions<NotificationDbContext> options) : base(options)
    {
    }

    public DbSet<NotificationItem> Notifications => Set<NotificationItem>();
    public DbSet<EmailTemplate> EmailTemplates => Set<EmailTemplate>();
    public DbSet<EmailDelivery> EmailDeliveries => Set<EmailDelivery>();
    public DbSet<SupportRequest> SupportRequests => Set<SupportRequest>();
    public DbSet<SupportForwardDelivery> SupportForwardDeliveries => Set<SupportForwardDelivery>();
    public DbSet<AdminAuditRecord> AdminAuditRecords => Set<AdminAuditRecord>();
    public DbSet<NotificationErasureExecutionReceipt> ErasureExecutions => Set<NotificationErasureExecutionReceipt>();
    public DbSet<NotificationErasedRecipient> ErasedRecipients => Set<NotificationErasedRecipient>();
    public DbSet<NotificationPreference> NotificationPreferences => Set<NotificationPreference>();
    public DbSet<TextMessageDelivery> TextMessageDeliveries => Set<TextMessageDelivery>();
    public DbSet<CommercialMessageConsent> CommercialMessageConsents => Set<CommercialMessageConsent>();
    public DbSet<TextMessagingSettings> TextMessagingSettings => Set<TextMessagingSettings>();
    public DbSet<PushApp> PushApps => Set<PushApp>();
    public DbSet<PushDevice> PushDevices => Set<PushDevice>();
    public DbSet<PushDelivery> PushDeliveries => Set<PushDelivery>();
    public DbSet<PendingContactDelivery> PendingContactDeliveries => Set<PendingContactDelivery>();

    public Task<Microsoft.EntityFrameworkCore.Storage.IDbContextTransaction> BeginTransactionAsync(
        CancellationToken cancellationToken)
        => Database.BeginTransactionAsync(cancellationToken);

    public async Task<bool> LockAndCheckErasedRecipientAsync(Guid userId, CancellationToken cancellationToken)
    {
        if (userId == Guid.Empty) throw new ArgumentException("Recipient is required.");
        if (Database.IsRelational())
        {
            if (Database.CurrentTransaction is null) throw new InvalidOperationException("A recipient transaction is required.");
            var key = $"notification-recipient:{userId:N}";
            await Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock(hashtextextended({key}, 0))", cancellationToken);
        }
        return await ErasedRecipients.AnyAsync(x => x.UserId == userId, cancellationToken);
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        ConfigureAdminAudit(modelBuilder);
        modelBuilder.Entity<NotificationErasedRecipient>(entity =>
        {
            entity.ToTable("PrivacyErasedRecipients");
            entity.HasKey(x => x.UserId);
        });
        modelBuilder.Entity<NotificationErasureExecutionReceipt>(entity =>
        {
            entity.ToTable("PrivacyErasureExecutions");
            entity.HasKey(item => item.Id);
            entity.HasIndex(item => item.RequestId).IsUnique();
            entity.HasIndex(item => item.CompletedAt);
        });

        // Notification Item
        modelBuilder.Entity<NotificationItem>().HasKey(x => x.Id);
        modelBuilder.Entity<NotificationItem>().Property(x => x.UserId).IsRequired();
        modelBuilder.Entity<NotificationItem>()
            .HasIndex(x => new { x.UserId, x.CreatedAt, x.Id });
        modelBuilder.Entity<NotificationItem>(entity =>
        {
            entity.Property(x => x.App).HasMaxLength(40);
            entity.Property(x => x.Scope).HasMaxLength(80);
            entity.Property(x => x.Category).HasMaxLength(40);
            entity.Property(x => x.Link).HasMaxLength(500);
            entity.HasIndex(x => new { x.UserId, x.App, x.CreatedAt });
            entity.HasIndex(x => new { x.App, x.GroupId }).HasFilter("\"GroupId\" IS NOT NULL");
        });

        // Roadmap O8: per-category channel choices; a missing row means the category defaults.
        modelBuilder.Entity<NotificationPreference>(entity =>
        {
            entity.ToTable("NotificationPreferences");
            entity.HasKey(x => new { x.UserId, x.Category });
            entity.Property(x => x.Category).HasMaxLength(40);
        });
        // Roadmap O9: SMS / WhatsApp outbox and commercial-message consent (İYS).
        modelBuilder.Entity<TextMessageDelivery>(entity =>
        {
            entity.ToTable("TextMessageDeliveries");
            entity.HasKey(x => x.Id);
            entity.HasIndex(x => new { x.MessageId, x.Channel }).IsUnique();
            entity.HasIndex(x => new { x.Status, x.CreatedAt });
            entity.HasIndex(x => x.SubjectUserId);
            entity.Property(x => x.Channel).HasMaxLength(20);
            entity.Property(x => x.ConsumerType).HasMaxLength(200);
            entity.Property(x => x.Recipient).HasMaxLength(32);
            entity.Property(x => x.Body).HasMaxLength(320);
            entity.Property(x => x.Provider).HasMaxLength(40);
            entity.Property(x => x.LastError).HasMaxLength(500);
            entity.Property(x => x.ProviderMessageId).HasMaxLength(64);
            entity.HasIndex(x => new { x.Status, x.NextAttemptAt });
        });
        modelBuilder.Entity<PushApp>(entity =>
        {
            entity.ToTable("PushApps");
            entity.HasKey(x => x.Key);
            entity.Property(x => x.Key).HasMaxLength(40);
            entity.Property(x => x.Name).HasMaxLength(100);
            entity.Property(x => x.ProjectId).HasMaxLength(100);
            entity.Property(x => x.ClientEmail).HasMaxLength(200);
            entity.Property(x => x.ProtectedPrivateKey).HasMaxLength(8000);
            entity.Property(x => x.MinimumAndroidVersion).HasMaxLength(20);
            entity.Property(x => x.MinimumIosVersion).HasMaxLength(20);
        });
        modelBuilder.Entity<PushDevice>(entity =>
        {
            entity.ToTable("PushDevices");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.App).HasMaxLength(40);
            entity.Property(x => x.Token).HasMaxLength(512);
            entity.Property(x => x.DeviceName).HasMaxLength(100);
            entity.HasIndex(x => new { x.App, x.Token }).IsUnique();
            entity.HasIndex(x => new { x.UserId, x.App, x.IsActive });
        });
        modelBuilder.Entity<PushDelivery>(entity =>
        {
            entity.ToTable("PushDeliveries");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.App).HasMaxLength(40);
            entity.Property(x => x.Title).HasMaxLength(200);
            entity.Property(x => x.Body).HasMaxLength(1000);
            entity.Property(x => x.DataJson).HasMaxLength(2000);
            entity.Property(x => x.LastError).HasMaxLength(500);
            entity.HasIndex(x => new { x.PushId, x.UserId }).IsUnique();
            entity.HasIndex(x => new { x.Status, x.NextAttemptAt });
            entity.HasIndex(x => x.UserId);
        });
        modelBuilder.Entity<TextMessagingSettings>(entity =>
        {
            entity.ToTable("TextMessagingSettings");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Id).ValueGeneratedNever();
            entity.Property(x => x.Provider).HasMaxLength(40);
            entity.Property(x => x.UserCode).HasMaxLength(40);
            entity.Property(x => x.ProtectedPassword).HasMaxLength(2000);
            entity.Property(x => x.SenderName).HasMaxLength(20);
        });
        modelBuilder.Entity<PendingContactDelivery>(entity =>
        {
            entity.ToTable("PendingContactDeliveries");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Id).ValueGeneratedNever();
            entity.HasIndex(x => x.NextAttemptAt);
            entity.HasIndex(x => x.UserId);
            entity.Property(x => x.Channel).HasMaxLength(10);
            entity.Property(x => x.Type).HasMaxLength(100);
            entity.Property(x => x.Title).HasMaxLength(500);
            entity.Property(x => x.Message).HasMaxLength(4000);
            entity.Property(x => x.LastError).HasMaxLength(500);
        });

        modelBuilder.Entity<CommercialMessageConsent>(entity =>
        {
            entity.ToTable("CommercialMessageConsents");
            entity.HasKey(x => new { x.UserId, x.Channel });
            entity.Property(x => x.Channel).HasMaxLength(10);
            entity.Property(x => x.Source).HasMaxLength(40);
            entity.Property(x => x.IysStatus).HasMaxLength(20);
        });

        // Email Template
        modelBuilder.Entity<EmailTemplate>().HasKey(x => x.Id);
        modelBuilder.Entity<EmailTemplate>().HasIndex(x => x.TemplateName).IsUnique();

        modelBuilder.Entity<EmailDelivery>().HasKey(x => x.Id);
        modelBuilder.Entity<EmailDelivery>().Property(x => x.SenderName).HasMaxLength(120);
        modelBuilder.Entity<EmailDelivery>().Property(x => x.ReplyTo).HasMaxLength(320);
        modelBuilder.Entity<EmailDelivery>().Property(x => x.UnsubscribeUrl).HasMaxLength(1000);
        modelBuilder.Entity<EmailDelivery>()
            .HasIndex(x => new { x.MessageId, x.ConsumerType })
            .IsUnique();
        modelBuilder.Entity<EmailDelivery>()
            .HasIndex(x => new { x.Status, x.NextAttemptAt, x.CreatedAt });
        modelBuilder.Entity<EmailDelivery>()
            .HasIndex(x => new { x.Status, x.LeaseUntil, x.CreatedAt });
        modelBuilder.Entity<EmailDelivery>().Property(x => x.ConsumerType).HasMaxLength(200);
        modelBuilder.Entity<EmailDelivery>().HasIndex(x => x.SubjectUserId);
        modelBuilder.Entity<EmailDelivery>().Property(x => x.Recipient).HasMaxLength(320);
        modelBuilder.Entity<EmailDelivery>().Property(x => x.Subject).HasMaxLength(998);
        modelBuilder.Entity<EmailDelivery>().Property(x => x.LeaseToken).IsConcurrencyToken();

        // Support Request
        modelBuilder.Entity<SupportRequest>().HasKey(x => x.Id);
        modelBuilder.Entity<SupportRequest>().Property(x => x.IdempotencyKey).HasMaxLength(128);
        modelBuilder.Entity<SupportRequest>().HasIndex(x => x.SubjectUserId);
        modelBuilder.Entity<SupportRequest>()
            .HasIndex(x => new { x.Email, x.IdempotencyKey })
            .IsUnique();

        modelBuilder.Entity<SupportForwardDelivery>().HasKey(x => x.Id);
        modelBuilder.Entity<SupportForwardDelivery>()
            .HasIndex(x => x.SupportRequestId)
            .IsUnique();
        modelBuilder.Entity<SupportForwardDelivery>()
            .HasIndex(x => new { x.Status, x.NextAttemptAt, x.CreatedAt });
        modelBuilder.Entity<SupportForwardDelivery>()
            .HasIndex(x => new { x.Status, x.LeaseUntil, x.CreatedAt });
        modelBuilder.Entity<SupportForwardDelivery>()
            .Property(x => x.LeaseToken)
            .IsConcurrencyToken();

        // Seed data is now handled by NotificationDbContextSeeder via external files.
        // See: Infrastructure/Seed/seeds.json

        // MassTransit Outbox Pattern
        modelBuilder.AddInboxStateEntity();
        modelBuilder.AddOutboxMessageEntity();
        modelBuilder.AddOutboxStateEntity();
    }

    private static void ConfigureAdminAudit(ModelBuilder modelBuilder)
    {
        var audit = modelBuilder.Entity<AdminAuditRecord>();
        audit.ToTable("AdminAuditRecords");
        audit.HasKey(record => record.Id);
        audit.Property(record => record.ServiceName).HasMaxLength(150);
        audit.Property(record => record.ActorUserId).HasMaxLength(100);
        audit.Property(record => record.ActorRoles).HasMaxLength(500);
        audit.Property(record => record.TenantId).HasMaxLength(100);
        audit.Property(record => record.HttpMethod).HasMaxLength(10);
        audit.Property(record => record.Path).HasMaxLength(500);
        audit.Property(record => record.CorrelationId).HasMaxLength(100);
        audit.Property(record => record.ClientIp).HasMaxLength(64);
        audit.Property(record => record.UserAgent).HasMaxLength(256);
        audit.Property(record => record.Action).HasMaxLength(32);
        audit.Property(record => record.ResourceType).HasMaxLength(100);
        audit.Property(record => record.ResourceId).HasMaxLength(100);
        audit.Property(record => record.ChangedFieldsJson).HasMaxLength(2_000);
        audit.HasIndex(record => new { record.OccurredAt, record.Id });
        audit.HasIndex(record => new { record.ActorUserId, record.OccurredAt });
        audit.HasIndex(record => new { record.ResourceType, record.ResourceId, record.OccurredAt });
    }

    public override Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
        => SaveChangesAsync(true, cancellationToken);

    public override Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
    {
        ValidateImmutableRecords();
        return base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
    }

    public override int SaveChanges() => SaveChanges(true);

    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        ValidateImmutableRecords();
        return base.SaveChanges(acceptAllChangesOnSuccess);
    }

    private void ValidateImmutableRecords()
    {
        if (ChangeTracker.Entries<NotificationErasedRecipient>().Any(x => x.State is EntityState.Modified or EntityState.Deleted))
            throw new InvalidOperationException("Erased recipient guards are immutable.");
        if (ChangeTracker.Entries<AdminAuditRecord>()
            .Any(entry => entry.State is EntityState.Modified or EntityState.Deleted))
        {
            throw new InvalidOperationException("Admin audit records are append-only.");
        }

    }
}
