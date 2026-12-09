using DotNet.Testcontainers.Builders;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using RabbitMQ.Client;
using UavPms.NotificationService.API.Hubs;
using UavPms.NotificationService.API.Services;
using UavPms.NotificationService.Domain.Interfaces.Services;
using UavPms.NotificationService.Infrastructure.Messaging;
using UavPms.Shared.Contracts.Events;
using OpsConnection = UavPms.OperationsService.Infrastructure.Messaging.RabbitMqConnection;
using OpsPublisher = UavPms.OperationsService.Infrastructure.Messaging.RabbitMqEventPublisher;

namespace UavPms.AIInspectionService.IntegrationTests;

[Collection("Be213Rabbit")]
public sealed class Be213SignalRRetryRegressionTests(Be213PostgresFixture fixture)
{
    [Fact]
    public async Task ActualSignalRFailureRollsBackAndRetriesThenCommits()
    {
        const string queue = "notification.push-notification.v2";
        const string route = "identity.event.notificationpushevent";
        await using var broker = new ContainerBuilder("rabbitmq:3-management-alpine")
            .WithEnvironment("RABBITMQ_DEFAULT_USER", "isolated")
            .WithEnvironment("RABBITMQ_DEFAULT_PASS", "isolated-test-only")
            .WithPortBinding(5672, true)
            .WithWaitStrategy(Wait.ForUnixContainer().UntilMessageIsLogged("Server startup complete"))
            .Build();
        await broker.StartAsync();
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ConnectionStrings:DefaultConnection"] = fixture.ConnectionString,
            ["RabbitMQ:HostName"] = broker.Hostname,
            ["RabbitMQ:Port"] = broker.GetMappedPublicPort(5672).ToString(),
            ["RabbitMQ:UserName"] = "isolated",
            ["RabbitMQ:Password"] = "isolated-test-only"
        }).Build();

        var user = Guid.NewGuid();
        var email = $"{user:N}@be213.test";
        await using var db = fixture.CreateOpsContext();
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO "Users" ("Id", "FullName", "Email", "Phone", "Status", "IsEmailVerified", "PasswordHash", "CreatedAt", "IsDeleted")
            VALUES ({user}, 'BE213', {email}, '', 'Active', true, 'x', now(), false)
            """);

        var sendAttempts = 0;
        var failHub = 1;
        var proxy = new Mock<IClientProxy>();
        proxy.Setup(p => p.SendCoreAsync(It.IsAny<string>(), It.IsAny<object?[]>(), It.IsAny<CancellationToken>()))
            .Returns(() =>
            {
                Interlocked.Increment(ref sendAttempts);
                return Volatile.Read(ref failHub) == 1
                    ? Task.FromException(new IOException("Test-only SignalR transport failure"))
                    : Task.CompletedTask;
            });
        var clients = new Mock<IHubClients>();
        clients.Setup(c => c.Group(It.IsAny<string>())).Returns(proxy.Object);
        var hub = new Mock<IHubContext<NotificationHub>>();
        hub.SetupGet(h => h.Clients).Returns(clients.Object);
        var registry = new Mock<INotificationConnectionRegistry>();
        registry.Setup(r => r.GetConnections(It.IsAny<string>())).Returns(Array.Empty<string>());

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<IConfiguration>(configuration);
        UavPms.NotificationService.Infrastructure.DependencyInjection.AddInfrastructure(services, configuration);
        services.AddSingleton(hub.Object);
        services.AddSingleton(registry.Object);
        services.AddScoped<IRealtimeNotificationService, RealtimeNotificationService>();
        await using var provider = services.BuildServiceProvider();
        var connection = provider.GetRequiredService<RabbitMqConnection>();
        await using var channel = await (await connection.CreateConnectionAsync()).CreateChannelAsync();
        await NotificationDelivery.DeclareAsync(channel, queue, CancellationToken.None, route);
        // An HTTP-created scope remains best-effort even when the underlying hub throws.
        await using (var httpScope = provider.CreateAsyncScope())
        {
            var direct = httpScope.ServiceProvider.GetRequiredService<IRealtimeNotificationService>();
            await direct.SendToUserAsync(user, new UavPms.NotificationService.Domain.Entities.Notification());
        }
        Assert.Equal(1, Interlocked.Exchange(ref sendAttempts, 0));

        using var consumer = new NotificationPushConsumer(NullLogger<NotificationPushConsumer>.Instance,
            connection, provider.GetRequiredService<IServiceScopeFactory>());
        await consumer.StartAsync(CancellationToken.None);

        var eventId = Guid.NewGuid();
        var notificationId = Guid.NewGuid();
        try
        {
            await using var pubConnection = new OpsConnection(configuration);
            var publisher = new OpsPublisher(pubConnection, NullLogger<OpsPublisher>.Instance);
            await publisher.PublishAsync(new NotificationPushEvent
            {
                UserId = user, NotificationId = notificationId, Title = "Test transient SignalR"
            }, eventId, CancellationToken.None);

            await UntilAsync(async () =>
            {
                var retry = await channel.QueueDeclarePassiveAsync(queue + ".retry");
                var inbox = await db.ProcessedInboxEvents.AnyAsync(e => e.EventId == eventId);
                Assert.False(inbox, "A failed broker-context SignalR send must not commit the inbox.");
                return retry.MessageCount == 1;
            }, TimeSpan.FromSeconds(25));
            Assert.False(await db.Notifications.AnyAsync(n => n.Id == notificationId));
            Assert.Equal(1, Volatile.Read(ref sendAttempts));

            Volatile.Write(ref failHub, 0);
            await UntilAsync(() => db.ProcessedInboxEvents.AnyAsync(e => e.EventId == eventId && e.ConsumerName == queue),
                TimeSpan.FromSeconds(25));
            Assert.Equal(1, await db.Notifications.CountAsync(n => n.Id == notificationId));
            Assert.Equal(2, Volatile.Read(ref sendAttempts));
            Assert.Equal(0u, (await channel.QueueDeclarePassiveAsync(queue + ".retry")).MessageCount);
            Assert.Equal(0u, (await channel.QueueDeclarePassiveAsync(queue + ".dead")).MessageCount);
        }
        finally { await consumer.StopAsync(CancellationToken.None); }
        // Stopping closes the consuming channel: an unacknowledged delivery would be requeued.
        Assert.Equal(0u, (await channel.QueueDeclarePassiveAsync(queue)).MessageCount);
    }

    private static async Task UntilAsync(Func<Task<bool>> condition, TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < deadline)
        {
            if (await condition()) return;
            await Task.Delay(150);
        }
        Assert.Fail("Timed out waiting for isolated SignalR/RabbitMQ retry state.");
    }
}