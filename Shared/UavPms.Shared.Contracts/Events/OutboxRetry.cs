namespace UavPms.Shared.Contracts.Events;

public static class OutboxRetry
{
    public const int AttemptLimit = 10;

    public static IQueryable<OutboxMessage> Due(IQueryable<OutboxMessage> rows, DateTime utcNow)
        => rows.Where(row => row.PublishedAt == null && row.DeadLetteredAt == null &&
            (row.NextAttemptAt == null || row.NextAttemptAt <= utcNow));

    public static void Fail(OutboxMessage message, DateTime utcNow, string safeErrorCode)
    {
        message.Attempts++;
        message.LastError = safeErrorCode;
        if (message.Attempts >= AttemptLimit)
        {
            message.DeadLetteredAt = utcNow;
            message.NextAttemptAt = null;
            return;
        }
        message.NextAttemptAt = utcNow.AddSeconds(Math.Min(300, 2 << message.Attempts));
    }

    public static void Publish(OutboxMessage message, DateTime utcNow)
    {
        message.PublishedAt = utcNow;
        message.LastError = null;
        message.NextAttemptAt = null;
    }
}