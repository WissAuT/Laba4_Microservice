using PayoutService.Contracts;
using PayoutService.Services;
using Shared.Events;
using Shared.Messaging;

namespace PayoutService.Consumers;

/// <summary>
/// Подписки payout-service: BetCalculated -> выплата/списание, BetCancelled -> снятие холда.
/// </summary>
public sealed class PayoutConsumersHostedService : BackgroundService
{
    private readonly IEventBus _eventBus;
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<PayoutConsumersHostedService> _logger;

    public PayoutConsumersHostedService(
        IEventBus eventBus,
        IServiceScopeFactory scopeFactory,
        ILogger<PayoutConsumersHostedService> logger)
    {
        _eventBus = eventBus;
        _scopeFactory = scopeFactory;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await SubscribeWithRetryAsync<BetCalculatedPayload>(
            EventTopology.BetExchange,
            EventTopology.BetCalculated,
            EventTopology.Queues.PayoutBetCalculated,
            HandleBetCalculatedAsync,
            stoppingToken);

        await SubscribeWithRetryAsync<BetCancelledPayload>(
            EventTopology.BetExchange,
            EventTopology.BetCancelled,
            EventTopology.Queues.PayoutBetCancelled,
            HandleBetCancelledAsync,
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

    private async Task HandleBetCalculatedAsync(EventEnvelope<BetCalculatedPayload> envelope, CancellationToken cancellationToken)
    {
        using var scope = _scopeFactory.CreateScope();
        var walletService = scope.ServiceProvider.GetRequiredService<WalletService>();
        var payload = envelope.Payload;

        if (string.Equals(payload.Outcome, "WON", StringComparison.OrdinalIgnoreCase))
        {
            await walletService.CreditPayoutAsync(
                new PayoutRequest(payload.BetId, payload.UserId, payload.PayoutAmount),
                $"payout-{payload.BetId}",
                cancellationToken);
        }
        else
        {
            await walletService.SettleLossAsync(payload.BetId, payload.UserId, cancellationToken);
        }
    }

    private async Task HandleBetCancelledAsync(EventEnvelope<BetCancelledPayload> envelope, CancellationToken cancellationToken)
    {
        using var scope = _scopeFactory.CreateScope();
        var walletService = scope.ServiceProvider.GetRequiredService<WalletService>();
        var payload = envelope.Payload;

        await walletService.ReleaseAsync(
            new ReleaseRequest(payload.BetId, payload.Reason),
            $"cancel-{payload.BetId}",
            cancellationToken);
    }
}
