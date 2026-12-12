using UavPms.Shared.Contracts.Constants;
using System;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using UavPms.NotificationService.Domain.Entities;
using UavPms.NotificationService.Domain.Interfaces.Services;
using UavPms.NotificationService.Infrastructure.Persistence;
using UavPms.Shared.Contracts.Events;

namespace UavPms.NotificationService.API.Jobs;

public class MissionConfirmationOverdueJob
{
    private const string SystemSenderName = "Hệ Thống";
    private const string SystemSenderRole = "SYSTEM";
    private const string ActiveAssignmentStatus = "Active";
    private const string AcceptedResponse = "Accepted";

    private readonly ILogger<MissionConfirmationOverdueJob> _logger;
    private readonly IServiceScopeFactory _scopeFactory;

    public MissionConfirmationOverdueJob(
        ILogger<MissionConfirmationOverdueJob> logger,
        IServiceScopeFactory scopeFactory)
    {
        _logger = logger;
        _scopeFactory = scopeFactory;
    }

    public async Task Execute()
    {
        _logger.LogInformation("MissionConfirmationOverdueJob started scanning for overdue missions...");

        try
        {
            using var scope = _scopeFactory.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var realtime = scope.ServiceProvider.GetRequiredService<IRealtimeNotificationService>();

            var now = DateTime.UtcNow;

            var overdueMissions = await db.Missions
                .Where(m => !m.IsDeleted
                    && m.OverdueNotifiedAt == null
                    && m.ConfirmationDeadline != null
                    && m.ConfirmationDeadline <= now
                    && m.Status == "PendingAcceptance")
                .ToListAsync();

            if (overdueMissions.Count == 0)
            {
                _logger.LogDebug("No overdue missions found.");
                return;
            }

            _logger.LogWarning("Found {Count} overdue missions requiring notification.", overdueMissions.Count);

            // Spec §5.6: người nhận là thành viên đang được giao mà chưa Accept + Manager.
            var missionIds = overdueMissions.Select(m => m.Id).ToList();
            var activeAssignments = await db.MissionAssignments
                .AsNoTracking()
                .Where(a => missionIds.Contains(a.MissionId)
                    && !a.IsDeleted
                    && a.Status == ActiveAssignmentStatus)
                .Select(a => new { a.MissionId, a.UserId, a.AssignmentRole, a.ResponseStatus, a.AssignedAt })
                .ToListAsync();

            var eventsToBroadcast = new System.Collections.Generic.List<MissionLifecycleEventDto>();
            var notificationsToPush = new System.Collections.Generic.List<Notification>();

            foreach (var mission in overdueMissions)
            {
                mission.OverdueNotifiedAt = now;
                mission.UpdatedAt = now;

                var assignments = activeAssignments.Where(a => a.MissionId == mission.Id).ToList();
                var pendingMemberIds = assignments
                    .Where(a => a.ResponseStatus != AcceptedResponse)
                    .Select(a => a.UserId)
                    .Where(id => id != Guid.Empty && id != mission.ManagerId)
                    .Distinct()
                    .ToList();
                // Missions không còn lưu InspectorId: lấy Inspector được giao sớm nhất (FE đọc trường này).
                var inspectorId = assignments
                    .Where(a => a.AssignmentRole.ToUpper() == "INSPECTOR")
                    .OrderBy(a => a.AssignedAt)
                    .Select(a => (Guid?)a.UserId)
                    .FirstOrDefault();

                if (mission.ManagerId != Guid.Empty)
                {
                    var notification = new Notification
                    {
                        Id = Guid.NewGuid(),
                        UserId = mission.ManagerId,
                        Type = "MISSION_CONFIRMATION_OVERDUE",
                        ReferenceType = "Mission",
                        ReferenceId = mission.Id,
                        Title = $"[MF02] Nhiệm vụ {mission.MissionCode} quá hạn tiếp nhận",
                        Body = $"Còn thành viên chưa xác nhận tiếp nhận nhiệm vụ '{mission.Title}' trước thời hạn ({VietnamTime.Format(mission.ConfirmationDeadline)}).",
                        SentAt = now
                    };
                    db.Notifications.Add(notification);
                    notificationsToPush.Add(notification);
                }

                foreach (var memberId in pendingMemberIds)
                {
                    var notification = new Notification
                    {
                        Id = Guid.NewGuid(),
                        UserId = memberId,
                        Type = "MISSION_CONFIRMATION_OVERDUE",
                        ReferenceType = "Mission",
                        ReferenceId = mission.Id,
                        Title = $"[MF02] Bạn chưa xác nhận nhiệm vụ {mission.MissionCode}",
                        Body = $"Nhiệm vụ '{mission.Title}' đã quá hạn xác nhận ({VietnamTime.Format(mission.ConfirmationDeadline)}). Vui lòng nhận hoặc xin hoãn.",
                        SentAt = now
                    };
                    db.Notifications.Add(notification);
                    notificationsToPush.Add(notification);
                }

                var commLog = new MissionCommunicationLog
                {
                    Id = Guid.NewGuid(),
                    MissionId = mission.Id,
                    Type = "OVERDUE",
                    Content = $"Nhiệm vụ đã quá hạn xác nhận tiếp nhận lúc {VietnamTime.Format(mission.ConfirmationDeadline)}.",
                    CreatedAt = now
                };
                db.MissionCommunicationLogs.Add(commLog);

                eventsToBroadcast.Add(new MissionLifecycleEventDto
                {
                    MissionId = mission.Id.ToString(),
                    Type = "OVERDUE",
                    Status = mission.Status,
                    ConfirmationDeadline = mission.ConfirmationDeadline?.ToString("o"),
                    ActorRole = SystemSenderRole,
                    ActorName = SystemSenderName,
                    Timestamp = now,
                    ManagerId = mission.ManagerId.ToString(),
                    InspectorId = inspectorId?.ToString(),
                    AssignedUserIds = pendingMemberIds.Select(id => id.ToString()).ToList(),
                    Log = new MissionCommunicationLogDto
                    {
                        Id = commLog.Id.ToString(),
                        SenderName = SystemSenderName,
                        SenderRole = SystemSenderRole,
                        Type = commLog.Type,
                        Content = commLog.Content,
                        Timestamp = commLog.CreatedAt
                    }
                });
            }

            // Lưu DB trước rồi mới phát realtime, để client tải lại thấy đúng dữ liệu.
            await db.SaveChangesAsync();

            // Spec Luồng 5 mục 4: mỗi lần quá hạn chỉ phát 1 sự kiện MissionLifecycleEvent (type OVERDUE) tới các kết nối đã
            // gộp của nhóm nhiệm vụ + Manager + thành viên chưa nhận; không phát thêm tên sự kiện riêng gây trùng.
            foreach (var eventDto in eventsToBroadcast)
            {
                await realtime.SendMissionEventAsync(eventDto);
            }

            // Chuông thông báo chỉ nghe NotificationReceived, sự kiện OVERDUE ở trên không làm chuông nhảy nên đẩy riêng từng thông báo.
            foreach (var notification in notificationsToPush)
            {
                await realtime.SendToUserAsync(notification.UserId, notification);
            }
            _logger.LogInformation("Successfully processed {Count} overdue missions.", overdueMissions.Count);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error occurred during MissionConfirmationOverdueJob execution.");
        }
    }
}
