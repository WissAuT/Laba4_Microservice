using Microsoft.EntityFrameworkCore;

namespace PayoutService.Data;

public sealed class PayoutDbContext : DbContext
{
    public PayoutDbContext(DbContextOptions<PayoutDbContext> options) : base(options)
    {
    }

    public DbSet<Wallet> Wallets => Set<Wallet>();
    public DbSet<Hold> Holds => Set<Hold>();
    public DbSet<FinancialTransaction> Transactions => Set<FinancialTransaction>();
    public DbSet<IdempotencyRecord> IdempotencyRecords => Set<IdempotencyRecord>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Wallet>(entity =>
        {
            entity.HasKey(x => x.UserId);
            entity.Property(x => x.Balance).HasPrecision(18, 2);
            entity.Property(x => x.HeldAmount).HasPrecision(18, 2);
            entity.Property(x => x.Currency).HasMaxLength(8).IsRequired();
        });

        modelBuilder.Entity<Hold>(entity =>
        {
            entity.HasKey(x => x.Id);
            entity.HasIndex(x => x.BetId).IsUnique();
            entity.Property(x => x.Amount).HasPrecision(18, 2);
            entity.Property(x => x.Status).HasMaxLength(24).IsRequired();
        });

        modelBuilder.Entity<FinancialTransaction>(entity =>
        {
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Amount).HasPrecision(18, 2);
            entity.Property(x => x.Type).HasMaxLength(24).IsRequired();
            entity.Property(x => x.Reference).HasMaxLength(128).IsRequired();
            entity.HasIndex(x => x.UserId);
        });

        modelBuilder.Entity<IdempotencyRecord>(entity =>
        {
            entity.HasKey(x => x.Id);
            entity.HasIndex(x => x.Key).IsUnique();
            entity.Property(x => x.Key).HasMaxLength(128).IsRequired();
            entity.Property(x => x.Operation).HasMaxLength(32).IsRequired();
            entity.Property(x => x.ResponseJson).IsRequired();
        });
    }
}
