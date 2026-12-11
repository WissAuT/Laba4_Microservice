using System.Diagnostics;
using Microsoft.AspNetCore.Http;

namespace Shared.Errors;

public static class ApiResults
{
    public static IResult Problem(int status, string code, string title, string detail)
        => Results.Problem(
            detail: detail,
            statusCode: status,
            title: title,
            type: $"https://api.hipodrom.local/problems/{code.ToLowerInvariant()}",
            extensions: new Dictionary<string, object?>
            {
                ["code"] = code,
                ["traceId"] = Activity.Current?.Id ?? Guid.NewGuid().ToString("N")
            });
}
