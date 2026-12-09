namespace UavPms.Shared.Contracts.Events;

public interface IOutboxEventPublisher
{
    Task PublishAsync<T>(T message, Guid eventId, CancellationToken ct) where T : class;
}