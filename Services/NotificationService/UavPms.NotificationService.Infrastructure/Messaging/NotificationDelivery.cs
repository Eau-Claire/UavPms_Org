using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;
using UavPms.NotificationService.Infrastructure.Persistence;
using UavPms.Shared.Contracts.Events;

namespace UavPms.NotificationService.Infrastructure.Messaging;

public static class NotificationDelivery
{
    public const ushort Prefetch = 10;
    public const int RetryLimit = 3;
    public const int RetryDelayMs = 15000;
    private const string RetryHeader = "x-uav-retry";
    private const string RouteHeader = "x-uav-original-routing-key";

    public static async Task DeclareAsync(IChannel channel, string queue, CancellationToken ct, params string[] routes)
    {
        var dlx = queue + ".dlx";
        await channel.ExchangeDeclareAsync(dlx, ExchangeType.Direct, durable: true, cancellationToken: ct);
        await channel.QueueDeclareAsync(queue + ".dead", true, false, false, cancellationToken: ct);
        await channel.QueueBindAsync(queue + ".dead", dlx, queue, cancellationToken: ct);
        await channel.QueueDeclareAsync(queue + ".retry", true, false, false,
            new Dictionary<string, object?> { ["x-message-ttl"] = RetryDelayMs, ["x-dead-letter-exchange"] = "",
                ["x-dead-letter-routing-key"] = queue }, cancellationToken: ct);
        var options = new Dictionary<string, object?> { ["x-dead-letter-exchange"] = dlx, ["x-dead-letter-routing-key"] = queue };
        await RabbitMqExchangeBinding.DeclareAndBindDualExchangeAsync(channel, queue, options, ct, routes);
        await channel.BasicQosAsync(0, Prefetch, false, ct);
    }

    public static string OriginalRoute(BasicDeliverEventArgs delivery)
        => delivery.BasicProperties.Headers?.TryGetValue(RouteHeader, out var raw) == true && raw is byte[] bytes
            ? Encoding.UTF8.GetString(bytes) : delivery.RoutingKey;

    public static async Task HandleAsync(IConnection connection, IChannel consumer, BasicDeliverEventArgs delivery,
        string queue, IServiceScopeFactory scopes, ILogger logger, Func<IServiceProvider, Task> handle, CancellationToken ct)
    {
        try
        {
            await ApplyOnceAsync(scopes, EventId(delivery), queue, handle, ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { return; }
        catch (Exception ex)
        {
            logger.LogWarning("Notification consumer {Consumer} failed ({ErrorType})", queue, ex.GetType().Name);
            await RetryOrParkAsync(connection, consumer, delivery, queue, logger, ct);
            return;
        }
        await consumer.BasicAckAsync(delivery.DeliveryTag, false, ct);
    }

    public static async Task ApplyOnceAsync(IServiceScopeFactory scopes, Guid eventId, string queue,
        Func<IServiceProvider, Task> handle, CancellationToken ct)
    {
        using var strategyScope = scopes.CreateScope();
        var strategyDb = strategyScope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        await strategyDb.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            await using var scope = scopes.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            await using var transaction = await db.Database.BeginTransactionAsync(ct);
            var now = DateTime.UtcNow;
            var inserted = await db.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO "ProcessedInboxEvents" ("EventId", "ConsumerName", "ProcessedAt")
                VALUES ({eventId}, {queue}, {now})
                ON CONFLICT ("EventId", "ConsumerName") DO NOTHING
                """, ct);
            if (inserted != 0)
            {
                scope.ServiceProvider.GetRequiredService<BrokerDeliveryScope>().IsActive = true;
                await handle(scope.ServiceProvider);
            }
            await transaction.CommitAsync(ct);
        });
    }

    public static async Task RetryOrParkAsync(IConnection connection, IChannel consumer, BasicDeliverEventArgs delivery,
        string queue, ILogger logger, CancellationToken ct)
    {
        var count = ReadRetryCount(delivery);
        var target = queue + (count < RetryLimit ? ".retry" : ".dead");
        var props = new BasicProperties
        {
            Persistent = true, ContentType = "application/json", MessageId = delivery.BasicProperties.MessageId,
            Headers = new Dictionary<string, object?> { [RetryHeader] = count + 1, [RouteHeader] = OriginalRoute(delivery) }
        };
        try
        {
            await using var publisher = await RabbitMqTransport.ConfirmChannelAsync(connection, ct);
            await publisher.BasicPublishAsync("", target, true, props, delivery.Body, ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { return; }
        catch (Exception ex)
        {
            logger.LogWarning("Notification retry publish unavailable for {Consumer} ({ErrorType})", queue, ex.GetType().Name);
            await Task.Delay(TimeSpan.FromSeconds(1), ct);
            await consumer.BasicNackAsync(delivery.DeliveryTag, false, true, ct);
            return;
        }
        await consumer.BasicAckAsync(delivery.DeliveryTag, false, ct);
    }

    private static int ReadRetryCount(BasicDeliverEventArgs delivery)
        => delivery.BasicProperties.Headers?.TryGetValue(RetryHeader, out var count) == true && count is int value ? value : 0;

    private static Guid EventId(BasicDeliverEventArgs delivery)
    {
        using var payload = JsonDocument.Parse(delivery.Body);
        if (payload.RootElement.ValueKind == JsonValueKind.Object &&
            (payload.RootElement.TryGetProperty("EventId", out var id) || payload.RootElement.TryGetProperty("eventId", out id)) &&
            id.ValueKind == JsonValueKind.String && id.TryGetGuid(out var eventId) && eventId != Guid.Empty)
            return eventId;
        if (Guid.TryParse(delivery.BasicProperties.MessageId, out var headerId) && headerId != Guid.Empty)
            return headerId;
        // Old publishers did not always provide an ID; preserve a stable identity on replay.
        return new Guid(SHA256.HashData(delivery.Body.Span).AsSpan(0, 16));
    }
}

// Scoped to one Rabbit delivery transaction. HTTP scopes keep best-effort SignalR behavior.
public sealed class BrokerDeliveryScope
{
    public bool IsActive { get; internal set; }
}