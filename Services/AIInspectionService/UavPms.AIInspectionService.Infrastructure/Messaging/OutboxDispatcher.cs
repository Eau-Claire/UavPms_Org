using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using UavPms.AIInspectionService.Domain.Contracts;
using UavPms.AIInspectionService.Domain.Interfaces.Services;
using UavPms.AIInspectionService.Infrastructure.Persistence;
using UavPms.Shared.Contracts.Events;

namespace UavPms.AIInspectionService.Infrastructure.Messaging;

public sealed class OutboxDispatcher : BackgroundService
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<OutboxDispatcher> _logger;
    public OutboxDispatcher(IServiceScopeFactory scopeFactory, ILogger<OutboxDispatcher> logger)
    { _scopeFactory = scopeFactory; _logger = logger; }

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
        var owned = db.OutboxMessages.Where(row => row.MessageType == nameof(DefectDetectedEvent) ||
            row.MessageType == nameof(AiDetectionCompletedEvent) || row.MessageType == nameof(AIAnalysisStatusChangedEvent));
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
        nameof(DefectDetectedEvent) => Send(
            JsonSerializer.Deserialize<DefectDetectedEvent>(payload) ?? throw new JsonException("Invalid defect outbox payload.")),
        nameof(AiDetectionCompletedEvent) => Send(
            JsonSerializer.Deserialize<AiDetectionCompletedEvent>(payload) ?? throw new JsonException("Invalid AI detection completed outbox payload.")),
        nameof(AIAnalysisStatusChangedEvent) => Send(
            JsonSerializer.Deserialize<AIAnalysisStatusChangedEvent>(payload) ?? throw new JsonException("Invalid status outbox payload.")),
        _ => throw new InvalidOperationException($"Unsupported outbox message type {messageType}.")
        };
    }
}
