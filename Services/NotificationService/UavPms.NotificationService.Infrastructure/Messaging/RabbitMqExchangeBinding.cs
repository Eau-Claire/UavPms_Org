using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using RabbitMQ.Client;
using UavPms.Shared.Contracts.Events;

namespace UavPms.NotificationService.Infrastructure.Messaging;

public static class RabbitMqExchangeBinding
{
    public static Task DeclareAndBindDualExchangeAsync(IChannel channel, string queueName,
        CancellationToken cancellationToken, params string[] routingKeys)
        => DeclareAndBindDualExchangeAsync(channel, queueName, null, cancellationToken, routingKeys);

    public static async Task DeclareAndBindDualExchangeAsync(IChannel channel, string queueName,
        IDictionary<string, object?>? arguments, CancellationToken cancellationToken, params string[] routingKeys)
    {
        await channel.ExchangeDeclareAsync(EventTopologyConstants.Exchange, ExchangeType.Topic, true, false, cancellationToken: cancellationToken);
        await channel.ExchangeDeclareAsync(EventTopologyConstants.LegacyExchange, ExchangeType.Topic, true, false, cancellationToken: cancellationToken);
        await channel.QueueDeclareAsync(queueName, true, false, false, arguments, cancellationToken: cancellationToken);
        foreach (var routingKey in routingKeys)
        {
            await channel.QueueBindAsync(queueName, EventTopologyConstants.Exchange, routingKey, cancellationToken: cancellationToken);
            await channel.QueueBindAsync(queueName, EventTopologyConstants.LegacyExchange, routingKey, cancellationToken: cancellationToken);
        }
    }
}