using System.Collections.Concurrent;
using System.Text.Json;
using Shared.Events;
using Shared.Json;

namespace Shared.Messaging;

/// <summary>
/// In-memory брокер для unit/integration-тестов и локального запуска без RabbitMQ.
/// Поддерживает topic-подобные routing keys с '*' и '#'.
/// </summary>
public sealed class InMemoryEventBus : IEventBus
{
    private readonly ConcurrentDictionary<string, List<(string Pattern, Func<string, CancellationToken, Task> Handler)>> _subscriptions = new();

    public async Task PublishAsync<T>(string exchange, string routingKey, EventEnvelope<T> envelope, CancellationToken cancellationToken = default)
    {
        var json = JsonSerializer.Serialize(envelope, JsonDefaults.Options);

        if (!_subscriptions.TryGetValue(exchange, out var handlers))
        {
            return;
        }

        foreach (var (pattern, handler) in handlers.ToArray())
        {
            if (TopicMatches(pattern, routingKey))
            {
                await handler(json, cancellationToken);
            }
        }
    }

    public Task SubscribeAsync<T>(
        string exchange,
        string routingKey,
        string queue,
        Func<EventEnvelope<T>, CancellationToken, Task> handler,
        CancellationToken cancellationToken = default)
    {
        var list = _subscriptions.GetOrAdd(exchange, _ => new List<(string, Func<string, CancellationToken, Task>)>());
        list.Add((routingKey, async (json, ct) =>
        {
            var envelope = JsonSerializer.Deserialize<EventEnvelope<T>>(json, JsonDefaults.Options)
                           ?? throw new InvalidOperationException("Не удалось десериализовать событие");
            await handler(envelope, ct);
        }));

        return Task.CompletedTask;
    }

    private static bool TopicMatches(string pattern, string routingKey)
    {
        if (pattern == routingKey || pattern == "#")
        {
            return true;
        }

        var patternParts = pattern.Split('.');
        var keyParts = routingKey.Split('.');
        var i = 0;

        foreach (var part in patternParts)
        {
            if (part == "#")
            {
                return true;
            }

            if (i >= keyParts.Length)
            {
                return false;
            }

            if (part != "*" && part != keyParts[i])
            {
                return false;
            }

            i++;
        }

        return i == keyParts.Length;
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}
