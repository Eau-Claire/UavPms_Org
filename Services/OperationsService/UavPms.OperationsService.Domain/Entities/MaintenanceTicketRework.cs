using System;
using UavPms.OperationsService.Domain.Common;

namespace UavPms.OperationsService.Domain.Entities;

/// <summary>Lịch sử mỗi lần Manager/SystemAdmin trả phiếu bảo trì về làm lại (BE-REQ-204).</summary>
public class MaintenanceTicketRework : BaseEntity
{
    public Guid TicketId { get; set; }
    public int ReworkNumber { get; set; }
    public string Reason { get; set; } = string.Empty;
    public Guid RequestedById { get; set; }
    public DateTime RequestedAt { get; set; } = DateTime.UtcNow;
    public DateTime? ResubmittedAt { get; set; }

    public virtual MaintenanceTicket? Ticket { get; set; }
    public virtual User? RequestedBy { get; set; }
}
