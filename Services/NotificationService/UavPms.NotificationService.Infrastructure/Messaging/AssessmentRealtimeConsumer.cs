using System;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;
using UavPms.NotificationService.Domain.Interfaces.Services;
using UavPms.Shared.Contracts.Events;

namespace UavPms.NotificationService.Infrastructure.Messaging;

public class AssessmentRealtimeConsumer : BackgroundService
{
    private static readonly TimeSpan ReconnectDelay = TimeSpan.FromSeconds(5);
    private readonly ILogger<AssessmentRealtimeConsumer> _logger;
    private readonly RabbitMqConnection _rabbitMqConnection;
    private readonly IServiceScopeFactory _scopeFactory;

    private const string QueueName = "notification.assessment-realtime" + ".v2";
    private const string RoutingKey = "identity.event.assessmentrealtimeintegrationevent";

    public AssessmentRealtimeConsumer(
        ILogger<AssessmentRealtimeConsumer> logger,
        RabbitMqConnection rabbitMqConnection,
        IServiceScopeFactory scopeFactory)
    {
        _logger = logger;
        _rabbitMqConnection = rabbitMqConnection;
        _scopeFactory = scopeFactory;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _logger.LogInformation("AssessmentRealtimeConsumer is starting...");

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                var connection = await _rabbitMqConnection.CreateConnectionAsync(stoppingToken);
                await using var channel = await connection.CreateChannelAsync(cancellationToken: stoppingToken);

                await NotificationDelivery.DeclareAsync(channel, QueueName, stoppingToken, RoutingKey);

                var disconnected = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                channel.ChannelShutdownAsync += (_, _) => { disconnected.TrySetResult(); return Task.CompletedTask; };

                var consumer = new AsyncEventingBasicConsumer(channel);
                consumer.ReceivedAsync += (_, ea) => NotificationDelivery.HandleAsync(connection, channel, ea,
                    QueueName, _scopeFactory, _logger, async services =>
                    {
                    var body = ea.Body.ToArray();
                    var json = Encoding.UTF8.GetString(body);
                    var realtimeEvent = JsonSerializer.Deserialize<AssessmentRealtimeIntegrationEvent>(json, new JsonSerializerOptions
                    {
                        PropertyNameCaseInsensitive = true
                    });

                    if (realtimeEvent?.Event != null && !string.IsNullOrWhiteSpace(realtimeEvent.Event.AssessmentId))
                    {
                        var evt = realtimeEvent.Event;
                        _logger.LogInformation("Received AssessmentRealtimeIntegrationEvent for assessment {AssessmentId}, type {Type}", evt.AssessmentId, evt.Type);
                        var realtimeService = services.GetRequiredService<IRealtimeNotificationService>();
                        await realtimeService.SendAssessmentEventAsync(evt, stoppingToken);
                    }
                    }, stoppingToken);

                await channel.BasicConsumeAsync(
                    queue: QueueName,
                    autoAck: false,
                    consumer: consumer,
                    cancellationToken: stoppingToken);

                _logger.LogInformation("AssessmentRealtimeConsumer is now listening on queue '{QueueName}'", QueueName);

                await disconnected.Task.WaitAsync(stoppingToken);
                _logger.LogWarning("AssessmentRealtimeConsumer RabbitMQ connection lost; reconnecting.");
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                _logger.LogInformation("AssessmentRealtimeConsumer is stopping.");
                break;
            }
            catch (Exception ex)
            {
                _logger.LogWarning("AssessmentRealtimeConsumer disconnected; retrying in {DelaySeconds}s. Error: {ErrorType}", ReconnectDelay.TotalSeconds, ex.GetType().Name);
            }

            if (!stoppingToken.IsCancellationRequested)
            {
                try
                {
                    await Task.Delay(ReconnectDelay, stoppingToken);
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    break;
                }
            }
        }
    }
}
