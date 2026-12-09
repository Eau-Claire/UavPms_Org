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
            try { await RunBatchAsync(DateTime.UtcNow, stoppingToken); }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            catch (Exception ex)
            {
                _logger.LogWarning("Outbox dispatch iteration failed ({ErrorType})", ex.GetType().Name);
            }
            await Task.Delay(TimeSpan.FromSeconds(2), stoppingToken);
        }
    }

    public async Task<int> RunBatchAsync(DateTime utcNow, CancellationToken ct)
    {
        using var scope = _scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var publisher = scope.ServiceProvider.GetRequiredService<IEventPublisher>();
        var owned = db.OutboxMessages.Where(row => !AiInspectionOwnedMessageTypes.Contains(row.MessageType));
        var rows = await OutboxRetry.Due(owned, utcNow).OrderBy(row => row.OccurredAt).ThenBy(row => row.Id)
            .Take(20).ToListAsync(ct);
        foreach (var row in rows)
        {
            try
            {
                if (publisher is IOutboxEventPublisher confirmed)
                    await DispatchAsync(publisher, row.MessageType, row.Payload, confirmed, row.Id, ct);
                else
                    await PublishAsync(publisher, row.MessageType, row.Payload);
                OutboxRetry.Publish(row, utcNow);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch (Exception ex)
            {
                OutboxRetry.Fail(row, utcNow, ex.GetType().Name);
                _logger.LogWarning("Outbox message {MessageId} attempt {Attempts} failed ({ErrorType}); parked: {Parked}",
                    row.Id, row.Attempts, row.LastError, row.DeadLetteredAt.HasValue);
            }
        }
        if (rows.Count != 0)
            await db.SaveChangesAsync(ct);
        return rows.Count;
    }
    private static Task PublishAsync(IEventPublisher publisher, string messageType, string payload)
        => DispatchAsync(publisher, messageType, payload, null, Guid.Empty, CancellationToken.None);

    private static Task DispatchAsync(IEventPublisher publisher, string messageType, string payload,
        IOutboxEventPublisher? confirmed, Guid eventId, CancellationToken ct)
    {
        Task Send<T>(T message) where T : class
            => confirmed == null ? publisher.PublishAsync(message) : confirmed.PublishAsync(message, eventId, ct);

        return messageType switch
    {
        nameof(InspectionMediaUploadedEvent) => Send(
            JsonSerializer.Deserialize<InspectionMediaUploadedEvent>(payload)
            ?? throw new JsonException("Invalid inspection media outbox payload.")),

        nameof(MissionDispatchedEvent) => Send(
            JsonSerializer.Deserialize<MissionDispatchedEvent>(payload)
            ?? throw new JsonException("Invalid mission dispatched outbox payload.")),

        nameof(NotificationPushEvent) => Send(
            JsonSerializer.Deserialize<NotificationPushEvent>(payload)
            ?? throw new JsonException("Invalid notification push outbox payload.")),

        nameof(MaintenanceTicketAssignedEvent) => Send(
            JsonSerializer.Deserialize<MaintenanceTicketAssignedEvent>(payload)
            ?? throw new JsonException("Invalid maintenance ticket assigned outbox payload.")),

        nameof(MaintenanceTicketRealtimeEvent) => Send(
            JsonSerializer.Deserialize<MaintenanceTicketRealtimeEvent>(payload)
            ?? throw new JsonException("Invalid maintenance ticket realtime outbox payload.")),

        "MissionCreatedFromAssessment" or nameof(MissionCreatedFromAssessmentEvent) => Send(
            JsonSerializer.Deserialize<MissionCreatedFromAssessmentEvent>(payload)
            ?? throw new JsonException("Invalid mission created from assessment outbox payload.")),

        nameof(MissionCreatedEvent) => Send(
            JsonSerializer.Deserialize<MissionCreatedEvent>(payload)
            ?? throw new JsonException("Invalid mission created outbox payload.")),

        _ => throw new InvalidOperationException("Unsupported outbox message type.")
            };
    }
}
