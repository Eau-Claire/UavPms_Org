using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Containers;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using UavPms.AIInspectionService.API.Controllers;
using System.Net.Http.Headers;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using NetTopologySuite.Geometries;
using RabbitMQ.Client;
using Testcontainers.PostgreSql;
using UavPms.OperationsService.Domain.Entities;
using UavPms.Shared.Contracts.Constants;
using UavPms.Shared.Contracts.Events;
using OpsDb = UavPms.OperationsService.Infrastructure.Persistence.ApplicationDbContext;
using OpsMessaging = UavPms.OperationsService.Infrastructure.Messaging;
using OpsPublisher = UavPms.OperationsService.Domain.Interfaces.Services.IEventPublisher;
using NoteMessaging = UavPms.NotificationService.Infrastructure.Messaging;
using Realtime = UavPms.NotificationService.Domain.Interfaces.Services.IRealtimeNotificationService;
using Note = UavPms.NotificationService.Domain.Entities.Notification;
using IdentityMessaging = UavPms.IdentityService.Infrastructure.Messaging;
using OtpGenerated = UavPms.IdentityService.Domain.Contracts.OtpGenerated;

namespace UavPms.AIInspectionService.IntegrationTests;

[CollectionDefinition("Be213Rabbit")]
public sealed class Be213RabbitCollection : ICollectionFixture<Be213PostgresFixture> { }

[Collection("Be213Rabbit")]
public sealed class Be213RabbitDeliveryGate5Tests(Be213PostgresFixture fixture)
{
    private const string PushQueue = "notification.push-notification.v2";
    private const string PushRoute = "identity.event.notificationpushevent";

    [Fact]
    public async Task ApprovalSurvivesBrokerOutageAndNotifiesManagerOnceAfterRestart()
    {
        await using var broker = Broker();
        await broker.StartAsync();
        var config = Configuration(broker);
        var port = broker.GetMappedPublicPort(5672);
        var manager = Guid.NewGuid();
        var actor = Guid.NewGuid();
        var anomaly = await SeedDefectAsync(manager, actor);
        using var client = fixture.Client(actor, UserRoles.SystemAdmin);

        Assert.Equal(0, (await broker.ExecAsync(["su-exec", "rabbitmq", "rabbitmqctl", "stop_app"])).ExitCode);
        var response = await client.PutAsJsonAsync($"/api/v1/anomalies/{anomaly}/validate",
            new { status = "Confirmed", analystNotes = "Confirmed in isolated test" });
        var payload = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == HttpStatusCode.OK, $"Approval status: {response.StatusCode}.");
        using var body = JsonDocument.Parse(payload);
        var ticket = Guid.Parse(body.RootElement.GetProperty("data").GetProperty("maintenanceTaskId").GetString()!);
        var now = DateTime.UtcNow;
        await using var dispatch = UseOperations(config);
        var dispatcher = Dispatcher(dispatch);
        await dispatcher.RunBatchAsync(now, CancellationToken.None);
        var (outbox, push) = await ReadTicketPushAsync(ticket);
        Assert.Null(outbox.PublishedAt);
        Assert.NotNull(outbox.NextAttemptAt);

