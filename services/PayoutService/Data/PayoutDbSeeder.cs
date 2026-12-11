using Microsoft.EntityFrameworkCore;

namespace PayoutService.Data;

public static class PayoutDbSeeder
{
    public static readonly Guid PlayerId = Guid.Parse("11111111-1111-1111-1111-111111111111");
    public static readonly Guid JudgeId = Guid.Parse("22222222-2222-2222-2222-222222222222");

    public static async Task SeedAsync(PayoutDbContext db, CancellationToken cancellationToken = default)
    {
        if (await db.Wallets.AnyAsync(cancellationToken))
        {
            return;
        }

        var now = DateTimeOffset.UtcNow;
        db.Wallets.AddRange(
            new Wallet { UserId = PlayerId, Balance = 10_000m, HeldAmount = 0m, Currency = "RUB", UpdatedAt = now },
            new Wallet { UserId = JudgeId, Balance = 10_000m, HeldAmount = 0m, Currency = "RUB", UpdatedAt = now });

        await db.SaveChangesAsync(cancellationToken);
    }
}
