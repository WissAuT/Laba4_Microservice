using Microsoft.EntityFrameworkCore;
using NotificationService.Contracts;
using NotificationService.Data;
using Shared.Errors;
using Shared.Events;

namespace NotificationService.Services;

public sealed class NotificationManager
{
    private static readonly string[] AllowedChannels = ["PUSH", "EMAIL", "SMS"];

    private readonly NotificationDbContext _db;
    private readonly ILogger<NotificationManager> _logger;

    public NotificationManager(NotificationDbContext db, ILogger<NotificationManager> logger)
    {
        _db = db;
        _logger = logger;
    }

    public async Task<NotificationAccepted> SendAsync(
        SendNotificationRequest request,
        string idempotencyKey,
        CancellationToken cancellationToken)
    {
        var existing = await _db.Notifications
            .AsNoTracking()
            .SingleOrDefaultAsync(x => x.IdempotencyKey == idempotencyKey, cancellationToken);

        if (existing is not null)
        {
            return new NotificationAccepted(existing.Id, "ALREADY_QUEUED");
        }

        if (!AllowedChannels.Contains(request.Channel, StringComparer.OrdinalIgnoreCase))
        {
            throw new DomainException(400, "INVALID_CHANNEL", "Канал должен быть PUSH, EMAIL или SMS.");
        }

        if (string.IsNullOrWhiteSpace(request.Title) || string.IsNullOrWhiteSpace(request.Body))
        {
            throw new DomainException(400, "VALIDATION_ERROR", "Поля title и body обязательны.");
        }

        var notification = new NotificationLog
        {
            Id = Guid.NewGuid(),
            UserId = request.UserId,
            Channel = request.Channel.ToUpperInvariant(),
            Title = request.Title.Trim(),
            Body = request.Body.Trim(),
            Status = NotificationStatus.Queued,
            IdempotencyKey = idempotencyKey,
            CorrelationId = request.CorrelationId,
            CreatedAt = DateTimeOffset.UtcNow
        };

        _db.Notifications.Add(notification);
        await _db.SaveChangesAsync(cancellationToken);

        _logger.LogInformation("Уведомление {NotificationId} поставлено в очередь для {UserId}",
            notification.Id, notification.UserId);

        return new NotificationAccepted(notification.Id, "QUEUED");
    }

    public async Task<(IReadOnlyList<NotificationLog> Items, int Total)> ListAsync(
        Guid userId,
        int page,
        int size,
        CancellationToken cancellationToken)
    {
        var query = _db.Notifications.AsNoTracking().Where(x => x.UserId == userId);
        var total = await query.CountAsync(cancellationToken);
        var items = await query
            .OrderByDescending(x => x.CreatedAt)
            .Skip((page - 1) * size)
            .Take(size)
            .ToListAsync(cancellationToken);

        return (items, total);
    }

    public async Task HandleBetPlacedAsync(EventEnvelope<BetPlacedPayload> envelope, CancellationToken cancellationToken)
    {
        if (await _db.ProcessedEvents.AnyAsync(x => x.EventId == envelope.EventId, cancellationToken))
        {
            return;
        }

        var payload = envelope.Payload;
        _db.Notifications.Add(new NotificationLog
        {
            Id = Guid.NewGuid(),
            UserId = payload.UserId,
            Channel = "PUSH",
            Title = "Ставка принята",
            Body = $"Ставка {payload.Amount:0.00} ₽ на лошадь #{payload.HorseId} принята. Заезд {payload.RaceId}.",
            Status = NotificationStatus.Queued,
            CorrelationId = envelope.CorrelationId,
            CreatedAt = DateTimeOffset.UtcNow
        });

        _db.ProcessedEvents.Add(new ProcessedEvent { EventId = envelope.EventId, ProcessedAt = DateTimeOffset.UtcNow });
        await _db.SaveChangesAsync(cancellationToken);
    }

    public async Task HandlePayoutProcessedAsync(EventEnvelope<PayoutProcessedPayload> envelope, CancellationToken cancellationToken)
    {
        if (await _db.ProcessedEvents.AnyAsync(x => x.EventId == envelope.EventId, cancellationToken))
        {
            return;
        }

        var payload = envelope.Payload;
        _db.Notifications.Add(new NotificationLog
        {
            Id = Guid.NewGuid(),
            UserId = payload.UserId,
            Channel = "PUSH",
            Title = "Выигрыш зачислен",
            Body = $"На ваш кошелёк зачислен выигрыш {payload.Amount:0.00} ₽ по ставке {payload.BetId}.",
            Status = NotificationStatus.Queued,
            CorrelationId = envelope.CorrelationId,
            CreatedAt = DateTimeOffset.UtcNow
        });

        _db.ProcessedEvents.Add(new ProcessedEvent { EventId = envelope.EventId, ProcessedAt = DateTimeOffset.UtcNow });
        await _db.SaveChangesAsync(cancellationToken);
    }

    public static NotificationDto ToDto(NotificationLog notification) => new(
        notification.Id,
        notification.Channel,
        notification.Title,
        notification.Body,
        notification.Status,
        notification.CreatedAt);
}
