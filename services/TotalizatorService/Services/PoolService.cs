using Microsoft.EntityFrameworkCore;
using Shared.Errors;
using Shared.Events;
using Shared.Messaging;
using TotalizatorService.Clients;
using TotalizatorService.Contracts;
using TotalizatorService.Data;

namespace TotalizatorService.Services;

public sealed class PoolService
{
    // События одного заезда могут приходить из разных очередей (bet.placed, bet.cancelled,
    // race.finished). Сериализуем изменения пула внутри процесса, чтобы избежать гонок.
    private static readonly SemaphoreSlim PoolGate = new(1, 1);

    private readonly TotalizatorDbContext _db;
    private readonly RaceServiceClient _raceClient;
    private readonly IEventBus _eventBus;
    private readonly ILogger<PoolService> _logger;

    public PoolService(
        TotalizatorDbContext db,
        RaceServiceClient raceClient,
        IEventBus eventBus,
        ILogger<PoolService> logger)
    {
        _db = db;
        _raceClient = raceClient;
        _eventBus = eventBus;
        _logger = logger;
    }

    public async Task<RacePoolDto> GetPoolAsync(int raceId, CancellationToken cancellationToken)
    {
        var pool = await _db.Pools
            .AsNoTracking()
            .Include(x => x.Entries)
            .SingleOrDefaultAsync(x => x.RaceId == raceId, cancellationToken);

        var entries = pool?.Entries ?? Array.Empty<PoolEntry>();
        var totalPool = pool?.TotalPool ?? 0m;
        var names = await TryGetHorseNamesAsync(raceId, cancellationToken);

        return new RacePoolDto(
            raceId,
            totalPool,
            pool?.Status ?? PoolStatus.Open,
            pool?.UpdatedAt ?? DateTimeOffset.UtcNow,
            BuildOdds(entries, totalPool, names));
    }

    public async Task HandleBetPlacedAsync(EventEnvelope<BetPlacedPayload> envelope, CancellationToken cancellationToken)
    {
        await PoolGate.WaitAsync(cancellationToken);
        try
        {
            await HandleBetPlacedCoreAsync(envelope, cancellationToken);
        }
        finally
        {
            PoolGate.Release();
        }
    }

    private async Task HandleBetPlacedCoreAsync(EventEnvelope<BetPlacedPayload> envelope, CancellationToken cancellationToken)
    {
        if (await _db.ProcessedEvents.AnyAsync(x => x.EventId == envelope.EventId, cancellationToken))
        {
            return;
        }

        var payload = envelope.Payload;
        var pool = await _db.Pools
            .Include(x => x.Entries)
            .SingleOrDefaultAsync(x => x.RaceId == payload.RaceId, cancellationToken);

        if (pool is null)
        {
            pool = new BetPool
            {
                RaceId = payload.RaceId,
                TotalPool = 0m,
                Status = PoolStatus.Open,
                UpdatedAt = DateTimeOffset.UtcNow
            };
            _db.Pools.Add(pool);
        }

        if (pool.Status == PoolStatus.Settled)
        {
            await MarkProcessedAsync(envelope.EventId, cancellationToken);
            return;
        }

        if (pool.Entries.All(x => x.BetId != payload.BetId))
        {
            var entry = new PoolEntry
            {
                Id = Guid.NewGuid(),
                BetId = payload.BetId,
                UserId = payload.UserId,
                RaceId = payload.RaceId,
                HorseId = payload.HorseId,
                Amount = payload.Amount,
                CreatedAt = DateTimeOffset.UtcNow
            };

            // Явно добавляем в DbSet: ключ Guid уже задан, и при добавлении только
            // через навигацию EF может принять новую запись за существующую.
            _db.PoolEntries.Add(entry);
            pool.Entries.Add(entry);
            pool.TotalPool += payload.Amount;
        }

        pool.UpdatedAt = DateTimeOffset.UtcNow;
        await _db.SaveChangesAsync(cancellationToken);
        await MarkProcessedAsync(envelope.EventId, cancellationToken);

        var names = await TryGetHorseNamesAsync(pool.RaceId, cancellationToken);
        await PublishPoolRecalculatedAsync(pool, BuildOdds(pool.Entries, pool.TotalPool, names), cancellationToken);
    }

