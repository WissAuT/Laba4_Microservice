using Microsoft.EntityFrameworkCore;

namespace RaceService.Data;

public sealed class RaceDbContext : DbContext
{
    public RaceDbContext(DbContextOptions<RaceDbContext> options) : base(options)
    {
    }

    public DbSet<Race> Races => Set<Race>();
    public DbSet<Horse> Horses => Set<Horse>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Race>(entity =>
        {
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Id).ValueGeneratedNever();
            entity.Property(x => x.Title).HasMaxLength(200).IsRequired();
            entity.Property(x => x.Status).HasMaxLength(24).IsRequired();
            entity.HasIndex(x => x.IdempotencyKey).IsUnique();
            entity.HasIndex(x => x.StartTime);
        });

        modelBuilder.Entity<Horse>(entity =>
        {
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Id).ValueGeneratedNever();
            entity.Property(x => x.Name).HasMaxLength(120).IsRequired();
            entity.HasOne(x => x.Race)
                .WithMany(x => x.Horses)
                .HasForeignKey(x => x.RaceId)
                .OnDelete(DeleteBehavior.Cascade);
        });
    }
}
