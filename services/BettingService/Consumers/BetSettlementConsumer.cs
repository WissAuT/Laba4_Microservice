using BettingService.Data;
using Shared.Events;
using Shared.Messaging;

namespace BettingService.Consumers;

/// <summary>
/// Обновляет статус ставки по событию bet.calculated от totalizator-service.
/// </summary>
public sealed class BetSettlementConsumer : BackgroundService
{
    private readonly IEventBus _eventBus;
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<BetSettlementConsumer> _logger;

    public BetSettlementConsumer(
        IEventBus eventBus,
        IServiceScopeFactory scopeFactory,
        ILogger<BetSettlementConsumer> logger)
    {
        _eventBus = eventBus;
        _scopeFactory = scopeFactory;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await _eventBus.SubscribeAsync<BetCalculatedPayload>(
                    EventTopology.BetExchange,
                    EventTopology.BetCalculated,
                    EventTopology.Queues.BettingBetCalculated,
                    HandleAsync,
                    stoppingToken);
                break;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Не удалось подписаться на bet.calculated; повтор через 5 секунд");
                await Task.Delay(TimeSpan.FromSeconds(5), stoppingToken);
            }
        }

        try
        {
            await Task.Delay(Timeout.Infinite, stoppingToken);
        }
        catch (OperationCanceledException)
        {
            // Штатная остановка.
        }
    }

    private async Task HandleAsync(EventEnvelope<BetCalculatedPayload> envelope, CancellationToken cancellationToken)
    {
        using var scope = _scopeFactory.CreateScope();
        var repository = scope.ServiceProvider.GetRequiredService<IBetRepository>();
        var payload = envelope.Payload;

        var bet = await repository.FindByIdAsync(payload.BetId, cancellationToken);
        if (bet is null)
        {
            _logger.LogWarning("Ставка {BetId} из bet.calculated не найдена", payload.BetId);
            return;
        }

        var newStatus = string.Equals(payload.Outcome, "WON", StringComparison.OrdinalIgnoreCase)
            ? BetStatus.Won
            : BetStatus.Lost;

        if (bet.Status == newStatus)
        {
            return;
        }

        if (bet.Status != BetStatus.Accepted)
        {
            // Отменённую ставку не переводим в WON/LOST.
            return;
        }

        bet.Status = newStatus;
        bet.UpdatedAt = DateTimeOffset.UtcNow;
        await repository.SaveChangesAsync(cancellationToken);

        _logger.LogInformation("Ставка {BetId} рассчитана: {Status}, выплата {Payout}",
            bet.Id, newStatus, payload.PayoutAmount);
    }
}