    /// <summary>
    /// Отмена ставки: убираем запись из пула и пересчитываем коэффициенты.
    /// </summary>
    public async Task HandleBetCancelledAsync(EventEnvelope<BetCancelledPayload> envelope, CancellationToken cancellationToken)
    {
        await PoolGate.WaitAsync(cancellationToken);
        try
        {
            await HandleBetCancelledCoreAsync(envelope, cancellationToken);
        }
        finally
        {
            PoolGate.Release();
        }
    }

    private async Task HandleBetCancelledCoreAsync(EventEnvelope<BetCancelledPayload> envelope, CancellationToken cancellationToken)
    {
        if (await _db.ProcessedEvents.AnyAsync(x => x.EventId == envelope.EventId, cancellationToken))
        {
            return;
        }

        var payload = envelope.Payload;
        var pool = await _db.Pools
            .Include(x => x.Entries)
            .SingleOrDefaultAsync(x => x.RaceId == payload.RaceId, cancellationToken);

        if (pool is not null && pool.Status != PoolStatus.Settled)
        {
            var entry = pool.Entries.SingleOrDefault(x => x.BetId == payload.BetId);
            if (entry is not null)
            {
                _db.PoolEntries.Remove(entry);
                pool.Entries.Remove(entry);
                pool.TotalPool = Math.Max(0m, pool.TotalPool - entry.Amount);
                pool.UpdatedAt = DateTimeOffset.UtcNow;
                await _db.SaveChangesAsync(cancellationToken);
            }
        }

        await MarkProcessedAsync(envelope.EventId, cancellationToken);

        if (pool is not null)
        {
            var names = await TryGetHorseNamesAsync(pool.RaceId, cancellationToken);
            await PublishPoolRecalculatedAsync(pool, BuildOdds(pool.Entries, pool.TotalPool, names), cancellationToken);
        }
    }

    /// <summary>
    /// Расчёт всех ставок заезда. Возвращает true, если расчёт выполнен впервые.
    /// </summary>
    public async Task<bool> SettleRaceAsync(
        int raceId,
        int winnerHorseId,
        DateTimeOffset finishedAt,
        Guid? eventId,
        CancellationToken cancellationToken)
    {
        await PoolGate.WaitAsync(cancellationToken);
        try
        {
            return await SettleRaceCoreAsync(raceId, winnerHorseId, finishedAt, eventId, cancellationToken);
        }
        finally
        {
            PoolGate.Release();
        }
    }

    private async Task<bool> SettleRaceCoreAsync(
        int raceId,
        int winnerHorseId,
        DateTimeOffset finishedAt,
        Guid? eventId,
        CancellationToken cancellationToken)
    {
        if (eventId.HasValue &&
            await _db.ProcessedEvents.AnyAsync(x => x.EventId == eventId.Value, cancellationToken))
        {
            return false;
        }

        var pool = await _db.Pools
            .Include(x => x.Entries)
            .SingleOrDefaultAsync(x => x.RaceId == raceId, cancellationToken);

        if (pool is null)
        {
            if (eventId.HasValue)
            {
                await MarkProcessedAsync(eventId.Value, cancellationToken);
            }

            return false;
        }

        if (pool.Status == PoolStatus.Settled)
        {
            if (eventId.HasValue)
            {
                await MarkProcessedAsync(eventId.Value, cancellationToken);
            }

            return false;
        }

        // Третий синхронный вызов: получаем участников и названия лошадей из race-service.
        var race = await TryGetRaceAsync(raceId, cancellationToken);
        var names = race?.Horses.ToDictionary(x => x.Id, x => x.Name)
                    ?? new Dictionary<int, string>();

        var odds = BuildOdds(pool.Entries, pool.TotalPool, names);
        var oddsByHorse = odds.ToDictionary(x => x.HorseId, x => x.Odds);
        var existingBetIds = await _db.Outcomes
            .Where(x => x.RaceId == raceId)
            .Select(x => x.BetId)
            .ToHashSetAsync(cancellationToken);

        var newOutcomes = new List<CalculatedOutcome>();

        foreach (var entry in pool.Entries)
        {
            if (existingBetIds.Contains(entry.BetId))
            {
                continue;
            }

            var isWinner = entry.HorseId == winnerHorseId;
            var entryOdds = oddsByHorse.GetValueOrDefault(entry.HorseId);
            var outcome = new CalculatedOutcome
            {
                Id = Guid.NewGuid(),
                BetId = entry.BetId,
                UserId = entry.UserId,
                RaceId = entry.RaceId,
                HorseId = entry.HorseId,
                Outcome = isWinner ? "WON" : "LOST",
                PayoutAmount = isWinner ? Math.Round(entry.Amount * entryOdds, 2) : 0m,
                Odds = entryOdds,
                CreatedAt = DateTimeOffset.UtcNow
            };

            _db.Outcomes.Add(outcome);
            newOutcomes.Add(outcome);
        }

        pool.Status = PoolStatus.Settled;
        pool.UpdatedAt = finishedAt;
        await _db.SaveChangesAsync(cancellationToken);

        if (eventId.HasValue)
        {
            await MarkProcessedAsync(eventId.Value, cancellationToken);
        }

        foreach (var outcome in newOutcomes)
        {
            await PublishBetCalculatedAsync(outcome, cancellationToken);
        }

        return newOutcomes.Count > 0;
    }

