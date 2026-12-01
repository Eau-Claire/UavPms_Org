using UavPms.OperationsService.Domain.Entities;
using UavPms.OperationsService.Domain.Enums;
using UavPms.OperationsService.Infrastructure.Persistence;
using UavPms.Shared.Contracts.Constants;
using UavPms.Shared.Contracts.Events;

namespace UavPms.OperationsService.Infrastructure.Services;

/// <summary>
/// Thông báo khi phiếu bảo trì được giao, dùng chung cho tạo tay, giao lại và tự sinh khi duyệt defect
/// (Technician nhận khi được giao; Manager nhận khi phiếu tự sinh chờ giao).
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

    /// <summary>Báo Manager phiếu vừa tự sinh khi duyệt defect; BRL-09: phiếu luôn chờ Manager giao Technician.</summary>
    public static void NotifyManagerTicketCreated(ApplicationDbContext db, MaintenanceTicket ticket, Guid managerId)
    {
        var isEmergency = ticket.Priority == TicketPriority.Emergency;
        var notification = new Notification
        {
            UserId = managerId,
            Title = "Phiếu bảo trì tự sinh",
            Body = $"Phiếu bảo trì {ticket.TicketCode} được tạo từ khuyết tật đã duyệt, cần giao kỹ thuật viên.",
            Type = NotificationTypes.WithUrgency(NotificationTypes.MaintenanceTicketCreated, isEmergency),
            ReferenceType = NotificationTypes.MaintenanceTicketReference,
            ReferenceId = ticket.Id,
        };
        db.Notifications.Add(notification);
        // Manager cần giao phiếu ngay nên chuông phải nhảy realtime, cùng transaction với bản ghi.
        db.OutboxMessages.Add(PushEventFor(notification));
    }

    /// <summary>Sự kiện outbox để NotificationService tìm đúng thông báo này và đẩy SignalR một lần.</summary>
    public static OutboxMessage PushEventFor(Notification notification)
    {
        var pushEvent = new NotificationPushEvent
        {
            UserId = notification.UserId,
            NotificationId = notification.Id,
            Type = notification.Type,
            Title = notification.Title,
            Body = notification.Body,
            ReferenceType = notification.ReferenceType,
            ReferenceId = notification.ReferenceId,
            SentAt = DateTime.UtcNow
        };
        return new OutboxMessage
        {
            Id = Guid.NewGuid(),
            MessageType = nameof(NotificationPushEvent),
            Payload = System.Text.Json.JsonSerializer.Serialize(pushEvent),
            OccurredAt = DateTime.UtcNow
        };
    }
}
