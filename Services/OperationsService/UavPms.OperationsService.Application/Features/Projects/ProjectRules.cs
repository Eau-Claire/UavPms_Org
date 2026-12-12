using UavPms.OperationsService.Domain.Enums;

namespace UavPms.OperationsService.Application.Features.Projects;

/// <summary>
/// Quy tắc nghiệp vụ thuần cho tầng Dự án (BE-REQ-202, BE-REQ-226).
/// </summary>
public static class ProjectRules
{
    public const int EarlyCloseReasonMinLength = 10;
    public const int EarlyCloseReasonMaxLength = 500;

    /// <summary>Tuyến của dự án không thuộc vùng của dự án (BE-REQ-226 FR-001).</summary>
    public const string LineRegionMismatchCode = "PROJECT_LINE_REGION_MISMATCH";
    /// <summary>Tuyến đã ngừng hoạt động thì không gắn được vào dự án mới.</summary>
    public const string LineInactiveCode = "PROJECT_LINE_INACTIVE";
    /// <summary>Cột chọn cho MF01/nhiệm vụ không thuộc tuyến (hoặc vùng) của dự án (BE-REQ-226 FR-004).</summary>
    public const string TowerOutsideProjectLineCode = "TOWER_OUTSIDE_PROJECT_LINE";
    /// <summary>Các cột chọn không liền nhau trên tuyến (BE-REQ-226 FR-004).</summary>
    public const string TowersNotContiguousCode = "TOWERS_NOT_CONTIGUOUS";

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

    /// <summary>
    /// Đoạn cột hợp lệ khi không rỗng, không trùng, mọi cột đều là cột đang hoạt động của tuyến
    /// và không bỏ sót cột hoạt động nào nằm giữa cột đầu và cột cuối (cột ngừng hoạt động không làm đứt đoạn).
    /// </summary>
    public static bool IsContiguousOnLine(IReadOnlyCollection<int> selectedOrders, IReadOnlyCollection<int> activeLineOrders)
    {
        if (selectedOrders.Count == 0)
            return false;

        var selected = selectedOrders.ToHashSet();
        if (selected.Count != selectedOrders.Count)
            return false;
        if (!selected.IsSubsetOf(activeLineOrders))
            return false;

        var first = selected.Min();
        var last = selected.Max();
        var activeBetween = activeLineOrders.Distinct().Count(order => order >= first && order <= last);
        return activeBetween == selected.Count;
    }

    public static DateTime ToUtc(DateTime value) => value.Kind switch
    {
        DateTimeKind.Utc => value,
        DateTimeKind.Local => value.ToUniversalTime(),
        _ => DateTime.SpecifyKind(value, DateTimeKind.Utc)
    };
}
