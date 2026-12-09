using Microsoft.Extensions.Configuration;
using RabbitMQ.Client;
using UavPms.Shared.Contracts.Events;
using System.Threading;
using System.Threading.Tasks;

namespace UavPms.AIInspectionService.Infrastructure.Messaging;

public class RabbitMqConnection(IConfiguration configuration) : IAsyncDisposable
{
    internal RabbitMqTransport Transport { get; } = new(new ConnectionFactory
    {
        AutomaticRecoveryEnabled = false,
        HostName = configuration["RabbitMQ:HostName"] ?? "localhost",
        UserName = configuration["RabbitMQ:UserName"] ?? "guest",
        Password = configuration["RabbitMQ:Password"] ?? "guest",
        Port = int.TryParse(configuration["RabbitMQ:Port"], out var port) ? port : 5672
    });

    public Task<IConnection> CreateConnectionAsync(CancellationToken cancellationToken = default)
    {
        return Transport.ConnectionAsync(cancellationToken);
    }
    public ValueTask DisposeAsync() => Transport.DisposeAsync();
}
