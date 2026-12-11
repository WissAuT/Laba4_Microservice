using System.Diagnostics;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using Shared.Json;

namespace Shared.Errors;

/// <summary>
/// Единая обработка ошибок: все необработанные исключения и DomainException
/// возвращаются клиенту в формате RFC 7807 (application/problem+json).
/// </summary>
public sealed class ExceptionHandlingMiddleware
{
    private readonly RequestDelegate _next;
    private readonly ILogger<ExceptionHandlingMiddleware> _logger;

    public ExceptionHandlingMiddleware(RequestDelegate next, ILogger<ExceptionHandlingMiddleware> logger)
    {
        _next = next;
        _logger = logger;
    }

    public async Task InvokeAsync(HttpContext context)
    {
        try
        {
            await _next(context);
        }
        catch (DomainException ex)
        {
            _logger.LogWarning(ex, "Бизнес-ошибка {Code}: {Message}", ex.Code, ex.Message);
            await WriteProblemAsync(context, ex.StatusCode, ex.Code, TitleFor(ex.StatusCode), ex.Message);
        }
        catch (BadHttpRequestException ex)
        {
            _logger.LogWarning(ex, "Некорректный HTTP-запрос");
            await WriteProblemAsync(context, 400, "BAD_REQUEST", "Некорректный запрос", ex.Message);
        }
        catch (OperationCanceledException) when (context.RequestAborted.IsCancellationRequested)
        {
            // Клиент отменил запрос — отвечать некому.
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Необработанная ошибка при обработке {Method} {Path}", context.Request.Method, context.Request.Path);
            await WriteProblemAsync(context, 500, "INTERNAL_ERROR", "Внутренняя ошибка сервиса",
                "Сервис не смог обработать запрос. Повторите попытку позже.");
        }
    }

    private static string TitleFor(int status) => status switch
    {
        400 => "Ошибка валидации",
        401 => "Требуется аутентификация",
        402 => "Недостаточно средств",
        403 => "Доступ запрещён",
        404 => "Ресурс не найден",
        409 => "Конфликт состояния",
        429 => "Слишком много запросов",
        502 => "Ошибка внешнего сервиса",
        503 => "Сервис временно недоступен",
        _ => "Ошибка"
    };

    private static async Task WriteProblemAsync(HttpContext context, int status, string code, string title, string detail)
    {
        if (context.Response.HasStarted)
        {
            return;
        }

        context.Response.Clear();
        context.Response.StatusCode = status;

        var problem = new
        {
            type = $"https://api.hipodrom.local/problems/{code.ToLowerInvariant()}",
            title,
            status,
            detail,
            instance = context.Request.Path.Value,
            code,
            traceId = Activity.Current?.Id ?? context.TraceIdentifier
        };

        context.Response.ContentType = "application/problem+json";
        await context.Response.WriteAsync(JsonSerializer.Serialize(problem, JsonDefaults.Options));
    }
}
