using TotalizatorService.Contracts;
using TotalizatorService.Services;
using Shared.Errors;

namespace TotalizatorService.Endpoints;

public static class PoolEndpoints
{
    public static void Map(WebApplication app)
    {
        app.MapGet("/api/v1/pools/{raceId:int}", GetPoolAsync).RequireAuthorization().WithName("GetRacePool");
        app.MapPost("/internal/v1/results", SubmitResultAsync).WithName("SubmitRaceResult");
    }

    private static async Task<IResult> GetPoolAsync(
        int raceId,
        PoolService poolService,
        CancellationToken cancellationToken)
    {
        var pool = await poolService.GetPoolAsync(raceId, cancellationToken);
        return Results.Ok(pool);
    }

    private static async Task<IResult> SubmitResultAsync(
        RaceResultSubmission request,
        HttpContext httpContext,
        PoolService poolService,
        CancellationToken cancellationToken)
    {
        var idempotencyKey = httpContext.Request.Headers["Idempotency-Key"].ToString();
        if (string.IsNullOrWhiteSpace(idempotencyKey))
        {
            return ApiResults.Problem(400, "IDEMPOTENCY_KEY_REQUIRED", "Ошибка валидации",
                "Заголовок Idempotency-Key обязателен для фиксации результата.");
        }

        if (request.RaceId <= 0 || request.WinnerHorseId <= 0)
        {
            return ApiResults.Problem(400, "VALIDATION_ERROR", "Ошибка валидации",
                "raceId и winnerHorseId должны быть положительными.");
        }

        var newlySettled = await poolService.SettleRaceAsync(
            request.RaceId,
            request.WinnerHorseId,
            request.FinishedAt == default ? DateTimeOffset.UtcNow : request.FinishedAt,
            eventId: null,
            cancellationToken);

        var status = newlySettled ? "CALCULATION_STARTED" : "ALREADY_CALCULATED";
        return Results.Accepted(
            $"/api/v1/pools/{request.RaceId}",
            new CalculationAccepted(request.RaceId, status, DateTimeOffset.UtcNow));
    }
}
