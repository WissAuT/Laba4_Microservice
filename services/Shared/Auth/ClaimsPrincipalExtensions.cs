using System.Security.Claims;
using Shared.Errors;

namespace Shared.Auth;

public static class ClaimsPrincipalExtensions
{
    public static Guid GetUserId(this ClaimsPrincipal principal)
    {
        var value = principal.FindFirstValue(ClaimTypes.NameIdentifier);
        if (!Guid.TryParse(value, out var userId))
        {
            throw new DomainException(401, "UNAUTHORIZED", "В токене отсутствует идентификатор пользователя");
        }

        return userId;
    }

    public static string GetUserName(this ClaimsPrincipal principal)
        => principal.FindFirstValue(ClaimTypes.Name) ?? "unknown";
}
