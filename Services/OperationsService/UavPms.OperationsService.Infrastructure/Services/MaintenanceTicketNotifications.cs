using UavPms.OperationsService.Domain.Entities;
using UavPms.OperationsService.Domain.Enums;
using UavPms.OperationsService.Infrastructure.Persistence;
using UavPms.Shared.Contracts.Constants;
using UavPms.Shared.Contracts.Events;

namespace UavPms.OperationsService.Infrastructure.Services;

/// <summary>
/// Thông báo khi phiếu bảo trì được giao, dùng chung cho tạo tay, giao lại và tự sinh khi duyệt defect
/// (spec Luồng 5 mục 3: Technician được gán phiếu + Manager của nhiệm vụ).
/// </summary>
internal static class MaintenanceTicketNotifications
{
    /// <summary>
    /// Lưu thông báo DB cho Technician cùng sự kiện outbox trong cùng transaction. NotificationService nhận sự kiện,
    /// tìm đúng thông báo này và đẩy SignalR một lần (không tạo thông báo thứ hai).
    /// </summary>
    public static void NotifyTechnicianAssigned(ApplicationDbContext db, MaintenanceTicket ticket, Guid technicianId, Guid? towerId, DateTime assignedAt)
    {
        var isEmergency = ticket.Priority == TicketPriority.Emergency;
        db.Notifications.Add(new Notification
        {
            UserId = technicianId,
            Title = "Phiếu bảo trì mới",
            Body = $"Bạn được giao phiếu bảo trì {ticket.TicketCode}.",
            Type = NotificationTypes.WithUrgency(NotificationTypes.MaintenanceAssigned, isEmergency),
            ReferenceType = NotificationTypes.MaintenanceTicketReference,
            ReferenceId = ticket.Id,
        });

        var assignedEvent = new MaintenanceTicketAssignedEvent
        {
            EventId = Guid.NewGuid(),
            TicketId = ticket.Id,
            TicketCode = ticket.TicketCode,
            Title = $"Phiếu bảo trì {ticket.TicketCode}",
            TowerId = towerId ?? Guid.Empty,
            AssignedToUserId = technicianId,
            Priority = ticket.Priority.ToString(),
            AnomalyDescription = ticket.Description,
            AssignedAt = assignedAt
        };
        db.OutboxMessages.Add(assignedEvent.ToOutboxMessage());
    }

    /// <summary>Báo Manager phiếu vừa tự sinh khi duyệt defect, kèm trạng thái đã giao hay còn chờ Manager giao.</summary>
    public static void NotifyManagerTicketCreated(ApplicationDbContext db, MaintenanceTicket ticket, Guid managerId)
    {
        var isEmergency = ticket.Priority == TicketPriority.Emergency;
        var assignment = ticket.TechnicianId.HasValue
            ? "đã tự giao cho kỹ thuật viên của nhiệm vụ"
            : "chưa có kỹ thuật viên, cần giao phiếu";
        db.Notifications.Add(new Notification
        {
            UserId = managerId,
            Title = "Phiếu bảo trì tự sinh",
            Body = $"Phiếu bảo trì {ticket.TicketCode} được tạo từ khuyết tật đã duyệt, {assignment}.",
            Type = NotificationTypes.WithUrgency(NotificationTypes.MaintenanceTicketCreated, isEmergency),
            ReferenceType = NotificationTypes.MaintenanceTicketReference,
            ReferenceId = ticket.Id,
        });
    }
}
