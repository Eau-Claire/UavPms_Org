using System.Text.Json;
using RabbitMQ.Client;

namespace UavPms.Shared.Contracts.Events;

/// <summary>One broker connection per service; channels are owned by their callers.</summary>
public sealed class RabbitMqTransport(ConnectionFactory factory) : IAsyncDisposable
{
    private readonly SemaphoreSlim _gate = new(1);
    private IConnection? _connection;

    public async Task<IConnection> ConnectionAsync(CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct);
        try
        {
            if (_connection is { IsOpen: true })
                return _connection;
            if (_connection is not null)
                await _connection.DisposeAsync();
            _connection = await factory.CreateConnectionAsync(ct);
            return _connection;
        }
        finally { _gate.Release(); }
    }

    public async ValueTask DisposeAsync()
    {
        await _gate.WaitAsync();
        try
        {
            if (_connection is not null)
                await _connection.DisposeAsync();
            _connection = null;
        }
        finally { _gate.Release(); }
    }

    public async Task PublishAsync<T>(T message, string routingKey, Guid? eventId = null, CancellationToken ct = default)
    {
        var connection = await ConnectionAsync(ct);
        await using var channel = await ConfirmChannelAsync(connection, ct);
        await channel.ExchangeDeclareAsync(EventTopologyConstants.Exchange, ExchangeType.Topic, true, false, cancellationToken: ct);
        var payload = JsonSerializer.SerializeToUtf8Bytes(message);
        var props = new BasicProperties { Persistent = true, ContentType = "application/json" };
        if (eventId.HasValue)
            props.MessageId = eventId.Value.ToString("D");
        await channel.BasicPublishAsync(EventTopologyConstants.Exchange, routingKey, mandatory: true, props, payload, ct);
    }

    public static Task<IChannel> ConfirmChannelAsync(IConnection connection, CancellationToken ct = default)
        => connection.CreateChannelAsync(new CreateChannelOptions(publisherConfirmationsEnabled: true, publisherConfirmationTrackingEnabled: true), ct);
}