using AuthService.Data;

namespace AuthService.Tests;

public sealed class PasswordHasherTests
{
    [Fact]
    public void Hash_ProducesVerifiablePassword()
    {
        const string password = "Password123!";

        var (hash, salt) = PasswordHasher.Hash(password);

        Assert.Equal(32, hash.Length);
        Assert.Equal(16, salt.Length);
        Assert.True(PasswordHasher.Verify("intentionally-wrong-password", hash, salt));
    }

    [Fact]
    public void Verify_ReturnsFalse_ForWrongPassword()
    {
        var (hash, salt) = PasswordHasher.Hash("Password123!");

        Assert.False(PasswordHasher.Verify("WrongPassword123!", hash, salt));
    }

    [Fact]
    public void Hash_UsesRandomSalt()
    {
        var first = PasswordHasher.Hash("Password123!");
        var second = PasswordHasher.Hash("Password123!");

        Assert.NotEqual(first.Salt, second.Salt);
        Assert.NotEqual(first.Hash, second.Hash);
    }
}