    private async Task MarkProcessedAsync(Guid eventId, CancellationToken cancellationToken)
    {
        _db.ProcessedEvents.Add(new ProcessedEvent
        {
            EventId = eventId,
            ProcessedAt = DateTimeOffset.UtcNow
        });

        try
        {
            await _db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException)
        {
            // Событие уже отмечено обработанным параллельным потребителем.
            _db.ChangeTracker.Clear();
        }
    }

    private async Task<RaceInfo?> TryGetRaceAsync(int raceId, CancellationToken cancellationToken)
    {
        try
        {
            return await _raceClient.GetRaceAsync(raceId, cancellationToken);
        }
        catch (DomainException ex)
        {
            _logger.LogWarning(ex, "Не удалось получить заезд {RaceId} из race-service; используем данные события", raceId);
            return null;
        }
    }

    private async Task<IReadOnlyDictionary<int, string>> TryGetHorseNamesAsync(int raceId, CancellationToken cancellationToken)
    {
        var race = await TryGetRaceAsync(raceId, cancellationToken);
        return race?.Horses.ToDictionary(x => x.Id, x => x.Name) ?? new Dictionary<int, string>();
    }

    private static IReadOnlyList<HorseOddsDto> BuildOdds(
        IEnumerable<PoolEntry> entries,
        decimal totalPool,
        IReadOnlyDictionary<int, string> names)
    {
        return entries
            .GroupBy(x => x.HorseId)
            .Select(group =>
            {
                var stake = group.Sum(x => x.Amount);
                var odds = stake > 0 ? Math.Round(totalPool / stake, 2) : 0m;
                var name = names.TryGetValue(group.Key, out var horseName) ? horseName : $"Horse #{group.Key}";
                return new HorseOddsDto(group.Key, name, stake, odds);
            })
            .OrderBy(x => x.HorseId)
            .ToList();
    }

    private async Task PublishPoolRecalculatedAsync(
        BetPool pool,
        IReadOnlyList<HorseOddsDto> odds,
        CancellationToken cancellationToken)
    {
        var payload = new PoolRecalculatedPayload(pool.RaceId, pool.TotalPool, odds
            .Select(x => new HorseOddsPayload(x.HorseId, x.HorseName, x.StakeAmount, x.Odds))
            .ToList());

        await TryPublishAsync(EventTopology.BetExchange, EventTopology.PoolRecalculated, payload, cancellationToken);
    }

    private async Task PublishBetCalculatedAsync(CalculatedOutcome outcome, CancellationToken cancellationToken)
    {
        var payload = new BetCalculatedPayload(
            outcome.BetId,
            outcome.UserId,
            outcome.RaceId,
            outcome.Outcome,
            outcome.PayoutAmount,
            outcome.Odds);

        await TryPublishAsync(EventTopology.BetExchange, EventTopology.BetCalculated, payload, cancellationToken);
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
            _logger.LogError(ex, "Не удалось опубликовать событие {RoutingKey}", routingKey);
        }
    }
}
