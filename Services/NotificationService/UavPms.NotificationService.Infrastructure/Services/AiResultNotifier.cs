using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using UavPms.NotificationService.Domain.Entities;
using UavPms.NotificationService.Domain.Interfaces.Services;
using UavPms.NotificationService.Infrastructure.Persistence;
using UavPms.Shared.Contracts.Constants;
using UavPms.Shared.Contracts.Events;

namespace UavPms.NotificationService.Infrastructure.Services;

/// <summary>
/// Trước đây mỗi defect AI gửi CriticalAlert cho mọi SystemAdmin + Manager toàn hệ thống (không lọc vùng, có ngày hơn 2.000
/// thông báo). Spec Luồng 5 mục 3: kết quả AI chỉ báo cho Analyst được giao của nhiệm vụ; BE-REQ-005: người đó còn phải có
/// vùng (gán trực tiếp) của nhiệm vụ, nếu không sẽ nhận thông báo về dữ liệu mình không được xem.
/// </summary>
public sealed class AiResultNotifier : IAiResultNotifier
{
    private const string AnalystRole = "ANALYST";
    private const string ActiveAssignmentStatus = "Active";
    private const string ActiveUserStatus = "Active";

    private readonly ApplicationDbContext _db;
    private readonly IRealtimeNotificationService _realtime;

    public AiResultNotifier(ApplicationDbContext db, IRealtimeNotificationService realtime)
    {
        _db = db;
        _realtime = realtime;
    }

    public async Task<int> NotifyEmergencyDefectAsync(AiDetectionCompletedEvent detection, CancellationToken cancellationToken = default)
    {
        // Chỉ defect khẩn mới cần báo ngay từng cái; defect thường gom vào thông báo "có kết quả AI" theo lượt chạy.
        if (detection.AnomalyId == Guid.Empty || !detection.IsEmergencyClass)
            return 0;

        var recipients = await AnalystRecipientsAsync(detection.MissionId, cancellationToken);
        var alreadyNotified = await _db.Notifications.AsNoTracking()
            .Where(n => n.Type == NotificationTypes.CriticalAlert && n.ReferenceId == detection.AnomalyId)
            .Select(n => n.UserId)
            .ToListAsync(cancellationToken);

        var created = recipients
            .Except(alreadyNotified)
            .Select(userId => NewNotification(userId, NotificationTypes.CriticalAlert,
                NotificationTypes.DetectedAnomalyReference, detection.AnomalyId,
                "⚠️ Phát hiện khuyết tật khẩn cấp",
                $"AI phát hiện khuyết tật khẩn '{detection.DefectType}' trong nhiệm vụ bạn được giao. Cần duyệt ngay."))
            .ToList();
        return await SaveAndPushAsync(created, cancellationToken);
    }

    public async Task<int> NotifyResultReadyAsync(Guid missionId, int savedDetections, CancellationToken cancellationToken = default)
    {
        if (savedDetections <= 0)
            return 0;

        var recipients = await AnalystRecipientsAsync(missionId, cancellationToken);
        // Một lô nhiều ảnh sinh nhiều lượt AI: còn thông báo chưa đọc cho nhiệm vụ này thì không tạo thêm.
        var hasUnread = await _db.Notifications.AsNoTracking()
            .Where(n => n.Type == NotificationTypes.AiResultReady && n.ReferenceId == missionId && n.ReadAt == null)
            .Select(n => n.UserId)
            .ToListAsync(cancellationToken);

        var created = recipients
            .Except(hasUnread)
            .Select(userId => NewNotification(userId, NotificationTypes.AiResultReady,
                NotificationTypes.MissionReference, missionId,
                "Có kết quả AI mới chờ duyệt",
                "AI đã phân tích xong ảnh/video mới trong nhiệm vụ bạn được giao, có khuyết tật đang chờ duyệt."))
            .ToList();
        return await SaveAndPushAsync(created, cancellationToken);
    }

    /// <summary>Analyst đang được giao, tài khoản Active, có vùng của nhiệm vụ; nhiệm vụ standalone hoặc chưa có vùng thì không ai.</summary>
    private async Task<List<Guid>> AnalystRecipientsAsync(Guid missionId, CancellationToken cancellationToken)
    {
        var mission = await _db.Missions.AsNoTracking()
            .Where(m => m.Id == missionId)
            .Select(m => new { m.MissionCode, m.RegionId })
            .FirstOrDefaultAsync(cancellationToken);
        if (mission?.RegionId is not Guid regionId || MissionCodes.IsStandalone(mission.MissionCode))
            return new List<Guid>();

        return await _db.MissionAssignments.AsNoTracking()
            .Where(a => a.MissionId == missionId
                        && a.Status == ActiveAssignmentStatus
                        && a.AssignmentRole.ToUpper() == AnalystRole
                        && _db.Users.Any(u => u.Id == a.UserId && u.Status == ActiveUserStatus)
                        && _db.UserGeographicScopes.Any(s => s.UserId == a.UserId && s.RegionId == regionId))
            .Select(a => a.UserId)
            .Distinct()
            .ToListAsync(cancellationToken);
    }

    private static Notification NewNotification(Guid userId, string type, string referenceType, Guid referenceId, string title, string body) => new()
    {
        UserId = userId,
        Type = type,
        ReferenceType = referenceType,
        ReferenceId = referenceId,
        Title = title,
        Body = body,
        SentAt = DateTime.UtcNow
    };

    /// <summary>Lưu trước rồi mới đẩy SignalR, mỗi người nhận đúng một sự kiện cho thông báo của mình.</summary>
    private async Task<int> SaveAndPushAsync(List<Notification> notifications, CancellationToken cancellationToken)
    {
        if (notifications.Count == 0)
            return 0;

        _db.Notifications.AddRange(notifications);
        await _db.SaveChangesAsync(cancellationToken);
        foreach (var notification in notifications)
            await _realtime.SendToUserAsync(notification.UserId, notification, cancellationToken);
        return notifications.Count;
    }
}
