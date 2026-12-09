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
using UavPms.Shared.Contracts.Events;
using UavPms.NotificationService.Domain.Interfaces.Services;

namespace UavPms.NotificationService.Infrastructure.Messaging;

public class DefectDetectedConsumer : BackgroundService
{
    private static readonly TimeSpan ReconnectDelay = TimeSpan.FromSeconds(5);
    private readonly ILogger<DefectDetectedConsumer> _logger;
    private readonly RabbitMqConnection _rabbitMqConnection;
    private readonly IServiceScopeFactory _scopeFactory;

    private const string ExchangeName = EventTopologyConstants.Exchange;
    private const string QueueName = EventTopologyConstants.Queues.NotificationsDefectAlert + ".v2";
    private const string RoutingKey = EventTopologyConstants.RoutingKeys.AiDetectionCompleted;
    private const string LegacyRoutingKey = EventTopologyConstants.RoutingKeys.LegacyDefectDetected;

    public DefectDetectedConsumer(
        ILogger<DefectDetectedConsumer> logger,
        RabbitMqConnection rabbitMqConnection,
        IServiceScopeFactory scopeFactory)
    {
        _logger = logger;
        _rabbitMqConnection = rabbitMqConnection;
        _scopeFactory = scopeFactory;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _logger.LogInformation("DefectDetectedConsumer is starting...");

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                var connection = await _rabbitMqConnection.CreateConnectionAsync(stoppingToken);
                await using var channel = await connection.CreateChannelAsync(cancellationToken: stoppingToken);

                await NotificationDelivery.DeclareAsync(channel, QueueName, stoppingToken, RoutingKey, LegacyRoutingKey);

                var disconnected = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                channel.ChannelShutdownAsync += (_, _) => { disconnected.TrySetResult(); return Task.CompletedTask; };

                var consumer = new AsyncEventingBasicConsumer(channel);
                consumer.ReceivedAsync += (_, ea) => NotificationDelivery.HandleAsync(connection, channel, ea,
                    QueueName, _scopeFactory, _logger, async services =>
                    {
                    var body = ea.Body.ToArray();
                    var json = Encoding.UTF8.GetString(body);

                    // Sự kiện xác nhận defect (DefectDetectedEvent) đi chung routing key nhưng không mang AnomalyId /
                    // IsEmergencyClass, nên notifier tự bỏ qua: Analyst vừa xác nhận thì không cần tự báo lại.
                    var detection = JsonSerializer.Deserialize<AiDetectionCompletedEvent>(json);
                    if (detection != null)
                    {
                        var aiResultNotifier = services.GetRequiredService<IAiResultNotifier>();
                        await aiResultNotifier.NotifyEmergencyDefectAsync(detection, stoppingToken);
                    }
                    }, stoppingToken);

                await channel.BasicConsumeAsync(
                    queue: QueueName,
                    autoAck: false,
                    consumer: consumer,
                    cancellationToken: stoppingToken);

                _logger.LogInformation("DefectDetectedConsumer is now listening on queue '{QueueName}'", QueueName);

                await disconnected.Task.WaitAsync(stoppingToken);
                _logger.LogWarning("DefectDetectedConsumer RabbitMQ connection lost; reconnecting.");
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                _logger.LogInformation("DefectDetectedConsumer is stopping.");
                break;
            }
            catch (Exception ex)
            {
                _logger.LogWarning("DefectDetectedConsumer disconnected; retrying in {DelaySeconds}s. Error: {ErrorType}", ReconnectDelay.TotalSeconds, ex.GetType().Name);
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
