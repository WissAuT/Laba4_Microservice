using Shared.Events;
using Shared.Messaging;
using TotalizatorService.Services;

namespace TotalizatorService.Consumers;

/// <summary>
/// Подписки totalizator-service: BetPlaced -> пересчёт пула, RaceFinished -> расчёт ставок.
/// </summary>
public sealed class TotalizatorConsumersHostedService : BackgroundService
{
    private readonly IEventBus _eventBus;
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<TotalizatorConsumersHostedService> _logger;

    public TotalizatorConsumersHostedService(
        IEventBus eventBus,
        IServiceScopeFactory scopeFactory,
        ILogger<TotalizatorConsumersHostedService> logger)
    {
        _eventBus = eventBus;
        _scopeFactory = scopeFactory;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await SubscribeWithRetryAsync<BetPlacedPayload>(
            EventTopology.BetExchange,
            EventTopology.BetPlaced,
            EventTopology.Queues.TotalizatorBetPlaced,
            HandleBetPlacedAsync,
            stoppingToken);

        await SubscribeWithRetryAsync<BetCancelledPayload>(
            EventTopology.BetExchange,
            EventTopology.BetCancelled,
            EventTopology.Queues.TotalizatorBetCancelled,
            HandleBetCancelledAsync,
            stoppingToken);

        await SubscribeWithRetryAsync<RaceFinishedPayload>(
            EventTopology.RaceExchange,
            EventTopology.RaceFinished,
            EventTopology.Queues.TotalizatorRaceFinished,
            HandleRaceFinishedAsync,
            stoppingToken);

        try
        {
            await Task.Delay(Timeout.Infinite, stoppingToken);
        }
        catch (OperationCanceledException)
        {
            // Штатная остановка.
        }
    }

    private async Task SubscribeWithRetryAsync<T>(
        string exchange,
        string routingKey,
        string queue,
        Func<EventEnvelope<T>, CancellationToken, Task> handler,
        CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await _eventBus.SubscribeAsync(exchange, routingKey, queue, handler, stoppingToken);
                return;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Не удалось подписаться на {Exchange}/{RoutingKey}; повтор через 5 секунд",
                    exchange, routingKey);
                await Task.Delay(TimeSpan.FromSeconds(5), stoppingToken);
            }
        }
    }

    private async Task HandleBetPlacedAsync(EventEnvelope<BetPlacedPayload> envelope, CancellationToken cancellationToken)
    {
        using var scope = _scopeFactory.CreateScope();
        var poolService = scope.ServiceProvider.GetRequiredService<PoolService>();
        await poolService.HandleBetPlacedAsync(envelope, cancellationToken);
    }

    private async Task HandleBetCancelledAsync(EventEnvelope<BetCancelledPayload> envelope, CancellationToken cancellationToken)
    {
        using var scope = _scopeFactory.CreateScope();
        var poolService = scope.ServiceProvider.GetRequiredService<PoolService>();
        await poolService.HandleBetCancelledAsync(envelope, cancellationToken);
    }

    private async Task HandleRaceFinishedAsync(EventEnvelope<RaceFinishedPayload> envelope, CancellationToken cancellationToken)
    {
        using var scope = _scopeFactory.CreateScope();
        var poolService = scope.ServiceProvider.GetRequiredService<PoolService>();
        var payload = envelope.Payload;

        await poolService.SettleRaceAsync(
            payload.RaceId,
            payload.WinnerHorseId,
            payload.FinishedAt,
            envelope.EventId,
            cancellationToken);
    }
}
