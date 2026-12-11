using Microsoft.EntityFrameworkCore;
using NotificationService.Data;

namespace NotificationService.Consumers;

/// <summary>
/// Имитация фоновой доставки: QUEUED -> SENT. В реальном сервисе здесь был бы
/// вызов push/email/SMS-провайдера.
/// </summary>
public sealed class NotificationDeliveryWorker : BackgroundService
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<NotificationDeliveryWorker> _logger;

    public NotificationDeliveryWorker(IServiceScopeFactory scopeFactory, ILogger<NotificationDeliveryWorker> logger)
    {
        _scopeFactory = scopeFactory;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                using var scope = _scopeFactory.CreateScope();
                var db = scope.ServiceProvider.GetRequiredService<NotificationDbContext>();
                var queued = await db.Notifications
                    .Where(x => x.Status == NotificationStatus.Queued)
                    .ToListAsync(stoppingToken);

                if (queued.Count > 0)
                {
                    foreach (var notification in queued)
                    {
                        notification.Status = NotificationStatus.Sent;
                    }

                    await db.SaveChangesAsync(stoppingToken);
                    _logger.LogInformation("Доставлено уведомлений: {Count}", queued.Count);
                }
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Ошибка фоновой доставки уведомлений");
            }

            await Task.Delay(TimeSpan.FromSeconds(2), stoppingToken);
        }
    }
}
