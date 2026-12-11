namespace AuthService.Contracts;

public sealed record LoginRequest(string Username, string Password);

public sealed record RefreshRequest(string RefreshToken);

public sealed record TokenResponse(
    string AccessToken,
    string RefreshToken,
    string TokenType,
    int ExpiresIn,
    IReadOnlyList<string> Roles);

public sealed record UserInfo(
    Guid UserId,
    string Username,
    IReadOnlyList<string> Roles);
