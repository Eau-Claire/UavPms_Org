namespace UavPms.Shared.Contracts.Constants;

/// <summary>Quy ước mã nhiệm vụ dùng chung giữa OperationsService và AIInspectionService.</summary>
public static class MissionCodes
{
    /// <summary>
    /// Tiền tố mã của nhiệm vụ tạm gom ảnh/video upload standalone (BE-REQ-005 FR-005). Nhiệm vụ này chỉ người upload xem,
    /// không vào dashboard/báo cáo và không sinh cảnh báo hay phiếu bảo trì vận hành.
    /// </summary>
    public const string StandalonePrefix = "STD-";

    public static bool IsStandalone(string? missionCode) =>
        missionCode != null && missionCode.StartsWith(StandalonePrefix, System.StringComparison.Ordinal);
}
