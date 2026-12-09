using System;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using RabbitMQ.Client;
using UavPms.AIInspectionService.Domain.Contracts;
using UavPms.AIInspectionService.Domain.Interfaces.Services;
using UavPms.Shared.Contracts.Events;

namespace UavPms.AIInspectionService.Infrastructure.Messaging;

public class RabbitMqEventPublisher : IEventPublisher, IOutboxEventPublisher
{
    private readonly RabbitMqConnection _rabbitMqConnection;
    private readonly ILogger<RabbitMqEventPublisher> _logger;

    public RabbitMqEventPublisher(RabbitMqConnection rabbitMqConnection, ILogger<RabbitMqEventPublisher> logger)
    {
        _rabbitMqConnection = rabbitMqConnection;
        _logger = logger;
    }

    private static string GetRoutingKey<T>(string eventName, T @event) where T : class
    {
        if (@event is AiDetectionCompletedEvent)
            return EventTopologyConstants.RoutingKeys.AiDetectionCompleted;

        if (@event is DefectDetectedEvent)
            return EventTopologyConstants.RoutingKeys.AiDetectionCompleted;

        var baseRoutingKey = $"identity.event.{eventName.ToLowerInvariant()}";
        return baseRoutingKey;
    }

    public Task PublishAsync<T>(T message) where T : class => SendAsync(message, null, CancellationToken.None);

    public Task PublishAsync<T>(T message, Guid eventId, CancellationToken ct) where T : class
        => SendAsync(message, eventId, ct);

    private async Task SendAsync<T>(T message, Guid? eventId, CancellationToken ct) where T : class
    {
        var eventName = message.GetType().Name;
        try
        {
            await _rabbitMqConnection.Transport.PublishAsync(message, GetRoutingKey(eventName, message), eventId, ct);
        }
        catch (Exception ex)
        {
            _logger.LogWarning("RabbitMQ publish failed for {EventType} ({FailureType})", eventName, ex.GetType().Name);
            throw;
        }
    }
}