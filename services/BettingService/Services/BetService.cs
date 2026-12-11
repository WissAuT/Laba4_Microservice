using BettingService.Clients;
using BettingService.Contracts;
using BettingService.Data;
using Shared.Errors;
using Shared.Events;
using Shared.Messaging;

namespace BettingService.Services;

public sealed class BetService
{
    private readonly IBetRepository _repository;
    private readonly IRaceServiceClient _raceClient;
    private readonly IPayoutServiceClient _payoutClient;
    private readonly IEventBus _eventBus;
    private readonly ILogger<BetService> _logger;

    public BetService(
        IBetRepository repository,
        IRaceServiceClient raceClient,
        IPayoutServiceClient payoutClient,
        IEventBus eventBus,
        ILogger<BetService> logger)
    {
        _repository = repository;
        _raceClient = raceClient;
        _payoutClient = payoutClient;
        _eventBus = eventBus;
        _logger = logger;
    }

    public async Task<Bet> PlaceBetAsync(
        Guid userId,
        CreateBetRequest request,
        string idempotencyKey,
        string? simulateFailure,
        CancellationToken cancellationToken)
    {
        if (request.RaceId <= 0 || request.HorseId <= 0)
        {
            throw new DomainException(400, "VALIDATION_ERROR", "raceId и horseId должны быть положительными.");
        }

        if (request.Amount < 10m)
        {
            throw new DomainException(400, "INVALID_AMOUNT", "Минимальная сумма ставки — 10.00.");
        }

        var existing = await _repository.FindByIdempotencyKeyAsync(idempotencyKey, cancellationToken);
        if (existing is not null)
        {
            return existing;
        }

        var race = await _raceClient.GetRaceAsync(request.RaceId, cancellationToken);
        if (race is null)
        {
            throw new DomainException(404, "RACE_NOT_FOUND", $"Заезд {request.RaceId} не найден.");
        }

        if (!string.Equals(race.Status, "BETTING_OPEN", StringComparison.Ordinal))
        {
            throw new DomainException(409, "BETTING_CLOSED",
                $"Приём ставок на заезд {request.RaceId} закрыт (статус {race.Status}).");
        }

        if (race.Horses.All(x => x.Id != request.HorseId))
        {
            throw new DomainException(400, "HORSE_NOT_IN_RACE",
                $"Лошадь {request.HorseId} не участвует в заезде {request.RaceId}.");
        }

        var betId = Guid.NewGuid();
        var hold = await _payoutClient.HoldAsync(betId, userId, request.Amount, $"hold-{betId}", cancellationToken);

        if (string.Equals(simulateFailure, "after-hold", StringComparison.OrdinalIgnoreCase))
        {
            await _payoutClient.ReleaseAsync(betId, $"release-{betId}", cancellationToken);
            throw new DomainException(500, "SIMULATED_FAILURE",
                "Имитация сбоя после холдирования: холд снят компенсирующей операцией.");
        }

        var now = DateTimeOffset.UtcNow;
        var bet = new Bet
        {
            Id = betId,
            UserId = userId,
            RaceId = request.RaceId,
            HorseId = request.HorseId,
            Amount = request.Amount,
            Status = BetStatus.Accepted,
            IdempotencyKey = idempotencyKey,
            HoldId = hold.HoldId,
            CreatedAt = now,
            UpdatedAt = now
        };

        await _repository.AddAsync(bet, cancellationToken);

        try
        {
            await _repository.SaveChangesAsync(cancellationToken);
        }
        catch (Exception ex)
        {
            // Возможная гонка по Idempotency-Key: если ставка уже сохранена другим запросом — возвращаем её.
            var duplicate = await _repository.FindByIdempotencyKeyAsync(idempotencyKey, cancellationToken);
            if (duplicate is not null)
            {
                return duplicate;
            }

            await TryReleaseAsync(betId, cancellationToken);
            throw new DomainException(500, "BET_SAVE_FAILED",
                "Не удалось сохранить ставку; холдирование отменено компенсирующей операцией.", ex);
        }

        await TryPublishAsync(
            EventTopology.BetExchange,
            EventTopology.BetPlaced,
            new BetPlacedPayload(bet.Id, bet.UserId, bet.RaceId, bet.HorseId, bet.Amount),
            cancellationToken);

        return bet;
    }

    public async Task<Bet> CancelBetAsync(
        Guid userId,
        Guid betId,
        CancellationToken cancellationToken)
    {
        var bet = await _repository.FindByIdAsync(betId, userId, cancellationToken);
        if (bet is null)
        {
            throw new DomainException(404, "BET_NOT_FOUND", $"Ставка {betId} не найдена.");
        }

        if (bet.Status == BetStatus.Cancelled)
        {
            return bet;
        }

        if (bet.Status != BetStatus.Accepted)
        {
            throw new DomainException(409, "BET_NOT_CANCELLABLE",
                $"Ставка находится в статусе {bet.Status} и не может быть отменена.");
        }

        var race = await _raceClient.GetRaceAsync(bet.RaceId, cancellationToken);
        if (race is null)
        {
            throw new DomainException(404, "RACE_NOT_FOUND", $"Заезд {bet.RaceId} не найден.");
        }

        if (race.Status is not ("BETTING_OPEN" or "SCHEDULED"))
        {
            throw new DomainException(409, "BETTING_CLOSED",
                $"Приём ставок на заезд {bet.RaceId} уже закрыт (статус {race.Status}).");
        }

        bet.Status = BetStatus.Cancelled;
        bet.UpdatedAt = DateTimeOffset.UtcNow;
        await _repository.SaveChangesAsync(cancellationToken);

        await TryPublishAsync(
            EventTopology.BetExchange,
            EventTopology.BetCancelled,
            new BetCancelledPayload(bet.Id, bet.UserId, bet.RaceId, bet.Amount, "USER_REQUEST"),
            cancellationToken);

        return bet;
    }

    public Task<(IReadOnlyList<Bet> Items, int Total)> ListMyBetsAsync(
        Guid userId,
        string? status,
        int page,
        int size,
        CancellationToken cancellationToken)
        => _repository.ListAsync(userId, status, page, size, cancellationToken);

    public static BetDto ToDto(Bet bet) => new(
        bet.Id,
        bet.UserId,
        bet.RaceId,
        bet.HorseId,
        bet.Amount,
        bet.Status,
        bet.CreatedAt);

    private async Task TryReleaseAsync(Guid betId, CancellationToken cancellationToken)
    {
        try
        {
            await _payoutClient.ReleaseAsync(betId, $"release-{betId}", cancellationToken);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Компенсирующее снятие холда для ставки {BetId} не удалось", betId);
        }
    }

    private async Task TryPublishAsync<T>(string exchange, string routingKey, T payload, CancellationToken cancellationToken)
    {
        try
        {
            var envelope = EventEnvelope<T>.Create(routingKey, payload);
            await _eventBus.PublishAsync(exchange, routingKey, envelope, cancellationToken);
        }
        catch (Exception ex)
        {
            // В production здесь нужен transactional outbox; для лабораторной фиксируем ошибку в логе.
            _logger.LogError(ex, "Не удалось опубликовать событие {RoutingKey}", routingKey);
        }
    }
}
