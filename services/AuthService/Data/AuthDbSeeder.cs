using Microsoft.EntityFrameworkCore;

namespace AuthService.Data;

public static class AuthDbSeeder
{
    public static readonly Guid PlayerId = Guid.Parse("11111111-1111-1111-1111-111111111111");
    public static readonly Guid JudgeId = Guid.Parse("22222222-2222-2222-2222-222222222222");

    public static async Task SeedAsync(AuthDbContext db, CancellationToken cancellationToken = default)
    {
        if (await db.Users.AnyAsync(cancellationToken))
        {
            return;
        }

        db.Users.AddRange(
            CreateUser(PlayerId, "player01", "Password123!", "PLAYER"),
            CreateUser(JudgeId, "judge01", "Password123!", "JUDGE"));

        await db.SaveChangesAsync(cancellationToken);
    }

    private static User CreateUser(Guid id, string username, string password, string role)
    {
        var (hash, salt) = PasswordHasher.Hash(password);
        return new User
        {
            Id = id,
            Username = username,
            PasswordHash = hash,
            PasswordSalt = salt,
            Role = role,
            CreatedAt = DateTimeOffset.UtcNow
        };
    }
}
