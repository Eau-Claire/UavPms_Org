using System.Text.Json;
using UavPms.OperationsService.Application.Common.Exceptions;

namespace UavPms.OperationsService.API.Controllers;

internal static class MissionScheduleUpdate
{
    internal const string StartKey = "plannedStart";
    internal const string EndKey = "plannedEnd";

    internal static bool HasSchedule(JsonElement body) =>
        body.EnumerateObject().Any(p => Matches(p, StartKey) || Matches(p, EndKey));

    internal static (DateTime Start, DateTime End) Parse(JsonElement body)
    {
        var properties = body.EnumerateObject().ToArray();
        var starts = properties.Where(p => Matches(p, StartKey)).ToArray();
        var ends = properties.Where(p => Matches(p, EndKey)).ToArray();
        if (properties.Length != starts.Length + ends.Length || starts.Length > 1 || ends.Length > 1)
            throw new BusinessRuleException("MIXED_MISSION_UPDATE", "A reschedule request accepts only plannedStart and plannedEnd.");
        if (starts.Length == 0 || ends.Length == 0 || starts[0].Value.ValueKind == JsonValueKind.Null || ends[0].Value.ValueKind == JsonValueKind.Null)
            throw new BusinessRuleException("PLANNED_WINDOW_REQUIRED", "Both plannedStart and plannedEnd are required.");
        return (ParseUtc(starts[0].Value), ParseUtc(ends[0].Value));
    }

    private static DateTime ParseUtc(JsonElement value)
    {
        var text = value.ValueKind == JsonValueKind.String ? value.GetString() : null;
        if (text == null || !(text.EndsWith('Z') || text.EndsWith("+00:00", StringComparison.Ordinal))
            || !value.TryGetDateTimeOffset(out var parsed) || parsed.Offset != TimeSpan.Zero)
            throw new BusinessRuleException("INVALID_PLANNED_TIME", "Use an ISO 8601 timestamp ending in Z or +00:00.");
        return parsed.UtcDateTime;
    }

    private static bool Matches(JsonProperty property, string name) =>
        string.Equals(property.Name, name, StringComparison.OrdinalIgnoreCase);
}
