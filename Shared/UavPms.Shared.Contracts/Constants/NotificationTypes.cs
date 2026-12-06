namespace UavPms.Shared.Contracts.Constants;

/// <summary>
/// Loại thông báo dùng chung giữa service tạo thông báo (Operations, AI) và NotificationService (kênh email).
/// </summary>
public static class NotificationTypes
{
    public const string MissionReference = "Mission";
    public const string MaintenanceTicketReference = "MaintenanceTicket";
    public const string DetectedAnomalyReference = "DetectedAnomaly";

    /// <summary>Defect khẩn AI vừa phát hiện (Analyst được giao + có vùng của nhiệm vụ).</summary>
    public const string CriticalAlert = "CriticalAlert";

    /// <summary>Báo lỗi hiện trường mức Emergency gửi ngay cho Analyst cùng vùng (BE-REQ-203).</summary>
    public const string FieldReportEmergency = "FIELD_REPORT_EMERGENCY";

    /// <summary>Lượt AI xong có khuyết tật chờ duyệt (Analyst được giao + có vùng của nhiệm vụ).</summary>
    public const string AiResultReady = "AI_RESULT_READY";

    /// <summary>Technician được giao phiếu bảo trì.</summary>
    public const string MaintenanceAssigned = "MAINTENANCE_ASSIGNED";

    /// <summary>Technician cũ được báo phiếu đã chuyển cho người khác (chỉ trong app, không email).</summary>
    public const string MaintenanceUnassigned = "MAINTENANCE_UNASSIGNED";

    /// <summary>Phiếu bảo trì bị hủy: báo Technician đang giữ phiếu và Manager phụ trách (trừ người vừa hủy), chỉ trong app.</summary>
    public const string MaintenanceCancelled = "MAINTENANCE_CANCELLED";

    /// <summary>Manager của nhiệm vụ được báo phiếu bảo trì vừa tự sinh khi duyệt defect.</summary>
    public const string MaintenanceTicketCreated = "MAINTENANCE_TICKET_CREATED";

    /// <summary>
    /// Sắp tới giờ bắt đầu mà Inspector chưa check-in. Nhắc thường lệ nên chỉ đi SignalR + DB, không gửi email
    /// (không nằm trong danh sách email bên dưới); quá hạn thật mới gửi email qua <see cref="MissionCheckInOverdue"/>.
    /// </summary>
    public const string MissionCheckInUpcoming = "MISSION_CHECKIN_UPCOMING";

    // Mốc quá hạn tự động (spec §5.6). Ba loại này gửi kèm email; nhắc trước hạn chỉ gửi email khi phiếu Emergency.
    /// <summary>Quá giờ bắt đầu + ngưỡng mà Inspector chưa check-in (Inspector chưa check-in + Manager).</summary>
    public const string MissionCheckInOverdue = "MISSION_CHECKIN_OVERDUE";

    /// <summary>Defect khẩn chờ duyệt quá ngưỡng (Analyst được giao của nhiệm vụ).</summary>
    public const string EmergencyDefectReviewOverdue = "EMERGENCY_DEFECT_REVIEW_OVERDUE";

    /// <summary>Phiếu bảo trì sắp đến hạn (Technician được gán + Manager).</summary>
    public const string MaintenanceDueSoon = "MAINTENANCE_DUE_SOON";

    /// <summary>Phiếu bảo trì đã quá hạn (Technician được gán + Manager).</summary>
    public const string MaintenanceOverdue = "MAINTENANCE_OVERDUE";

    /// <summary>Phiếu chờ nghiệm thu quá lâu: nhắc Manager, chỉ trong app (không nằm trong danh sách gửi email).</summary>
    public const string MaintenanceVerificationPending = "MAINTENANCE_VERIFICATION_PENDING";

    /// <summary>Nhiệm vụ quá giờ kết thúc mà chưa hoàn thành / hủy: chỉ cảnh báo Manager tạo nhiệm vụ, không tự đóng.</summary>
    public const string MissionOverdue = "MISSION_OVERDUE";

    private static readonly string[] OverdueEmailTypes =
    {
        MissionCheckInOverdue,
        EmergencyDefectReviewOverdue,
        MaintenanceOverdue,
        MissionOverdue
    };

    /// <summary>
    /// Hậu tố của loại thông báo khẩn. Spec Luồng 5 mục 3 / §5.6: email chỉ gửi cho việc khẩn hoặc quá hạn,
    /// mọi loại khác chỉ đi SignalR + DB.
    /// </summary>
    public const string EmergencySuffix = "_EMERGENCY";

    public static string WithUrgency(string type, bool isEmergency) => isEmergency ? type + EmergencySuffix : type;

    public static bool SendsEmail(string? type)
    {
        if (type == null)
            return false;
        return type.EndsWith(EmergencySuffix, System.StringComparison.Ordinal)
            || System.Array.IndexOf(OverdueEmailTypes, type) >= 0;
    }
}
