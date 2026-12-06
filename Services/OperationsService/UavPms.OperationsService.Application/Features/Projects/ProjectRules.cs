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
        => throw new NotImplementedException();

    public static bool IsDispatchedLockingStatus(MissionStatus status)
        => throw new NotImplementedException();

    public static bool IsEarlyCloseReasonRequired(int inspectedCount, int totalScopeCount)
        => throw new NotImplementedException();

    public static bool IsValidEarlyCloseReason(string? reason)
        => throw new NotImplementedException();

    public static IReadOnlyList<Span> SelectAdjacentActiveSpans(
        IEnumerable<Span> spans,
        IReadOnlyCollection<Guid> targetTowerIds)
        => throw new NotImplementedException();
}
