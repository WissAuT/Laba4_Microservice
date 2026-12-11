using System.Security.Claims;
using BettingService.Contracts;
using BettingService.Data;
using BettingService.Services;
using Shared.Auth;
using Shared.Errors;

namespace BettingService.Endpoints;

public static class BetEndpoints
{
    public static void Map(WebApplication app)
    {
        app.MapPost("/api/v1/bets", PlaceAsync).RequireAuthorization().WithName("PlaceBet");
        app.MapGet("/api/v1/bets/my", ListMyAsync).RequireAuthorization().WithName("ListMyBets");
        app.MapPost("/api/v1/bets/{id:guid}/cancel", CancelAsync).RequireAuthorization().WithName("CancelBet");
    }

    private static async Task<IResult> PlaceAsync(
        CreateBetRequest request,
        HttpContext httpContext,
        ClaimsPrincipal principal,
        BetService betService,
        CancellationToken cancellationToken)
    {
        var idempotencyKey = httpContext.Request.Headers["Idempotency-Key"].ToString();
        if (string.IsNullOrWhiteSpace(idempotencyKey))
        {
            return ApiResults.Problem(400, "IDEMPOTENCY_KEY_REQUIRED", "Ошибка валидации",
                "Заголовок Idempotency-Key обязателен для создания ставки.");
        }

        var simulateFailure = httpContext.Request.Headers["X-Simulate-Failure"].ToString();
        var bet = await betService.PlaceBetAsync(
            principal.GetUserId(),
            request,
            idempotencyKey,
            string.IsNullOrWhiteSpace(simulateFailure) ? null : simulateFailure,
            cancellationToken);

        return Results.Created($"/api/v1/bets/{bet.Id}", BetService.ToDto(bet));
    }

    private static async Task<IResult> ListMyAsync(
        int? page,
        int? size,
        string? status,
        ClaimsPrincipal principal,
        BetService betService,
        CancellationToken cancellationToken)
    {
        if (!string.IsNullOrWhiteSpace(status) &&
            !BetStatus.All.Contains(status, StringComparer.OrdinalIgnoreCase))
        {
            return ApiResults.Problem(400, "INVALID_STATUS", "Ошибка валидации",
                $"Недопустимый статус ставки: {status}.");
        }

        var pageNumber = Math.Max(1, page ?? 1);
        var pageSize = Math.Clamp(size ?? 10, 1, 100);

        var (items, total) = await betService.ListMyBetsAsync(
            principal.GetUserId(), status, pageNumber, pageSize, cancellationToken);

        return Results.Ok(new BetListDto(items.Select(BetService.ToDto).ToList(), pageNumber, pageSize, total));
    }

    private static async Task<IResult> CancelAsync(
        Guid id,
        HttpContext httpContext,
        ClaimsPrincipal principal,
        BetService betService,
        CancellationToken cancellationToken)
    {
        var idempotencyKey = httpContext.Request.Headers["Idempotency-Key"].ToString();
        if (string.IsNullOrWhiteSpace(idempotencyKey))
        {
            return ApiResults.Problem(400, "IDEMPOTENCY_KEY_REQUIRED", "Ошибка валидации",
                "Заголовок Idempotency-Key обязателен для отмены ставки.");
        }

        var bet = await betService.CancelBetAsync(principal.GetUserId(), id, cancellationToken);
        return Results.Ok(BetService.ToDto(bet));
    }
}
