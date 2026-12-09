namespace UavPms.Shared.Contracts.Events;

public sealed class ProcessedInboxEvent
{
    public Guid EventId { get; set; }
    public string ConsumerName { get; set; } = string.Empty;
    public DateTime ProcessedAt { get; set; }
}