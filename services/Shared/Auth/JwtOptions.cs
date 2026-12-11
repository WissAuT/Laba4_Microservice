namespace Shared.Auth;

public sealed class JwtOptions
{
    public const string SectionName = "Jwt";

    public string Issuer { get; set; } = "laba4-hipodrom";
    public string Audience { get; set; } = "laba4-clients";
    public string Key { get; set; } = "dev-only-super-secret-key-change-me-please-32";
    public int AccessTokenMinutes { get; set; } = 30;
    public int RefreshTokenDays { get; set; } = 7;
}
