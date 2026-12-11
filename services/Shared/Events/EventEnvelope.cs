namespace Shared.Events;

/// <summary>
/// Общий конверт события, который публикуется в RabbitMQ.
/// Поля соответствуют требованию лабораторной №3: eventId, eventType,
/// occurredAt, schemaVersion, payload (+ correlationId для трассировки).
/// </summary>
public sealed record EventEnvelope<T>(
    Guid EventId,
    string EventType,
    int SchemaVersion,
    DateTimeOffset OccurredAt,
    Guid CorrelationId,
    T Payload)
{
    public static EventEnvelope<T> Create(string eventType, T payload, Guid? correlationId = null, int schemaVersion = 1)
        => new(Guid.NewGuid(), eventType, schemaVersion, DateTimeOffset.UtcNow, correlationId ?? Guid.NewGuid(), payload);
}
