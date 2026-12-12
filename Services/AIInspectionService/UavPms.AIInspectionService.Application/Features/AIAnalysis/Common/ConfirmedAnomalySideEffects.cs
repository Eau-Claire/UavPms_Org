using System;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using UavPms.AIInspectionService.Application.Features.FieldReports;
using UavPms.AIInspectionService.Domain.Entities;
using UavPms.AIInspectionService.Domain.Interfaces.Repositories;
using UavPms.Shared.Contracts.Constants;
using UavPms.Shared.Contracts.Events;
using UavPms.Shared.Contracts.Interfaces;

namespace UavPms.AIInspectionService.Application.Features.AIAnalysis.Common;

/// <summary>
/// Tạo phiếu bảo trì Open (TechnicianId = null), thông báo Manager và Outbox DefectDetectedEvent khi khuyết tật chốt Confirmed.
/// Dùng chung giữa duyệt kết quả AI và tạo lỗi thủ công (BE-REQ-203/205).
/// </summary>
internal static class ConfirmedAnomalySideEffects
{
    public static DefectDetectedEvent CreateConfirmedEvent(DetectedAnomaly anomaly) => new()
    {
        InspectionId = anomaly.Media?.MissionId ?? Guid.Empty,
        RecordId = anomaly.Id,
        MissionId = anomaly.Media?.MissionId ?? Guid.Empty,
        ImageUrl = anomaly.ImageUrl
            ?? anomaly.Media?.FileUrl
            ?? anomaly.AnomalyMedia.OrderBy(x => x.DisplayOrder).Select(x => x.Media?.FileUrl).FirstOrDefault()
            ?? string.Empty,
        IsDefect = true,
        DefectType = anomaly.Category?.CategoryName ?? anomaly.CategoryId.ToString(),
        DetectedAt = anomaly.ValidatedAt ?? DateTime.UtcNow
    };

    public static async Task QueueConfirmedEventAsync(
        DetectedAnomaly anomaly,
        DateTime now,
        IGenericRepository<OutboxMessage>? outboxRepo)
    {
        if (outboxRepo == null)
            return;

        await outboxRepo.AddAsync(new OutboxMessage
        {
            Id = Guid.NewGuid(),
            MessageType = nameof(DefectDetectedEvent),
            Payload = JsonSerializer.Serialize(CreateConfirmedEvent(anomaly)),
            OccurredAt = now
        });
    }

    public static async Task<string> EnsureOpenTicketAndNotifyAsync(
        DetectedAnomaly anomaly,
        Mission? mission,
        Guid? resolvedRegionId,
        string priority,
        bool isEmergency,
        Guid actorUserId,
        DateTime now,
        IGenericRepository<MaintenanceTicket> ticketRepo,
        IUserRepository? userRepo,
        IGenericRepository<Notification>? notificationRepo,
        IGenericRepository<OutboxMessage>? outboxRepo,
        ISystemSettingService? settingService,
        CancellationToken ct)
    {
        var existing = (await ticketRepo.FindAsync(t => t.AnomalyId == anomaly.Id && !t.IsDeleted))
            ?.FirstOrDefault();
        if (existing != null)
            return existing.Id.ToString();

        var managerId = await ResolveTicketManagerIdAsync(mission, anomaly, resolvedRegionId, actorUserId, userRepo, ct);
        var defaultSla = isEmergency ? FieldReportRules.DefaultEmergencySlaDays : FieldReportRules.DefaultStandardSlaDays;
        var slaKey = isEmergency ? SettingKeys.MaintenanceEmergencySlaDays : SettingKeys.MaintenanceStandardSlaDays;
        var configuredSla = settingService != null ? await settingService.GetIntAsync(slaKey, defaultSla, ct) : defaultSla;
        var slaDays = configuredSla > 0 ? configuredSla : defaultSla;

        // BE-REQ-203/205: phiếu tự sinh luôn Open, TechnicianId = null để Manager phân công.
        var ticket = new MaintenanceTicket
        {
            Id = Guid.NewGuid(),
            TicketCode = $"TKT-{VietnamTime.FromUtc(now):yyyyMMdd}-{RandomNumberGenerator.GetInt32(1000, 10000)}",
            AnomalyId = anomaly.Id,
            MissionId = mission?.Id,
            ProjectId = mission?.ProjectId,
            ManagerId = managerId,
            TechnicianId = null,
            Status = MaintenanceTicket.StatusOpen,
            Priority = priority,
            Description = MaintenanceTicketDescription.FromDefectName(anomaly.Category?.CategoryName),
            DueDate = now.AddDays(slaDays),
            CreatedAt = now
        };
        await ticketRepo.AddAsync(ticket);
        await NotifyManagerTicketCreatedAsync(ticket, actorUserId, now, notificationRepo, outboxRepo);
        return ticket.Id.ToString();
    }

    public static async Task NotifyManagerTicketCreatedAsync(
        MaintenanceTicket ticket,
        Guid actorUserId,
        DateTime now,
        IGenericRepository<Notification>? notificationRepo,
        IGenericRepository<OutboxMessage>? outboxRepo)
    {
        if (notificationRepo == null || ticket.ManagerId == actorUserId)
            return;

        var isEmergency = ticket.Priority == MaintenanceTicket.PriorityEmergency;
        var notification = new Notification
        {
            UserId = ticket.ManagerId,
            Title = "Phiếu bảo trì tự sinh",
            Body = $"Phiếu bảo trì {ticket.TicketCode} được tạo từ khuyết tật đã duyệt, cần giao kỹ thuật viên.",
            Type = NotificationTypes.WithUrgency(NotificationTypes.MaintenanceTicketCreated, isEmergency),
            ReferenceType = NotificationTypes.MaintenanceTicketReference,
            ReferenceId = ticket.Id
        };
        await notificationRepo.AddAsync(notification);
        if (outboxRepo == null)
            return;

        var pushEvent = new NotificationPushEvent
        {
            UserId = notification.UserId,
            NotificationId = notification.Id,
            Type = notification.Type,
            Title = notification.Title,
            Body = notification.Body,
            ReferenceType = notification.ReferenceType,
            ReferenceId = notification.ReferenceId,
            SentAt = now
        };
        await outboxRepo.AddAsync(new OutboxMessage
        {
            Id = Guid.NewGuid(),
            MessageType = nameof(NotificationPushEvent),
            Payload = JsonSerializer.Serialize(pushEvent),
            OccurredAt = now
        });
    }

    private static async Task<Guid> ResolveTicketManagerIdAsync(
        Mission? mission,
        DetectedAnomaly anomaly,
        Guid? resolvedRegionId,
        Guid actorUserId,
        IUserRepository? userRepo,
        CancellationToken ct)
    {
        if (mission != null)
            return mission.ManagerId;

        var regionId = resolvedRegionId ?? anomaly.Tower?.RegionId ?? anomaly.Span?.TransmissionLine?.RegionId;
        if (regionId.HasValue && userRepo != null)
        {
            var managers = await userRepo.GetActiveUserIdsByRoleInRegionAsync(regionId.Value, UserRoles.Manager, ct);
            if (managers.Count > 0)
                return managers[0];
        }

        return actorUserId;
    }
}
