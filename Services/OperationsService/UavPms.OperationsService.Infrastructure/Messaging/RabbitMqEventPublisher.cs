using System;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using RabbitMQ.Client;
using UavPms.OperationsService.Domain.Contracts;
using UavPms.OperationsService.Domain.Interfaces.Services;
using UavPms.Shared.Contracts.Events;

namespace UavPms.OperationsService.Infrastructure.Messaging;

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
        if (@event is InspectionMediaUploadedEvent)
            return EventTopologyConstants.RoutingKeys.InspectionMediaUploaded;

        if (@event is MissionDispatchedEvent)
            return EventTopologyConstants.RoutingKeys.MissionDispatched;

        if (@event is MaintenanceTicketAssignedEvent)
            return EventTopologyConstants.RoutingKeys.MaintenanceTicketAssigned;

        if (@event is AiDetectionCompletedEvent)
            return EventTopologyConstants.RoutingKeys.AiDetectionCompleted;

        var baseRoutingKey = $"identity.event.{eventName.ToLowerInvariant()}";
        if (@event is AIAnalysisRequestedEvent aiAnalysisRequestedEvent)
        {
            var runtime = ResolveAiRuntime(aiAnalysisRequestedEvent.PreferredModel);
            var media = string.Equals(aiAnalysisRequestedEvent.MediaType, "Video", StringComparison.OrdinalIgnoreCase)
                ? "video"
                : "image";
            return $"{baseRoutingKey}.{runtime}.{media}";
        }

        return baseRoutingKey;
    }

    private static string ResolveAiRuntime(string? preferredModel)
    {
        if (string.Equals(preferredModel, "YOLO11", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(preferredModel, "EDGE", StringComparison.OrdinalIgnoreCase))
        {
            return "edge";
        }

        return "server";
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