namespace UavPms.Shared.Contracts.Constants;

/// <summary>
/// Loại thông báo dùng chung giữa service tạo thông báo (Operations, AI) và NotificationService (kênh email).
/// </summary>
public static class NotificationTypes
{
    public const string MaintenanceTicketReference = "MaintenanceTicket";

    /// <summary>Technician được giao phiếu bảo trì.</summary>
    public const string MaintenanceAssigned = "MAINTENANCE_ASSIGNED";

    /// <summary>Manager của nhiệm vụ được báo phiếu bảo trì vừa tự sinh khi duyệt defect.</summary>
    public const string MaintenanceTicketCreated = "MAINTENANCE_TICKET_CREATED";

    /// <summary>
    /// Hậu tố của loại thông báo khẩn. Spec Luồng 5 mục 3 / §5.6: email chỉ gửi cho việc khẩn, mọi loại khác chỉ đi SignalR + DB.
    /// </summary>
    public const string EmergencySuffix = "_EMERGENCY";

    public static string WithUrgency(string type, bool isEmergency) => isEmergency ? type + EmergencySuffix : type;

    public static bool SendsEmail(string? type) =>
        type != null && type.EndsWith(EmergencySuffix, System.StringComparison.Ordinal);
}
