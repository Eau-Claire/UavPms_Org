namespace UavPms.Shared.Contracts.Events;

/// <summary>
/// Tiến độ phiếu bảo trì đẩy realtime (SignalR "MaintenanceTicketEvent"): màn chi tiết phiếu, danh sách của SystemAdmin,
/// Manager + Technician của phiếu và nhóm nhiệm vụ. Chỉ mang mã trạng thái, FE gọi lại API để lấy chi tiết theo quyền.
/// </summary>
public class MaintenanceTicketRealtimeEvent
{
    public const string Created = "MaintenanceTicketCreated";
    public const string Assigned = "MaintenanceTicketAssigned";
    public const string StatusChanged = "MaintenanceTicketStatusChanged";
    public const string ProofUploaded = "MaintenanceProofUploaded";
    public const string MaterialLogged = "MaintenanceMaterialLogged";
    public const string DueDateChanged = "MaintenanceDueDateChanged";
    public const string Closed = "MaintenanceTicketClosed";

    public Guid TicketId { get; set; }
    public string TicketCode { get; set; } = string.Empty;
    public string Type { get; set; } = string.Empty;
    public string Status { get; set; } = string.Empty;
    public Guid? MissionId { get; set; }
    public Guid ManagerId { get; set; }
    public Guid? TechnicianId { get; set; }
    /// <summary>Technician bị thay khi giao lại phiếu; nhận sự kiện để màn của họ tải lại và mất quyền vào phiếu.</summary>
    public Guid? PreviousTechnicianId { get; set; }
    public DateTime Timestamp { get; set; }
}
