using System;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using MediatR;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;
using UavPms.NotificationService.Application.Features.Notifications.Commands.CreateNotification;
using UavPms.Shared.Contracts.Events;

namespace UavPms.NotificationService.Infrastructure.Messaging;

public class MissionDispatchedConsumer : BackgroundService
{
    private const string QueueName = EventTopologyConstants.Queues.NotificationsMissionDispatch + ".v2";
    private static readonly TimeSpan ReconnectDelay = TimeSpan.FromSeconds(5);
    private readonly ILogger<MissionDispatchedConsumer> _logger;
    private readonly RabbitMqConnection _rabbitMqConnection;
    private readonly IServiceScopeFactory _scopeFactory;

    public MissionDispatchedConsumer(
        ILogger<MissionDispatchedConsumer> logger,
        RabbitMqConnection rabbitMqConnection,
        IServiceScopeFactory scopeFactory)
    {
        _logger = logger;
        _rabbitMqConnection = rabbitMqConnection;
        _scopeFactory = scopeFactory;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _logger.LogInformation("MissionDispatchedConsumer is starting...");

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                var connection = await _rabbitMqConnection.CreateConnectionAsync(stoppingToken);
                await using var channel = await connection.CreateChannelAsync(cancellationToken: stoppingToken);

                await NotificationDelivery.DeclareAsync(channel, QueueName, stoppingToken, EventTopologyConstants.RoutingKeys.MissionDispatched);

                var disconnected = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                channel.ChannelShutdownAsync += (_, _) => { disconnected.TrySetResult(); return Task.CompletedTask; };

                var consumer = new AsyncEventingBasicConsumer(channel);
                consumer.ReceivedAsync += (_, ea) => NotificationDelivery.HandleAsync(connection, channel, ea,
                    QueueName, _scopeFactory, _logger, async services =>
                    {
                        var body = ea.Body.ToArray();
                        var json = Encoding.UTF8.GetString(body);
                        var dispatchedEvent = JsonSerializer.Deserialize<MissionDispatchedEvent>(json);

                        if (dispatchedEvent != null)
                        {
                            _logger.LogInformation("Received MissionDispatchedEvent for mission {MissionId} ({MissionCode})",
                                dispatchedEvent.MissionId, dispatchedEvent.MissionCode);
                            var mediator = services.GetRequiredService<ISender>();

                            // Notify each assigned pilot
                            if (dispatchedEvent.AssignedPilotIds != null)
                            {
                                foreach (var pilotId in dispatchedEvent.AssignedPilotIds)
                                {
                                    await mediator.Send(new CreateNotificationCommand(
                                        pilotId,
                                        "MissionDispatched",
                                        "Mission",
                                        dispatchedEvent.MissionId,
                                        "Nhiệm vụ đã được điều phối thực hiện",
                                        $"Nhiệm vụ '{dispatchedEvent.MissionCode}' ({dispatchedEvent.Title}) đã hoàn tất thẩm định điều kiện bay và sẵn sàng cất cánh."
                                    ), stoppingToken);
                                }
                            }

                            // Notify manager
                            if (dispatchedEvent.ManagerId != Guid.Empty)
                            {
                                await mediator.Send(new CreateNotificationCommand(
                                    dispatchedEvent.ManagerId,
                                    "MissionDispatched",
                                    "Mission",
                                    dispatchedEvent.MissionId,
                                    "Điều phối nhiệm vụ thành công",
                                    $"Nhiệm vụ '{dispatchedEvent.MissionCode}' đã được điều phối thành công sang trạng thái thực địa."
                                ), stoppingToken);
                            }
                        }
                    }, stoppingToken);

                await channel.BasicConsumeAsync(
                    queue: QueueName,
                    autoAck: false,
                    consumer: consumer,
                    cancellationToken: stoppingToken);

                _logger.LogInformation("MissionDispatchedConsumer is now listening on queue '{QueueName}'",
                    QueueName);

                await disconnected.Task.WaitAsync(stoppingToken);
                _logger.LogWarning("MissionDispatchedConsumer RabbitMQ connection lost; reconnecting.");
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                _logger.LogInformation("MissionDispatchedConsumer is stopping.");
                break;
            }
            catch (Exception ex)
            {
                _logger.LogWarning("MissionDispatchedConsumer disconnected; retrying in {DelaySeconds}s. Error: {ErrorType}", ReconnectDelay.TotalSeconds, ex.GetType().Name);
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
