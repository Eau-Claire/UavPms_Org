namespace UavPms.OperationsService.Infrastructure.Services;

/// <summary>
/// Khoá audit/biên bản dùng khi tính tiến độ dự án theo nhiệm vụ (BE-REQ-224/228).
/// Tiến độ luôn theo nhiệm vụ nên không còn mốc cutover cột/nhiệm vụ.
/// </summary>
internal static class MissionProgressAudit
{
    internal const string CancelledAudit = "MISSION_CANCELLED";
    internal const string PreviousStatus = "previousStatus";
    internal const string AssignedRouteSection = "Tuyến kiểm tra được giao";
}
