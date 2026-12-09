using System;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using RabbitMQ.Client.Exceptions;
using UavPms.IdentityService.Domain.Contracts;
using UavPms.IdentityService.Domain.Interfaces.Services;
using UavPms.Shared.Contracts.Events;

namespace UavPms.IdentityService.Infrastructure.Messaging;

public class RabbitMqEventPublisher : IEventPublisher
{
    private readonly RabbitMqConnection _rabbitMqConnection;
    private readonly ILogger<RabbitMqEventPublisher> _logger;

    public RabbitMqEventPublisher(RabbitMqConnection rabbitMqConnection, ILogger<RabbitMqEventPublisher> logger)
    {
        _rabbitMqConnection = rabbitMqConnection;
        _logger = logger;
    }

    private static string GetRoutingKey(string eventName)
        => $"identity.event.{eventName.ToLowerInvariant()}";

    public async Task PublishAsync<T>(T message) where T : class
    {
        var eventName = message.GetType().Name;
        try
        {
            await _rabbitMqConnection.Transport.PublishAsync(message, GetRoutingKey(eventName));
        }
        catch (PublishException ex) when (message is OtpGenerated && ex.IsReturn)
        {
            // The OTP email is sent directly; this legacy event has no consumer.
            _logger.LogInformation("OTP_LEGACY_EVENT_UNROUTED");
        }
        catch (Exception ex)
        {
            _logger.LogWarning("RabbitMQ publish failed for {EventType} ({FailureType})", eventName, ex.GetType().Name);
            throw;
        }
    }
}