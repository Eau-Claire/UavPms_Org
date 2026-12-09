using System;
using System.Linq;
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
using UavPms.NotificationService.Domain.Interfaces.Repositories;
using UavPms.NotificationService.Domain.Interfaces.Services;
using UavPms.Shared.Contracts.Events;

namespace UavPms.NotificationService.Infrastructure.Messaging;

public class MaintenanceTicketAssignedConsumer : BackgroundService
{
    private const string QueueName = EventTopologyConstants.Queues.NotificationsTicketAssign + ".v2";
    private static readonly TimeSpan ReconnectDelay = TimeSpan.FromSeconds(5);
    private readonly ILogger<MaintenanceTicketAssignedConsumer> _logger;
    private readonly RabbitMqConnection _rabbitMqConnection;
    private readonly IServiceScopeFactory _scopeFactory;

    public MaintenanceTicketAssignedConsumer(
        ILogger<MaintenanceTicketAssignedConsumer> logger,
        RabbitMqConnection rabbitMqConnection,
        IServiceScopeFactory scopeFactory)
    {
        _logger = logger;
        _rabbitMqConnection = rabbitMqConnection;
        _scopeFactory = scopeFactory;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _logger.LogInformation("MaintenanceTicketAssignedConsumer is starting...");

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                var connection = await _rabbitMqConnection.CreateConnectionAsync(stoppingToken);
                await using var channel = await connection.CreateChannelAsync(cancellationToken: stoppingToken);

                await NotificationDelivery.DeclareAsync(channel, QueueName, stoppingToken, EventTopologyConstants.RoutingKeys.MaintenanceTicketAssigned);

                var disconnected = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                channel.ChannelShutdownAsync += (_, _) => { disconnected.TrySetResult(); return Task.CompletedTask; };

                var consumer = new AsyncEventingBasicConsumer(channel);
                consumer.ReceivedAsync += (_, ea) => NotificationDelivery.HandleAsync(connection, channel, ea,
                    QueueName, _scopeFactory, _logger, async services =>
                    {
                        var body = ea.Body.ToArray();
                        var json = Encoding.UTF8.GetString(body);
                        var ticketEvent = JsonSerializer.Deserialize<MaintenanceTicketAssignedEvent>(json);

                        if (ticketEvent != null && ticketEvent.AssignedToUserId != Guid.Empty)
                        {
                            _logger.LogInformation("Received MaintenanceTicketAssignedEvent for ticket {TicketCode} to user {UserId}",
                                ticketEvent.TicketCode, ticketEvent.AssignedToUserId);
                            var notificationRepo = services.GetRequiredService<INotificationRepository>();
                            var existing = (await notificationRepo.FindAsync(n =>
                                n.UserId == ticketEvent.AssignedToUserId &&
                                n.ReferenceId == ticketEvent.TicketId &&
                                n.ReferenceType == "MaintenanceTicket"))?.OrderByDescending(x => x.SentAt).FirstOrDefault();

                            if (existing != null)
                            {
                                var realtimeService = services.GetRequiredService<IRealtimeNotificationService>();
                                await realtimeService.SendToUserAsync(existing.UserId, existing, stoppingToken);
                            }
                            else
                            {
                                var mediator = services.GetRequiredService<ISender>();
                                await mediator.Send(new CreateNotificationCommand(
                                    ticketEvent.AssignedToUserId,
                                    "TicketAssigned",
                                    "MaintenanceTicket",
                                    ticketEvent.TicketId,
                                    $"Phiếu bảo dưỡng mới: {ticketEvent.TicketCode}",
                                    $"Bạn đã được phân công xử lý phiếu bảo dưỡng '{ticketEvent.TicketCode}'. Mức độ ưu tiên: {ticketEvent.Priority}. {ticketEvent.AnomalyDescription}"
                                ), stoppingToken);
                            }
                        }
                    }, stoppingToken);

                await channel.BasicConsumeAsync(
                    queue: QueueName,
                    autoAck: false,
                    consumer: consumer,
                    cancellationToken: stoppingToken);

                _logger.LogInformation("MaintenanceTicketAssignedConsumer is now listening on queue '{QueueName}'",
                    QueueName);

                await disconnected.Task.WaitAsync(stoppingToken);
                _logger.LogWarning("MaintenanceTicketAssignedConsumer RabbitMQ connection lost; reconnecting.");
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                _logger.LogInformation("MaintenanceTicketAssignedConsumer is stopping.");
                break;
            }
            catch (Exception ex)
            {
                _logger.LogWarning("MaintenanceTicketAssignedConsumer disconnected; retrying in {DelaySeconds}s. Error: {ErrorType}", ReconnectDelay.TotalSeconds, ex.GetType().Name);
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
