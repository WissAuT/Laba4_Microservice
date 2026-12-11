using Microsoft.EntityFrameworkCore;

namespace RaceService.Data;

public static class RaceDbSeeder
{
    public static async Task SeedAsync(RaceDbContext db, CancellationToken cancellationToken = default)
    {
        if (await db.Races.AnyAsync(cancellationToken))
        {
            return;
        }

        var now = DateTimeOffset.UtcNow;

        db.Races.AddRange(
            new Race
            {
                Id = 101,
                Title = "Приз Большого Всесоюзного дерби",
                StartTime = now.AddHours(2),
                Status = RaceStatus.BettingOpen,
                CreatedAt = now,
                Horses = new List<Horse>
                {
                    new() { Id = 7, Name = "Молния", Number = 3 },
                    new() { Id = 12, Name = "Ветер", Number = 5 },
                    new() { Id = 15, Name = "Буря", Number = 7 }
                }
            },
            new Race
            {
                Id = 102,
                Title = "Кубок ипподрома",
                StartTime = now.AddDays(1),
                Status = RaceStatus.Scheduled,
                CreatedAt = now,
                Horses = new List<Horse>
                {
                    new() { Id = 21, Name = "Комета", Number = 1 },
                    new() { Id = 22, Name = "Орёл", Number = 2 }
                }
            });

        await db.SaveChangesAsync(cancellationToken);
    }
}
