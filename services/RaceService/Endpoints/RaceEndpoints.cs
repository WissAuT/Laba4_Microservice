using Microsoft.EntityFrameworkCore;
using RaceService.Contracts;
using RaceService.Data;
using Shared.Errors;
using Shared.Events;
using Shared.Messaging;

namespace RaceService.Endpoints;

public static class RaceEndpoints
{
    public static void Map(WebApplication app)
    {
        app.MapGet("/api/v1/races", ListAsync).RequireAuthorization().WithName("ListRaces");
        app.MapPost("/api/v1/races", CreateAsync)
            .RequireAuthorization(policy => policy.RequireRole("JUDGE"))
            .WithName("CreateRace");
        app.MapPost("/api/v1/races/{id:int}/finish", FinishAsync)
            .RequireAuthorization(policy => policy.RequireRole("JUDGE"))
            .WithName("FinishRace");
        app.MapGet("/internal/v1/races/{id:int}", GetInternalAsync).WithName("GetRaceInternal");
    }

    private static async Task<IResult> ListAsync(
        int? page,
        int? size,
        string? status,
        RaceDbContext db,
        CancellationToken cancellationToken)
    {
        var pageNumber = Math.Max(1, page ?? 1);
        var pageSize = Math.Clamp(size ?? 10, 1, 100);

        var query = db.Races.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(status))
        {
            if (!RaceStatus.All.Contains(status, StringComparer.OrdinalIgnoreCase))
            {
                return ApiResults.Problem(400, "INVALID_STATUS", "Ошибка валидации",
                    $"Недопустимый статус заезда: {status}.");
            }

            query = query.Where(x => x.Status == status.ToUpperInvariant());
        }

        var total = await query.CountAsync(cancellationToken);
        var items = await query
            .OrderBy(x => x.StartTime)
            .Skip((pageNumber - 1) * pageSize)
            .Take(pageSize)
            .Select(x => new RaceDto(x.Id, x.Title, x.StartTime, x.Status))
            .ToListAsync(cancellationToken);

