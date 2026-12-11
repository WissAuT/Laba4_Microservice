using NotificationService.Services;
using Shared.Events;
using Shared.Messaging;

namespace NotificationService.Consumers;

/// <summary>
/// Подписки notification-service: BetPlaced и PayoutProcessed -> постановка уведомлений в очередь.
/// </summary>
public sealed class NotificationConsumersHostedService : BackgroundService
{
    private readonly IEventBus _eventBus;
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<NotificationConsumersHostedService> _logger;

    public NotificationConsumersHostedService(
        IEventBus eventBus,
        IServiceScopeFactory scopeFactory,
        ILogger<NotificationConsumersHostedService> logger)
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
            EventTopology.Queues.NotificationBetPlaced,
            HandleBetPlacedAsync,
            stoppingToken);

        await SubscribeWithRetryAsync<PayoutProcessedPayload>(
            EventTopology.PayoutExchange,
            EventTopology.PayoutProcessed,
            EventTopology.Queues.NotificationPayoutProcessed,
            HandlePayoutProcessedAsync,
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
        var manager = scope.ServiceProvider.GetRequiredService<NotificationManager>();
        await manager.HandleBetPlacedAsync(envelope, cancellationToken);
    }

    private async Task HandlePayoutProcessedAsync(EventEnvelope<PayoutProcessedPayload> envelope, CancellationToken cancellationToken)
    {
        using var scope = _scopeFactory.CreateScope();
        var manager = scope.ServiceProvider.GetRequiredService<NotificationManager>();
        await manager.HandlePayoutProcessedAsync(envelope, cancellationToken);
    }
}
