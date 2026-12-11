using System.Diagnostics;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Options;
using Shared.Json;

namespace Shared.Auth;

/// <summary>
/// Защита /internal/* эндпоинтов общим ключом. Gateway не маршрутизирует /internal,
/// поэтому снаружи эти методы недоступны.
/// </summary>
public sealed class InternalApiKeyMiddleware
{
    public const string HeaderName = "X-Internal-Api-Key";

    private readonly RequestDelegate _next;
    private readonly string _expectedKey;

    public InternalApiKeyMiddleware(RequestDelegate next, IOptions<InternalApiOptions> options)
    {
        _next = next;
        _expectedKey = options.Value.Key;
    }

    public async Task InvokeAsync(HttpContext context)
    {
        if (context.Request.Path.StartsWithSegments("/internal"))
        {
            if (!context.Request.Headers.TryGetValue(HeaderName, out var provided) ||
                !string.Equals(provided.ToString(), _expectedKey, StringComparison.Ordinal))
            {
                context.Response.StatusCode = 401;
                context.Response.ContentType = "application/problem+json";
                var problem = new
                {
                    type = "https://api.hipodrom.local/problems/invalid-internal-api-key",
                    title = "Требуется аутентификация",
                    status = 401,
                    detail = "Внутренний вызов должен содержать корректный заголовок X-Internal-Api-Key.",
                    instance = context.Request.Path.Value,
                    code = "INVALID_INTERNAL_API_KEY",
                    traceId = Activity.Current?.Id ?? context.TraceIdentifier
                };
                await context.Response.WriteAsync(JsonSerializer.Serialize(problem, JsonDefaults.Options));
                return;
            }
        }

        await _next(context);
    }
}