        Assert.Equal(0, (await broker.ExecAsync(["su-exec", "rabbitmq", "rabbitmqctl", "start_app"])).ExitCode);
        await WaitAsync(async () => (await broker.ExecAsync(["su-exec", "rabbitmq", "rabbitmq-diagnostics", "-q", "check_port_connectivity"])).ExitCode == 0, TimeSpan.FromSeconds(30));
        Assert.Equal(port, broker.GetMappedPublicPort(5672));
        var received = new ConcurrentDictionary<Guid, int>();
        await using var notify = UseNotification(config, received);
        var noteConnection = await notify.GetRequiredService<NoteMessaging.RabbitMqConnection>().CreateConnectionAsync();
        await using var channel = await noteConnection.CreateChannelAsync();
        await NoteMessaging.NotificationDelivery.DeclareAsync(channel, PushQueue, CancellationToken.None, PushRoute);
        using var consumer = new NoteMessaging.NotificationPushConsumer(NullLogger<NoteMessaging.NotificationPushConsumer>.Instance,
            notify.GetRequiredService<NoteMessaging.RabbitMqConnection>(), notify.GetRequiredService<IServiceScopeFactory>());
        await consumer.StartAsync(CancellationToken.None);
        try
        {
            await dispatcher.RunBatchAsync(now.AddMinutes(10), CancellationToken.None);
            await WaitAsync(async () =>
            {
                await using var db = fixture.CreateOpsContext();
                return await db.ProcessedInboxEvents.AnyAsync(row => row.EventId == outbox.Id && row.ConsumerName == PushQueue);
            });

            Assert.Equal(manager, push.UserId);
            Assert.Equal(1, received[push.NotificationId]);
            Assert.NotNull((await ReadTicketPushAsync(ticket)).Row.PublishedAt);
            await using var scope = dispatch.CreateAsyncScope();
            var publisher = (IOutboxEventPublisher)scope.ServiceProvider.GetRequiredService<OpsPublisher>();
            await publisher.PublishAsync(push, outbox.Id, CancellationToken.None);
            await WaitAsync(async () => (await channel.QueueDeclarePassiveAsync(PushQueue)).MessageCount == 0);
            await Task.Delay(300);
            Assert.Equal(1, received[push.NotificationId]);
            await using var verify = fixture.CreateOpsContext();
            Assert.Equal(1, await verify.Notifications.CountAsync(n => n.Id == push.NotificationId && n.UserId == manager));
            Assert.Equal(1, await verify.ProcessedInboxEvents.CountAsync(row => row.EventId == outbox.Id && row.ConsumerName == PushQueue));
        }
        finally { await consumer.StopAsync(CancellationToken.None); }
    }

    [Fact]
    public async Task FailedNotificationRollsBackInboxAndReachesDeadQueueAfterRetries()
    {
        await using var broker = Broker();
        await broker.StartAsync();
        var config = Configuration(broker);
        await using var notify = UseNotification(config, new ConcurrentDictionary<Guid, int>());
        var nc = notify.GetRequiredService<NoteMessaging.RabbitMqConnection>();
        var connection = await nc.CreateConnectionAsync();
        await using var channel = await connection.CreateChannelAsync();
        await NoteMessaging.NotificationDelivery.DeclareAsync(channel, PushQueue, CancellationToken.None, PushRoute);
        using var consumer = new NoteMessaging.NotificationPushConsumer(NullLogger<NoteMessaging.NotificationPushConsumer>.Instance,
            nc, notify.GetRequiredService<IServiceScopeFactory>());
        await consumer.StartAsync(CancellationToken.None);
        var eventId = Guid.NewGuid();
        var notificationId = Guid.NewGuid();
        try
        {
            await using var dispatch = UseOperations(config);
            await using var scope = dispatch.CreateAsyncScope();
            var publisher = (IOutboxEventPublisher)scope.ServiceProvider.GetRequiredService<OpsPublisher>();
            await publisher.PublishAsync(new NotificationPushEvent
            {
                UserId = Guid.NewGuid(), NotificationId = notificationId, Title = "Test invalid user"
            }, eventId, CancellationToken.None);
            BasicGetResult? parked = null;
            await WaitAsync(async () => (parked = await channel.BasicGetAsync(PushQueue + ".dead", true)) != null,
                TimeSpan.FromSeconds(95));
            Assert.Equal(eventId.ToString(), parked!.BasicProperties.MessageId);
            Assert.Equal(NoteMessaging.NotificationDelivery.RetryLimit + 1, parked.BasicProperties.Headers!["x-uav-retry"]);
            await using var db = fixture.CreateOpsContext();
            Assert.False(await db.ProcessedInboxEvents.AnyAsync(row => row.EventId == eventId));
            Assert.False(await db.Notifications.AnyAsync(row => row.Id == notificationId));
        }
        finally { await consumer.StopAsync(CancellationToken.None); }
    }

    [Fact]
    public async Task PoisonOutboxRowGetsParkedAndLaterConfirmedRowIsDelivered()
    {
        await using var broker = Broker();
        await broker.StartAsync();
        var config = Configuration(broker);
        await using var dispatch = UseOperations(config);
        var connection = await dispatch.GetRequiredService<OpsMessaging.RabbitMqConnection>().CreateConnectionAsync();
        await using var channel = await connection.CreateChannelAsync();
        await channel.ExchangeDeclareAsync(EventTopologyConstants.Exchange, ExchangeType.Topic, true);
        var queue = (await channel.QueueDeclareAsync()).QueueName;
        await channel.QueueBindAsync(queue, EventTopologyConstants.Exchange, PushRoute);
        var now = DateTime.UtcNow;
        var poison = new OutboxMessage
        {
            Id = Guid.NewGuid(), MessageType = "UnknownType", Payload = "{}", OccurredAt = now.AddMinutes(-2),
            Attempts = OutboxRetry.AttemptLimit - 1
        };
        var good = new OutboxMessage
        {
            Id = Guid.NewGuid(), MessageType = nameof(NotificationPushEvent), Payload = JsonSerializer.Serialize(new NotificationPushEvent()),
            OccurredAt = now.AddMinutes(-1)
        };
        await using var db = fixture.CreateOpsContext();
        db.OutboxMessages.AddRange(poison, good);
        await db.SaveChangesAsync();
        await Dispatcher(dispatch).RunBatchAsync(now, CancellationToken.None);
        var parked = await db.OutboxMessages.AsNoTracking().SingleAsync(row => row.Id == poison.Id);
        Assert.NotNull(parked.DeadLetteredAt);
        Assert.Null(parked.PublishedAt);
        Assert.Equal(OutboxRetry.AttemptLimit, parked.Attempts);
        Assert.NotNull((await db.OutboxMessages.AsNoTracking().SingleAsync(row => row.Id == good.Id)).PublishedAt);
        BasicGetResult? received = null;
        await WaitAsync(async () =>
        {
            received = await channel.BasicGetAsync(queue, true);
            return received?.BasicProperties.MessageId == good.Id.ToString();
        });
    }

    [Fact]
    public async Task IdentityOnlyIgnoresReturnedLegacyOtpWithoutBinding()
    {
        await using var broker = Broker();
        await broker.StartAsync();
        var config = Configuration(broker);
        await using var connector = new IdentityMessaging.RabbitMqConnection(config);
        var publisher = new IdentityMessaging.RabbitMqEventPublisher(connector, NullLogger<IdentityMessaging.RabbitMqEventPublisher>.Instance);
        var otp = new OtpGenerated { Email = "isolated@example.invalid", ExpiryTime = DateTime.UtcNow.AddMinutes(5) };
        await publisher.PublishAsync(otp);
        await Assert.ThrowsAnyAsync<RabbitMQ.Client.Exceptions.PublishException>(() => publisher.PublishAsync(new NotificationPushEvent()));
        var connection = await connector.CreateConnectionAsync();
        Assert.Same(connection, await connector.CreateConnectionAsync());
        await using var channel = await connection.CreateChannelAsync();
        var queue = (await channel.QueueDeclareAsync()).QueueName;
        await channel.QueueBindAsync(queue, EventTopologyConstants.Exchange, "identity.event.otpgenerated");
        await publisher.PublishAsync(otp);
        Assert.NotNull(await channel.BasicGetAsync(queue, true));
    }

    private static IContainer Broker() => new ContainerBuilder("rabbitmq:3-management-alpine")
        .WithEnvironment("RABBITMQ_DEFAULT_USER", "isolated")
        .WithEnvironment("RABBITMQ_DEFAULT_PASS", "isolated-test-only")
        .WithPortBinding(5672, true)
        .WithWaitStrategy(Wait.ForUnixContainer().UntilMessageIsLogged("Server startup complete"))
        .Build();

    private IConfiguration Configuration(IContainer broker) => new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
    {
        ["RabbitMQ:HostName"] = broker.Hostname,
        ["RabbitMQ:Port"] = broker.GetMappedPublicPort(5672).ToString(),
        ["RabbitMQ:UserName"] = "isolated",
        ["RabbitMQ:Password"] = "isolated-test-only"
    }).Build();

    private ServiceProvider UseOperations(IConfiguration config)
    {
        var services = new ServiceCollection();
        services.AddDbContext<OpsDb>(options => options.UseNpgsql(fixture.ConnectionString, p => p.UseNetTopologySuite()));
        services.AddLogging();
        services.AddSingleton(new OpsMessaging.RabbitMqConnection(config));
        services.AddScoped<OpsPublisher, OpsMessaging.RabbitMqEventPublisher>();
        return services.BuildServiceProvider();
    }

    private ServiceProvider UseNotification(IConfiguration config, ConcurrentDictionary<Guid, int> received)
    {
        var services = new ServiceCollection();
        services.AddSingleton<IConfiguration>(config);
        var settings = new ConfigurationBuilder().AddConfiguration(config).AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ConnectionStrings:DefaultConnection"] = fixture.ConnectionString
        }).Build();
        UavPms.NotificationService.Infrastructure.DependencyInjection.AddInfrastructure(services, settings);
        services.AddLogging();
        var realtime = new Mock<Realtime>();
        realtime.Setup(x => x.SendToUserAsync(It.IsAny<Guid>(), It.IsAny<Note>(), It.IsAny<CancellationToken>()))
            .Callback<Guid, Note, CancellationToken>((_, n, _) => received.AddOrUpdate(n.Id, 1, (_, count) => count + 1))
            .Returns(Task.CompletedTask);
        services.AddSingleton(realtime.Object);
        return services.BuildServiceProvider();
    }

    private static OpsMessaging.OutboxDispatcher Dispatcher(IServiceProvider provider)
        => new(provider.GetRequiredService<IServiceScopeFactory>(), NullLogger<OpsMessaging.OutboxDispatcher>.Instance);

    private async Task<(OutboxMessage Row, NotificationPushEvent Event)> ReadTicketPushAsync(Guid ticket)
    {
        await using var db = fixture.CreateOpsContext();
        var rows = await db.OutboxMessages.AsNoTracking().Where(row => row.MessageType == nameof(NotificationPushEvent)).ToListAsync();
        return rows.Select(row => (row, JsonSerializer.Deserialize<NotificationPushEvent>(row.Payload)!))
            .Single(pair => pair.Item2.ReferenceId == ticket);
    }

    private async Task<Guid> SeedDefectAsync(Guid manager, Guid actor)
    {
        await using var db = fixture.CreateOpsContext();
        foreach (var id in new[] { manager, actor })
        {
            var email = $"{id:N}@be213.test";
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO "Users" ("Id", "FullName", "Email", "Phone", "Status", "IsEmailVerified", "PasswordHash", "CreatedAt", "IsDeleted")
                VALUES ({id}, 'BE213', {email}, '', 'Active', true, 'x', now(), false)
                """);
        }
        var tag = Guid.NewGuid().ToString("N")[..8];
        var region = new Region { Code = $"BE213-{tag}", Name = "BE213 region", Type = "Province" };
        var line = new TransmissionLine { RegionId = region.Id, LineCode = $"L-{tag}", Name = "BE213 line", VoltageKv = 110, IsActive = true };
        var tower = new Tower { RegionId = region.Id, TransmissionLineId = line.Id, TowerCode = $"T-{tag}", IsActive = true,
            Geom = new Point(1, 1) { SRID = 4326 } };
        var mission = new Mission { MissionCode = $"M-{tag}", Title = "BE213 mission", ManagerId = manager, AssignedToUserId = actor, RegionId = region.Id };
        var media = new InspectionMedia { MissionId = mission.Id, TowerId = tower.Id, MediaType = "Image", FileUrl = "fixture/isolated.jpg" };
        var category = await db.DefectCategories.SingleAsync(c => c.CategoryCode == "BIRD_NEST");
        var defect = new DetectedAnomaly
        {
            MediaId = media.Id, TowerId = tower.Id, CategoryId = category.Id, ValidationStatus = "InReview",
            TargetAssetType = "Tower", ImageUrl = media.FileUrl, BoundingBox = "{}"
        };
        db.AddRange(region, line, tower, mission, media, defect);
        await db.SaveChangesAsync();
        return defect.Id;
    }

    private static async Task WaitAsync(Func<Task<bool>> condition, TimeSpan? timeout = null)
    {
        var end = DateTime.UtcNow + (timeout ?? TimeSpan.FromSeconds(15));
        while (DateTime.UtcNow < end)
        {
            if (await condition()) return;
            await Task.Delay(150);
        }
        Assert.Fail("Timed out waiting for isolated broker/db observation.");
    }
}

public sealed class Be213PostgresFixture : IAsyncLifetime
{
    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder(AiPostgresApiFixture.PostgisImage).Build();
    private TestApi? _app;
    public string ConnectionString => _postgres.GetConnectionString();

    public async Task InitializeAsync()
    {
        await _postgres.StartAsync();
        await using var database = CreateOpsContext();
        await database.Database.MigrateAsync();
        _app = new TestApi(ConnectionString);
    }

    public async Task DisposeAsync()
    {
        _app?.Dispose();
        await _postgres.DisposeAsync();
    }

    public OpsDb CreateOpsContext()
        => new(new DbContextOptionsBuilder<OpsDb>().UseNpgsql(ConnectionString, p => p.UseNetTopologySuite()).Options);

    public HttpClient Client(Guid actor, string role)
    {
        var client = _app!.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer",
            AiPostgresApiFixture.Token(actor, AiPostgresApiFixture.JwtSecret, role));
        return client;
    }

    private sealed class TestApi(string connection) : WebApplicationFactory<AnomaliesController>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment("Testing");
            builder.ConfigureAppConfiguration((_, configuration) => configuration.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:DefaultConnection"] = connection,
                ["Jwt:SecretKey"] = AiPostgresApiFixture.JwtSecret,
                ["Jwt:Issuer"] = AiPostgresApiFixture.JwtIssuer,
                ["Jwt:Audience"] = AiPostgresApiFixture.JwtAudience,
                ["RunMigrations"] = "false"
            }));
            builder.ConfigureServices(services => services.RemoveAll<IHostedService>());
        }
    }
}