using Shared.Events;

namespace Shared.Messaging;

/// <summary>
/// Абстракция брокера. В production используется RabbitMQ, в тестах — InMemoryEventBus.
/// </summary>
public interface IEventBus : IAsyncDisposable
{
    Task PublishAsync<T>(string exchange, string routingKey, EventEnvelope<T> envelope, CancellationToken cancellationToken = default);

    Task SubscribeAsync<T>(
        string exchange,
        string routingKey,
        string queue,
        Func<EventEnvelope<T>, CancellationToken, Task> handler,
        CancellationToken cancellationToken = default);
}
