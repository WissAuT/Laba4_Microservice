using Microsoft.EntityFrameworkCore;

namespace TotalizatorService.Data;

public sealed class TotalizatorDbContext : DbContext
{
    public TotalizatorDbContext(DbContextOptions<TotalizatorDbContext> options) : base(options)
    {
    }

    public DbSet<BetPool> Pools => Set<BetPool>();
    public DbSet<PoolEntry> PoolEntries => Set<PoolEntry>();
    public DbSet<CalculatedOutcome> Outcomes => Set<CalculatedOutcome>();
    public DbSet<ProcessedEvent> ProcessedEvents => Set<ProcessedEvent>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<BetPool>(entity =>
        {
            entity.HasKey(x => x.RaceId);
            entity.Property(x => x.RaceId).ValueGeneratedNever();
            entity.Property(x => x.TotalPool).HasPrecision(18, 2);
            entity.Property(x => x.Status).HasMaxLength(24).IsRequired();
            entity.HasMany(x => x.Entries)
                .WithOne()
                .HasForeignKey(x => x.RaceId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<PoolEntry>(entity =>
        {
            entity.HasKey(x => x.Id);
            entity.HasIndex(x => x.BetId).IsUnique();
            entity.Property(x => x.Amount).HasPrecision(18, 2);
        });

        modelBuilder.Entity<CalculatedOutcome>(entity =>
        {
            entity.HasKey(x => x.Id);
            entity.HasIndex(x => x.BetId).IsUnique();
            entity.Property(x => x.Outcome).HasMaxLength(8).IsRequired();
            entity.Property(x => x.PayoutAmount).HasPrecision(18, 2);
            entity.Property(x => x.Odds).HasPrecision(18, 4);
        });

        modelBuilder.Entity<ProcessedEvent>(entity =>
        {
            entity.HasKey(x => x.EventId);
            entity.Property(x => x.EventId).ValueGeneratedNever();
        });
    }
}
