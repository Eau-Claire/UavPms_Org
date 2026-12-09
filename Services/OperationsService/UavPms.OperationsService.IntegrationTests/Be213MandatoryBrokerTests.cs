using DotNet.Testcontainers.Builders;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using UavPms.OperationsService.Infrastructure.Messaging;
using UavPms.Shared.Contracts.Events;

namespace UavPms.OperationsService.IntegrationTests;

public sealed class Be213MandatoryBrokerTests
{
    [Fact]
    public async Task UnroutableMessageMustNotBeReportedAsPublished()
    {
        await using var broker = new ContainerBuilder("rabbitmq:3-management-alpine")
            .WithEnvironment("RABBITMQ_DEFAULT_USER", "isolated")
            .WithEnvironment("RABBITMQ_DEFAULT_PASS", "isolated-test-only")
            .WithPortBinding(5672, true)
            .WithWaitStrategy(Wait.ForUnixContainer().UntilMessageIsLogged("Server startup complete"))
            .Build();
        await broker.StartAsync();
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["RabbitMQ:HostName"] = broker.Hostname,
            ["RabbitMQ:Port"] = broker.GetMappedPublicPort(5672).ToString(),
            ["RabbitMQ:UserName"] = "isolated",
            ["RabbitMQ:Password"] = "isolated-test-only"
        }).Build();
        var publisher = new RabbitMqEventPublisher(new RabbitMqConnection(config), NullLogger<RabbitMqEventPublisher>.Instance);
        await Assert.ThrowsAnyAsync<RabbitMQ.Client.Exceptions.PublishException>(() =>
            publisher.PublishAsync(new NotificationPushEvent()));
    }
}