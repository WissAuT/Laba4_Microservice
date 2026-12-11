using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;
using Shared.Events;
using Shared.Json;

namespace Shared.Messaging;

/// <summary>
/// Реальная реализация брокера на RabbitMQ (topic exchange, durable queues, DLQ-подобная
/// обработка через nack без requeue при ошибке десериализации/обработки).
/// </summary>
public sealed class RabbitMqEventBus : IEventBus
{
    private readonly RabbitMqOptions _options;
    private readonly ILogger<RabbitMqEventBus> _logger;
    private readonly SemaphoreSlim _publishLock = new(1, 1);
    private readonly List<IModel> _consumerChannels = new();

    private IConnection? _connection;
    private IModel? _publishChannel;

    public RabbitMqEventBus(IOptions<RabbitMqOptions> options, ILogger<RabbitMqEventBus> logger)
    {
        _options = options.Value;
        _logger = logger;
    }

    private async Task EnsureConnectedAsync(CancellationToken cancellationToken)
    {
        if (_connection is { IsOpen: true })
        {
            return;
        }

        await _publishLock.WaitAsync(cancellationToken);
        try
        {
            if (_connection is { IsOpen: true })
            {
                return;
            }

            var factory = new ConnectionFactory
            {
                HostName = _options.Host,
                Port = _options.Port,
                UserName = _options.UserName,
                Password = _options.Password,
                VirtualHost = _options.VirtualHost,
                DispatchConsumersAsync = true,
                AutomaticRecoveryEnabled = true,
                NetworkRecoveryInterval = TimeSpan.FromSeconds(5)
            };

            _connection = factory.CreateConnection("laba4-service");
            _publishChannel = _connection.CreateModel();
            _publishChannel.ConfirmSelect();
            _logger.LogInformation("Подключение к RabbitMQ установлено: {Host}:{Port}", _options.Host, _options.Port);
        }
        finally
        {
            _publishLock.Release();
        }
    }

    public async Task PublishAsync<T>(string exchange, string routingKey, EventEnvelope<T> envelope, CancellationToken cancellationToken = default)
    {
        await EnsureConnectedAsync(cancellationToken);

        var json = JsonSerializer.Serialize(envelope, JsonDefaults.Options);
        var body = Encoding.UTF8.GetBytes(json);

        await _publishLock.WaitAsync(cancellationToken);
        try
        {
            var channel = _publishChannel!;
            channel.ExchangeDeclare(exchange, ExchangeType.Topic, durable: true, autoDelete: false);
            var props = channel.CreateBasicProperties();
            props.Persistent = true;
            props.ContentType = "application/json";
            props.MessageId = envelope.EventId.ToString();
            props.CorrelationId = envelope.CorrelationId.ToString();
            props.Type = envelope.EventType;

            channel.BasicPublish(exchange, routingKey, props, body);
            channel.WaitForConfirmsOrDie(TimeSpan.FromSeconds(5));
            _logger.LogInformation("Событие {EventType} опубликовано в {Exchange}/{RoutingKey} (eventId={EventId})",
                envelope.EventType, exchange, routingKey, envelope.EventId);
        }
        finally
        {
            _publishLock.Release();
        }
    }

    public Task SubscribeAsync<T>(
        string exchange,
        string routingKey,
        string queue,
        Func<EventEnvelope<T>, CancellationToken, Task> handler,
        CancellationToken cancellationToken = default)
    {
        // Подписка выполняется синхронно на старте сервиса. Соединение создаём заранее.
        EnsureConnectedAsync(cancellationToken).GetAwaiter().GetResult();

        var channel = _connection!.CreateModel();
        _consumerChannels.Add(channel);

        channel.ExchangeDeclare(exchange, ExchangeType.Topic, durable: true, autoDelete: false);
        channel.QueueDeclare(queue, durable: true, exclusive: false, autoDelete: false);
        channel.QueueBind(queue, exchange, routingKey);
        channel.BasicQos(0, prefetchCount: 1, global: false);

        var consumer = new AsyncEventingBasicConsumer(channel);
        consumer.Received += async (_, ea) =>
        {
            try
            {
                var json = Encoding.UTF8.GetString(ea.Body.ToArray());
                var envelope = JsonSerializer.Deserialize<EventEnvelope<T>>(json, JsonDefaults.Options)
                               ?? throw new InvalidOperationException("Не удалось десериализовать событие");

                await handler(envelope, cancellationToken);
                channel.BasicAck(ea.DeliveryTag, multiple: false);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Ошибка обработки события из очереди {Queue}; сообщение отклонено", queue);
                channel.BasicNack(ea.DeliveryTag, multiple: false, requeue: false);
            }
        };

        channel.BasicConsume(queue, autoAck: false, consumer: consumer);
        _logger.LogInformation("Подписка на {Exchange}/{RoutingKey} -> очередь {Queue} активна", exchange, routingKey, queue);
        return Task.CompletedTask;
    }

    public async ValueTask DisposeAsync()
    {
        foreach (var channel in _consumerChannels)
        {
            try { channel.Dispose(); } catch { /* ignore */ }
        }

        _publishChannel?.Dispose();
        _connection?.Dispose();
        _publishLock.Dispose();
        await Task.CompletedTask;
    }
}
