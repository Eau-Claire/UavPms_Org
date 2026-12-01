using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using UavPms.OperationsService.Domain.Interfaces.Services;
using UavPms.OperationsService.Infrastructure.Persistence;
using UavPms.Shared.Contracts.Events;

namespace UavPms.OperationsService.Infrastructure.Messaging;

public sealed class OutboxDispatcher : BackgroundService
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<OutboxDispatcher> _logger;
    public OutboxDispatcher(IServiceScopeFactory scopeFactory, ILogger<OutboxDispatcher> logger)
    { _scopeFactory = scopeFactory; _logger = logger; }

    // OutboxMessages is shared with AIInspectionService, whose own dispatcher publishes these types
    // with the right AI routing. Publishing them here would send them via the generic fallback and lose them.
    public static readonly string[] AiInspectionOwnedMessageTypes =
    [
        "AIAnalysisRequestedEvent",
        "DefectDetectedEvent",
        "AiDetectionCompletedEvent",
        "AIAnalysisStatusChangedEvent"
    ];

    public static IQueryable<OutboxMessage> PendingForDispatch(IQueryable<OutboxMessage> outbox) =>
        outbox.Where(x => x.PublishedAt == null && !AiInspectionOwnedMessageTypes.Contains(x.MessageType))
            .OrderBy(x => x.OccurredAt);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                using var scope = _scopeFactory.CreateScope();
                var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
                var publisher = scope.ServiceProvider.GetRequiredService<IEventPublisher>();
                var messages = await PendingForDispatch(db.OutboxMessages).Take(20).ToListAsync(stoppingToken);
                foreach (var message in messages)
                {
                    try
                    {
                        await PublishAsync(publisher, message.MessageType, message.Payload);
                        message.PublishedAt = DateTime.UtcNow;

                    }
                    catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                    {
                        throw;
                    }
                    catch (Exception ex)
                    {
                        message.Attempts++;
                        message.LastError = ex.Message.Length > 2000 ? ex.Message[..2000] : ex.Message;
                        _logger.LogWarning(ex, "Failed to publish outbox message {MessageId} of type {MessageType}", message.Id, message.MessageType);
                    }
                }

                if (messages.Count > 0)
                    await db.SaveChangesAsync(stoppingToken);

                await Task.Delay(TimeSpan.FromSeconds(2), stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Outbox dispatch iteration failed; retrying after a bounded delay.");
                try
                {
                    await Task.Delay(TimeSpan.FromSeconds(10), stoppingToken);
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    break;
                }
            }
        }
    }

    private static Task PublishAsync(IEventPublisher publisher, string messageType, string payload) => messageType switch
    {
        nameof(InspectionMediaUploadedEvent) => publisher.PublishAsync(
            JsonSerializer.Deserialize<InspectionMediaUploadedEvent>(payload)
            ?? throw new JsonException("Invalid inspection media outbox payload.")),

        nameof(MissionDispatchedEvent) => publisher.PublishAsync(
            JsonSerializer.Deserialize<MissionDispatchedEvent>(payload)
            ?? throw new JsonException("Invalid mission dispatched outbox payload.")),

        nameof(NotificationPushEvent) => publisher.PublishAsync(
            JsonSerializer.Deserialize<NotificationPushEvent>(payload)
            ?? throw new JsonException("Invalid notification push outbox payload.")),

        nameof(MaintenanceTicketAssignedEvent) => publisher.PublishAsync(
            JsonSerializer.Deserialize<MaintenanceTicketAssignedEvent>(payload)
            ?? throw new JsonException("Invalid maintenance ticket assigned outbox payload.")),

        nameof(MaintenanceTicketRealtimeEvent) => publisher.PublishAsync(
            JsonSerializer.Deserialize<MaintenanceTicketRealtimeEvent>(payload)
            ?? throw new JsonException("Invalid maintenance ticket realtime outbox payload.")),

        "MissionCreatedFromAssessment" or nameof(MissionCreatedFromAssessmentEvent) => publisher.PublishAsync(
            JsonSerializer.Deserialize<MissionCreatedFromAssessmentEvent>(payload)
            ?? throw new JsonException("Invalid mission created from assessment outbox payload.")),

        nameof(MissionCreatedEvent) => publisher.PublishAsync(
            JsonSerializer.Deserialize<MissionCreatedEvent>(payload)
            ?? throw new JsonException("Invalid mission created outbox payload.")),

        _ => publisher.PublishAsync(
            JsonSerializer.Deserialize<Dictionary<string, object>>(payload)
            ?? new Dictionary<string, object>())
    };
}
