using System;
using UavPms.NotificationService.Domain.Common;

namespace UavPms.NotificationService.Domain.Entities;

/// <summary>
/// Bản đọc tối thiểu của bảng MaintenanceTickets (OperationsService sở hữu schema), chỉ để kiểm ai được vào nhóm
/// realtime của phiếu.
/// </summary>
public class MaintenanceTicket : BaseEntity
{
    public Guid ManagerId { get; set; }
    public Guid? TechnicianId { get; set; }
}
