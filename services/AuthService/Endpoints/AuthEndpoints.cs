using System.Security.Claims;
using System.Security.Cryptography;
using AuthService.Contracts;
using AuthService.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Shared.Auth;
using Shared.Errors;

namespace AuthService.Endpoints;

public static class AuthEndpoints
{
    public static void Map(WebApplication app)
    {
        app.MapPost("/api/v1/auth/login", LoginAsync)
            .AllowAnonymous()
            .WithName("Login");

        app.MapPost("/api/v1/auth/refresh", RefreshAsync)
            .AllowAnonymous()
            .WithName("RefreshToken");

        app.MapGet("/api/v1/auth/me", Me)
            .RequireAuthorization()
            .WithName("GetCurrentUser");
    }

    private static async Task<IResult> LoginAsync(
        LoginRequest request,
        AuthDbContext db,
        JwtTokenFactory jwt,
        IOptions<JwtOptions> jwtOptions,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(request.Username) || string.IsNullOrWhiteSpace(request.Password))
        {
            return ApiResults.Problem(400, "VALIDATION_ERROR", "Ошибка валидации",
                "Поля username и password обязательны.");
        }

        var user = await db.Users.SingleOrDefaultAsync(x => x.Username == request.Username, cancellationToken);
        if (user is null || !PasswordHasher.Verify(request.Password, user.PasswordHash, user.PasswordSalt))
        {
            return ApiResults.Problem(401, "INVALID_CREDENTIALS", "Неверный логин или пароль",
                "Проверьте имя пользователя и пароль.");
        }

        var (accessToken, expiresAt) = jwt.CreateAccessToken(user.Id, user.Username, new[] { user.Role });
        var refreshToken = CreateRefreshToken(user.Id, jwtOptions.Value.RefreshTokenDays);
        db.RefreshTokens.Add(refreshToken);
        await db.SaveChangesAsync(cancellationToken);

        return Results.Ok(ToResponse(accessToken, refreshToken.Token, expiresAt, user.Role));
    }

    private static async Task<IResult> RefreshAsync(
        RefreshRequest request,
        AuthDbContext db,
        JwtTokenFactory jwt,
        IOptions<JwtOptions> jwtOptions,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(request.RefreshToken))
        {
            return ApiResults.Problem(400, "VALIDATION_ERROR", "Ошибка валидации",
                "Поле refreshToken обязательно.");
        }

        var stored = await db.RefreshTokens
            .Include(x => x.User)
            .SingleOrDefaultAsync(x => x.Token == request.RefreshToken, cancellationToken);

        if (stored is null || stored.RevokedAt is not null || stored.ExpiresAt <= DateTimeOffset.UtcNow)
        {
            return ApiResults.Problem(401, "INVALID_REFRESH_TOKEN", "Недействительный refresh-токен",
                "Токен не найден, отозван или истёк. Выполните вход заново.");
        }

        stored.RevokedAt = DateTimeOffset.UtcNow;
        var (accessToken, expiresAt) = jwt.CreateAccessToken(stored.User.Id, stored.User.Username, new[] { stored.User.Role });
        var newRefreshToken = CreateRefreshToken(stored.User.Id, jwtOptions.Value.RefreshTokenDays);
        db.RefreshTokens.Add(newRefreshToken);
        await db.SaveChangesAsync(cancellationToken);

        return Results.Ok(ToResponse(accessToken, newRefreshToken.Token, expiresAt, stored.User.Role));
    }

    private static IResult Me(ClaimsPrincipal principal)
    {
        var userId = principal.GetUserId();
        var username = principal.GetUserName();
        var roles = principal.FindAll(ClaimTypes.Role).Select(x => x.Value).ToArray();
        return Results.Ok(new UserInfo(userId, username, roles));
    }

    private static RefreshToken CreateRefreshToken(Guid userId, int lifetimeDays) => new()
    {
        Id = Guid.NewGuid(),
        UserId = userId,
        Token = Convert.ToBase64String(RandomNumberGenerator.GetBytes(48)),
        CreatedAt = DateTimeOffset.UtcNow,
        ExpiresAt = DateTimeOffset.UtcNow.AddDays(lifetimeDays)
    };

    private static TokenResponse ToResponse(string accessToken, string refreshToken, DateTimeOffset expiresAt, string role)
        => new(
            accessToken,
            refreshToken,
            "Bearer",
            Math.Max(1, (int)(expiresAt - DateTimeOffset.UtcNow).TotalSeconds),
            new[] { role });
}
