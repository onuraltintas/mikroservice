using MassTransit;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Payment.Domain;

namespace Payment.Infrastructure;

public sealed class PaymentDbContext(DbContextOptions<PaymentDbContext> options) : DbContext(options)
{
    public DbSet<MerchantAccount> MerchantAccounts => Set<MerchantAccount>();
    public DbSet<Checkout> Checkouts => Set<Checkout>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.AddInboxStateEntity();
        modelBuilder.AddOutboxMessageEntity();
        modelBuilder.AddOutboxStateEntity();

        modelBuilder.Entity<MerchantAccount>(entity =>
        {
            entity.HasKey(x => x.Id);
            entity.Property(x => x.App).HasMaxLength(40).IsRequired();
            entity.Property(x => x.OwnerId).HasMaxLength(80).IsRequired();
            entity.Property(x => x.Provider).HasMaxLength(20).IsRequired();
            entity.Property(x => x.MerchantIdOrApiKey).HasMaxLength(200);
            entity.Property(x => x.ProtectedSecret).HasMaxLength(2000);
            entity.Property(x => x.ProtectedSalt).HasMaxLength(2000);
            entity.HasIndex(x => new { x.App, x.OwnerId }).IsUnique();
        });

        modelBuilder.Entity<Checkout>(entity =>
        {
            entity.HasKey(x => x.Id);
            entity.Property(x => x.App).HasMaxLength(40).IsRequired();
            entity.Property(x => x.OwnerId).HasMaxLength(80).IsRequired();
            entity.Property(x => x.Reference).HasMaxLength(80).IsRequired();
            entity.Property(x => x.Provider).HasMaxLength(20).IsRequired();
            entity.Property(x => x.Currency).HasMaxLength(3).IsRequired();
            entity.Property(x => x.Description).HasMaxLength(200).IsRequired();
            entity.Property(x => x.CheckoutUrl).HasMaxLength(500);
            entity.Property(x => x.ProviderToken).HasMaxLength(200);
            entity.Property(x => x.ExternalReference).HasMaxLength(200);
            entity.Property(x => x.FailureReason).HasMaxLength(500);
            entity.Property(x => x.ReturnUrl).HasMaxLength(500).IsRequired();
            entity.HasIndex(x => new { x.App, x.Reference }).IsUnique();
            entity.HasIndex(x => new { x.App, x.OwnerId, x.CreatedAtUtc });
            // Two provider notifications for one payment: the second save fails instead of completing it twice.
            entity.Property<uint>("xmin").HasColumnName("xmin").HasColumnType("xid").ValueGeneratedOnAddOrUpdate().IsConcurrencyToken();
        });
    }
}

public sealed class PaymentDbContextFactory : IDesignTimeDbContextFactory<PaymentDbContext>
{
    public PaymentDbContext CreateDbContext(string[] args)
    {
        var connectionString = Environment.GetEnvironmentVariable("PAYMENT_CONNECTION_STRING")
            ?? "Host=localhost;Port=5432;Database=payment;Username=payment;Password=payment_dev";
        return new PaymentDbContext(new DbContextOptionsBuilder<PaymentDbContext>().UseNpgsql(connectionString).Options);
    }
}