        return Results.Ok(new RaceListDto(items, pageNumber, pageSize, total));
    }

    private static async Task<IResult> CreateAsync(
        CreateRaceRequest request,
        HttpContext httpContext,
        RaceDbContext db,
        IEventBus eventBus,
        ILogger<Program> logger,
        CancellationToken cancellationToken)
    {
        var idempotencyKey = httpContext.Request.Headers["Idempotency-Key"].ToString();
        if (string.IsNullOrWhiteSpace(idempotencyKey))
        {
            return ApiResults.Problem(400, "IDEMPOTENCY_KEY_REQUIRED", "Ошибка валидации",
                "Заголовок Idempotency-Key обязателен для создания заезда.");
        }

        if (string.IsNullOrWhiteSpace(request.Title) || request.Title.Length < 3)
        {
            return ApiResults.Problem(400, "VALIDATION_ERROR", "Ошибка валидации",
                "Название заезда должно содержать не менее 3 символов.");
        }

        if (request.StartTime <= DateTimeOffset.UtcNow)
        {
            return ApiResults.Problem(400, "VALIDATION_ERROR", "Ошибка валидации",
                "Время старта заезда должно быть в будущем.");
        }

        if (request.Horses is null || request.Horses.Count < 2)
        {
            return ApiResults.Problem(400, "VALIDATION_ERROR", "Ошибка валидации",
                "В заезде должно участвовать не менее двух лошадей.");
        }

        var existing = await db.Races
            .Include(x => x.Horses)
            .SingleOrDefaultAsync(x => x.IdempotencyKey == idempotencyKey, cancellationToken);

        if (existing is not null)
        {
            return Results.Ok(ToDetail(existing));
        }

        var race = new Race
        {
            Id = await NextRaceIdAsync(db, cancellationToken),
            Title = request.Title.Trim(),
            StartTime = request.StartTime,
            Status = RaceStatus.Scheduled,
            IdempotencyKey = idempotencyKey,
            CreatedAt = DateTimeOffset.UtcNow,
            Horses = request.Horses
                .Select(h => new Horse { Id = h.Id, Name = h.Name, Number = h.Number })
                .ToList()
        };

        db.Races.Add(race);
        await db.SaveChangesAsync(cancellationToken);

        await TryPublishAsync(eventBus, EventTopology.RaceExchange, EventTopology.RaceCreated,
            new RaceCreatedPayload(race.Id, race.Title, race.StartTime), logger, cancellationToken);

        return Results.Created($"/api/v1/races/{race.Id}", ToDetail(race));
    }

    private static async Task<IResult> FinishAsync(
        int id,
        FinishRaceRequest request,
        RaceDbContext db,
        IEventBus eventBus,
        ILogger<Program> logger,
        CancellationToken cancellationToken)
    {
        var race = await db.Races
            .Include(x => x.Horses)
            .SingleOrDefaultAsync(x => x.Id == id, cancellationToken);

        if (race is null)
        {
            return ApiResults.Problem(404, "RACE_NOT_FOUND", "Заезд не найден",
                $"Заезд {id} не существует.");
        }

        if (race.Status == RaceStatus.Finished)
        {
            if (race.WinnerHorseId == request.WinnerHorseId)
            {
                return Results.Ok(ToDetail(race));
            }

            return ApiResults.Problem(409, "RACE_ALREADY_FINISHED", "Конфликт состояния",
                $"Заезд {id} уже завершён с победителем {race.WinnerHorseId}.");
        }

        if (race.Status == RaceStatus.Cancelled)
        {
            return ApiResults.Problem(409, "RACE_CANCELLED", "Конфликт состояния",
                $"Заезд {id} отменён.");
        }

        if (race.Horses.All(x => x.Id != request.WinnerHorseId))
        {
            return ApiResults.Problem(400, "INVALID_WINNER", "Ошибка валидации",
                $"Лошадь {request.WinnerHorseId} не участвует в заезде {id}.");
        }

        race.Status = RaceStatus.Finished;
        race.WinnerHorseId = request.WinnerHorseId;
        await db.SaveChangesAsync(cancellationToken);

        var finishedAt = DateTimeOffset.UtcNow;
        await TryPublishAsync(eventBus, EventTopology.RaceExchange, EventTopology.RaceFinished,
            new RaceFinishedPayload(race.Id, request.WinnerHorseId, finishedAt), logger, cancellationToken);

        return Results.Ok(ToDetail(race));
    }

    private static async Task<IResult> GetInternalAsync(int id, RaceDbContext db, CancellationToken cancellationToken)
    {
        var race = await db.Races
            .AsNoTracking()
            .Include(x => x.Horses)
            .SingleOrDefaultAsync(x => x.Id == id, cancellationToken);

        return race is null
            ? ApiResults.Problem(404, "RACE_NOT_FOUND", "Заезд не найден", $"Заезд {id} не существует.")
            : Results.Ok(ToDetail(race));
    }

    private static async Task<int> NextRaceIdAsync(RaceDbContext db, CancellationToken cancellationToken)
    {
        var maxId = await db.Races.MaxAsync(x => (int?)x.Id, cancellationToken) ?? 100;
        return maxId + 1;
    }

    private static RaceDetailDto ToDetail(Race race) => new(
        race.Id,
        race.Title,
        race.StartTime,
        race.Status,
        race.WinnerHorseId,
        race.Horses.OrderBy(x => x.Number).Select(x => new HorseDto(x.Id, x.Name, x.Number)).ToList());

    private static async Task TryPublishAsync<T>(
        IEventBus eventBus,
        string exchange,
        string routingKey,
        T payload,
        ILogger logger,
        CancellationToken cancellationToken)
    {
        try
        {
            var envelope = EventEnvelope<T>.Create(routingKey, payload);
            await eventBus.PublishAsync(exchange, routingKey, envelope, cancellationToken);
        }
        catch (Exception ex)
        {
            // Публикация не должна ломать основную операцию; в production здесь был бы outbox.
            logger.LogError(ex, "Не удалось опубликовать событие {RoutingKey}", routingKey);
        }
    }
}
