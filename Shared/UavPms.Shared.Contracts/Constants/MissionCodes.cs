namespace UavPms.Shared.Contracts.Constants;

/// <summary>Quy ước mã nhiệm vụ dùng chung giữa OperationsService và AIInspectionService.</summary>
public static class MissionCodes
{
    /// <summary>Tiền tố mã của nhiệm vụ tạm gom ảnh/video upload standalone (BE-REQ-005 FR-005).</summary>
    public const string StandalonePrefix = "STD-";

    /// <summary>Hủy nhiệm vụ đang thực hiện (InProgress) bắt buộc lý do (BE-REQ-205 / MASTER_SYSTEM_SPEC §222).</summary>
    public const string CancelReasonRequired = "CANCEL_REASON_REQUIRED";

    public static bool IsStandalone(string? missionCode) =>
        missionCode != null && missionCode.StartsWith(StandalonePrefix, System.StringComparison.Ordinal);
}
