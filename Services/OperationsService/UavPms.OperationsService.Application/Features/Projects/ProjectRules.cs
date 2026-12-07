using UavPms.OperationsService.Domain.Entities;
using UavPms.OperationsService.Domain.Enums;

namespace UavPms.OperationsService.Application.Features.Projects;

/// <summary>
/// Quy tắc nghiệp vụ thuần cho tầng Dự án (BE-REQ-202).
/// </summary>
public static class ProjectRules
{
    public const int EarlyCloseReasonMinLength = 10;
    public const int EarlyCloseReasonMaxLength = 500;

    public static double CalculateProgressPercent(int inspectedCount, int totalScopeCount)
    {
        if (totalScopeCount <= 0 || inspectedCount <= 0)
            return 0.0;
        if (inspectedCount >= totalScopeCount)
            return 100.0;

        return Math.Round(inspectedCount * 100.0 / totalScopeCount, 2, MidpointRounding.AwayFromZero);
    }

    /// <summary>Nhiệm vụ giữ cột trong Dự án kể từ lúc Dispatch cho tới khi Completed hoặc Cancelled.</summary>
    public static bool IsDispatchedLockingStatus(MissionStatus status) =>
        status is not (MissionStatus.Draft or MissionStatus.Completed or MissionStatus.Cancelled);

    public static bool IsEarlyCloseReasonRequired(int inspectedCount, int totalScopeCount) =>
        totalScopeCount > 0 && inspectedCount < totalScopeCount;

    public static bool IsValidEarlyCloseReason(string? reason)
    {
        if (string.IsNullOrWhiteSpace(reason))
            return false;

        var trimmedLength = reason.Trim().Length;
        return trimmedLength is >= EarlyCloseReasonMinLength and <= EarlyCloseReasonMaxLength;
    }

    /// <summary>Chọn toàn bộ Span đang hoạt động kề bất kỳ cột mục tiêu nào để đóng băng snapshot lúc Dispatch.</summary>
    public static IReadOnlyList<Span> SelectAdjacentActiveSpans(
        IEnumerable<Span> spans,
        IReadOnlyCollection<Guid> targetTowerIds)
    {
        if (targetTowerIds.Count == 0)
            return Array.Empty<Span>();

        var targetSet = targetTowerIds.ToHashSet();
        return spans
            .Where(s => !s.IsDeleted && s.IsActive && (targetSet.Contains(s.FromTowerId) || targetSet.Contains(s.ToTowerId)))
            .OrderBy(s => s.SequenceOrder)
            .ThenBy(s => s.SpanCode, StringComparer.Ordinal)
            .ThenBy(s => s.Id)
            .ToList();
    }

    public static DateTime ToUtc(DateTime value) => value.Kind switch
    {
        DateTimeKind.Utc => value,
        DateTimeKind.Local => value.ToUniversalTime(),
        _ => DateTime.SpecifyKind(value, DateTimeKind.Utc)
    };
}
