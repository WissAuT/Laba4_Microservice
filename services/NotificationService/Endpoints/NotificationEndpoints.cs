using System.Security.Claims;
using NotificationService.Contracts;
using NotificationService.Services;
using Shared.Auth;
using Shared.Errors;

namespace NotificationService.Endpoints;

public static class NotificationEndpoints
{
    public static void Map(WebApplication app)
    {
        app.MapGet("/api/v1/notifications/my", ListMyAsync).RequireAuthorization().WithName("ListMyNotifications");
        app.MapPost("/internal/v1/notifications/send", SendAsync).WithName("SendNotification");
    }

    private static async Task<IResult> ListMyAsync(
        int? page,
        int? size,
        ClaimsPrincipal principal,
        NotificationManager notificationManager,
        CancellationToken cancellationToken)
    {
        var pageNumber = Math.Max(1, page ?? 1);
        var pageSize = Math.Clamp(size ?? 20, 1, 100);
        var (items, total) = await notificationManager.ListAsync(
            principal.GetUserId(), pageNumber, pageSize, cancellationToken);

        return Results.Ok(new NotificationListDto(
            items.Select(NotificationManager.ToDto).ToList(),
            pageNumber,
            pageSize,
            total));
    }

    private static async Task<IResult> SendAsync(
        SendNotificationRequest request,
        HttpContext httpContext,
        NotificationManager notificationManager,
        CancellationToken cancellationToken)
    {
        var idempotencyKey = httpContext.Request.Headers["Idempotency-Key"].ToString();
        if (string.IsNullOrWhiteSpace(idempotencyKey))
        {
            return ApiResults.Problem(400, "IDEMPOTENCY_KEY_REQUIRED", "Ошибка валидации",
                "Заголовок Idempotency-Key обязателен для отправки уведомления.");
        }

        var result = await notificationManager.SendAsync(request, idempotencyKey, cancellationToken);
        return Results.Accepted("/api/v1/notifications/my", result);
    }
}
