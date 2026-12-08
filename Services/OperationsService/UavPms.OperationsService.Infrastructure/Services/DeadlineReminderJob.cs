using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using UavPms.OperationsService.Domain.Entities;
using UavPms.OperationsService.Domain.Enums;
using UavPms.OperationsService.Infrastructure.Persistence;
using UavPms.Shared.Contracts.Constants;
using UavPms.Shared.Contracts.Events;

namespace UavPms.OperationsService.Infrastructure.Services;

/// <summary>
/// Nhắc hạn &amp; quá hạn tự động theo spec §5.6: sắp đến giờ check-in (chỉ trong app), quá hạn check-in, nhắc duyệt defect khẩn, nhắc hạn / quá hạn phiếu bảo trì,
/// và nhiệm vụ quá giờ kết thúc mà chưa đóng (chỉ cảnh báo, không tự đóng).
/// Ngưỡng đọc từ SystemSettings; mỗi mốc có cờ <c>*NotifiedAt</c> nên mỗi đối tượng chỉ được nhắc một lần dù job chạy mỗi phút.
/// Mỗi người nhận có một thông báo DB kèm <see cref="NotificationPushEvent"/> trong outbox để NotificationService đẩy SignalR
/// đúng một lần; email do PushNotificationsJob gửi theo <see cref="NotificationTypes.SendsEmail"/>.
/// </summary>
public sealed class DeadlineReminderJob : BackgroundService
{
    public const int DefaultCheckInUpcomingMinutes = 30;
    public const int DefaultCheckInOverdueMinutes = 15;
    public const int DefaultEmergencyReviewMinutes = 30;
    public const int DefaultMaintenanceDueHours = 24;
    public const int DefaultMaintenanceEmergencyDueHours = 2;
    public const int DefaultMissionOverdueMinutes = 30;
    public const int DefaultMaintenanceVerificationDays = 2;

    // Nhiệm vụ còn mở (chưa Completed / Cancelled) mà đã có lịch: quá giờ kết thúc là bị bỏ quên.
    private static readonly MissionStatus[] OpenMissionStatuses =
    {
        MissionStatus.PendingAcceptance, MissionStatus.Confirmed, MissionStatus.Ready,
        MissionStatus.InProgress, MissionStatus.Suspended
    };

    private static readonly TimeSpan CheckInterval = TimeSpan.FromMinutes(1);

    // Phiếu còn đang chờ làm; PendingVerification đã chuyển sang lượt Manager nghiệm thu nên không nhắc Technician nữa.
    private static readonly TicketStatus[] WorkingTicketStatuses =
        { TicketStatus.Open, TicketStatus.Assigned, TicketStatus.InProgress };

    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<DeadlineReminderJob> _logger;

    public DeadlineReminderJob(IServiceScopeFactory scopeFactory, ILogger<DeadlineReminderJob> logger)
    {
        _scopeFactory = scopeFactory;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                using var scope = _scopeFactory.CreateScope();
                var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
                var sent = await SweepAsync(db, DateTime.UtcNow, stoppingToken);
                if (sent > 0)
                    _logger.LogInformation("DeadlineReminderJob created {Count} reminder notifications.", sent);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "DeadlineReminderJob sweep failed; retrying next interval.");
            }

            try
            {
                await Task.Delay(CheckInterval, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
        }
    }

    /// <summary>Quét mọi mốc nhắc tại thời điểm <paramref name="now"/>, lưu một lần; trả về số thông báo đã tạo.</summary>
    public static async Task<int> SweepAsync(ApplicationDbContext db, DateTime now, CancellationToken ct)
    {
        var sent = await NotifyCheckInUpcomingAsync(db, now, ct)
                   + await NotifyCheckInOverdueAsync(db, now, ct)
                   + await NotifyEmergencyReviewOverdueAsync(db, now, ct)
                   + await NotifyMaintenanceDeadlinesAsync(db, now, ct)
                   + await NotifyPendingVerificationAsync(db, now, ct)
                   + await NotifyMissionOverdueAsync(db, now, ct);
        if (sent > 0)
            await db.SaveChangesAsync(ct);
        return sent;
    }

    /// <summary>
    /// Nhiệm vụ đã Confirmed, còn trong khoảng ngưỡng trước giờ bắt đầu mà Inspector chưa check-in → nhắc Inspector đó.
    /// Chống trùng bằng chính thông báo đã gửi trong khung nhắc hiện tại (không cần thêm cột): dời lịch sang giờ khác thì
    /// thông báo cũ nằm ngoài khung mới nên vẫn được nhắc lại đúng một lần.
    /// </summary>
    private static async Task<int> NotifyCheckInUpcomingAsync(ApplicationDbContext db, DateTime now, CancellationToken ct)
    {
        var minutes = await MissionResourceGuard.GetPositiveIntSettingAsync(
            db, SettingKeys.ReminderCheckInUpcomingMinutes, DefaultCheckInUpcomingMinutes, ct);
        var startsBefore = now.AddMinutes(minutes);

        var missions = await db.Missions
            .Include(m => m.Assignments)
            .Include(m => m.CheckIns)
            .Where(m => !m.IsDeleted
                        && m.Status == MissionStatus.Confirmed
                        && m.PlannedStart != null
                        && m.PlannedStart > now
                        && m.PlannedStart <= startsBefore
                        && !m.MissionCode.StartsWith(MissionCodes.StandalonePrefix))
            .ToListAsync(ct);

        var sent = 0;
        foreach (var mission in missions)
        {
            var windowStart = mission.PlannedStart!.Value.AddMinutes(-minutes);
            var alreadyReminded = await db.Notifications.AnyAsync(n =>
                n.ReferenceId == mission.Id && n.Type == NotificationTypes.MissionCheckInUpcoming && n.SentAt >= windowStart, ct);
            if (alreadyReminded)
                continue;

            var checkedIn = mission.CheckIns.Where(c => !c.IsDeleted).Select(c => c.UserId).ToHashSet();
            var pendingInspectors = mission.ActiveAssignments()
                .Where(a => a.HasRole(MissionAssignment.InspectorRole) && !checkedIn.Contains(a.UserId))
                .Select(a => a.UserId)
                .Where(id => id != Guid.Empty)
                .Distinct();

            var title = $"[SẮP ĐẾN GIỜ CHECK-IN] Nhiệm vụ {mission.MissionCode}";
            // Ghi số phút còn lại thay vì giờ cụ thể: BE lưu UTC, ghi giờ vào chuỗi sẽ lệch múi giờ người đọc.
            var minutesLeft = (int)Math.Ceiling((mission.PlannedStart.Value - now).TotalMinutes);
            var body = $"Còn khoảng {minutesLeft} phút nữa là đến giờ bắt đầu nhiệm vụ \"{mission.Title}\". " +
                       "Hãy có mặt và check-in tại cột đầu tiên.";
            foreach (var userId in pendingInspectors)
            {
                AddReminder(db, userId, NotificationTypes.MissionCheckInUpcoming, title, body,
                    NotificationTypes.MissionReference, mission.Id, now);
                sent++;
            }
        }
        return sent;
    }

    /// <summary>Nhiệm vụ đã Confirmed, quá giờ bắt đầu + ngưỡng mà còn Inspector chưa check-in → Inspector đó + Manager.</summary>
    private static async Task<int> NotifyCheckInOverdueAsync(ApplicationDbContext db, DateTime now, CancellationToken ct)
    {
        var minutes = await MissionResourceGuard.GetPositiveIntSettingAsync(
            db, SettingKeys.ReminderCheckInOverdueMinutes, DefaultCheckInOverdueMinutes, ct);
        var startedBefore = now.AddMinutes(-minutes);

        var missions = await db.Missions
            .Include(m => m.Assignments)
            .Include(m => m.CheckIns)
            .Where(m => !m.IsDeleted
                        && m.Status == MissionStatus.Confirmed
                        && m.CheckInOverdueNotifiedAt == null
                        && m.PlannedStart != null
                        && m.PlannedStart <= startedBefore
                        && !m.MissionCode.StartsWith(MissionCodes.StandalonePrefix))
            .ToListAsync(ct);

        var sent = 0;
        foreach (var mission in missions)
        {
            mission.CheckInOverdueNotifiedAt = now;
            var checkedIn = mission.CheckIns.Where(c => !c.IsDeleted).Select(c => c.UserId).ToHashSet();
            var lateInspectors = mission.ActiveAssignments()
                .Where(a => a.HasRole(MissionAssignment.InspectorRole) && !checkedIn.Contains(a.UserId))
                .Select(a => a.UserId);

            var title = $"[QUÁ HẠN CHECK-IN] Nhiệm vụ {mission.MissionCode}";
            var body = $"Đã quá {minutes} phút sau giờ bắt đầu nhiệm vụ \"{mission.Title}\" mà Inspector chưa check-in tại cột đầu tiên.";
            foreach (var userId in lateInspectors.Append(mission.ManagerId).Where(id => id != Guid.Empty).Distinct())
            {
                AddReminder(db, userId, NotificationTypes.MissionCheckInOverdue, title, body,
                    NotificationTypes.MissionReference, mission.Id, now);
                sent++;
            }
        }
        return sent;
    }

    /// <summary>
    /// Nhiệm vụ còn mở quá giờ kết thúc + ngưỡng → Manager tạo nhiệm vụ (người chịu trách nhiệm đóng / hủy / dời lịch).
    /// Chỉ cảnh báo, không tự đóng: tự đóng sẽ lưu flight log và giải phóng UAV khi chưa ai xác nhận chuyến bay đã xong.
    /// Chống trùng bằng chính thông báo đã gửi nên không cần thêm cột.
    /// </summary>
    private static async Task<int> NotifyMissionOverdueAsync(ApplicationDbContext db, DateTime now, CancellationToken ct)
    {
        var minutes = await MissionResourceGuard.GetPositiveIntSettingAsync(
            db, SettingKeys.ReminderMissionOverdueMinutes, DefaultMissionOverdueMinutes, ct);
        var endedBefore = now.AddMinutes(-minutes);

        var missions = await db.Missions
            .Where(m => !m.IsDeleted
                        && OpenMissionStatuses.Contains(m.Status)
                        && m.PlannedEnd != null
                        && m.PlannedEnd <= endedBefore
                        && m.ManagerId != Guid.Empty
                        && !m.MissionCode.StartsWith(MissionCodes.StandalonePrefix)
                        && !db.Notifications.Any(n => n.ReferenceId == m.Id && n.Type == NotificationTypes.MissionOverdue))
            .ToListAsync(ct);

        foreach (var mission in missions)
        {
            var started = mission.Status is MissionStatus.InProgress or MissionStatus.Suspended;
            var action = started ? "hãy hoàn thành hoặc tạm dừng nhiệm vụ" : "nhiệm vụ chưa bay, hãy hủy hoặc dời lịch";
            AddReminder(db, mission.ManagerId, NotificationTypes.MissionOverdue,
                $"[QUÁ GIỜ KẾT THÚC] Nhiệm vụ {mission.MissionCode}",
                $"Nhiệm vụ \"{mission.Title}\" đã quá {minutes} phút sau giờ kết thúc dự kiến mà vẫn ở trạng thái {mission.Status}: {action}.",
                NotificationTypes.MissionReference, mission.Id, now);
        }
        return missions.Count;
    }

    /// <summary>Defect khẩn còn chờ duyệt quá ngưỡng → Analyst đang được giao của nhiệm vụ.</summary>
    private static async Task<int> NotifyEmergencyReviewOverdueAsync(ApplicationDbContext db, DateTime now, CancellationToken ct)
    {
        var minutes = await MissionResourceGuard.GetPositiveIntSettingAsync(
            db, SettingKeys.ReminderEmergencyReviewMinutes, DefaultEmergencyReviewMinutes, ct);
        var detectedBefore = now.AddMinutes(-minutes);

        // Cùng luật với AnomalySeverityRules.IsEmergency (BE-REQ-210): Severity lưu riêng thắng cờ danh mục; bỏ SeverityWeight >= 4.
        var anomalies = await db.DetectedAnomalies
            .Include(a => a.Category)
            .Include(a => a.Media!).ThenInclude(m => m.Mission!).ThenInclude(m => m.Assignments)
            .Where(a => !a.IsDeleted
                        && a.SupersededById == null
                        && a.EmergencyReviewNotifiedAt == null
                        && (a.ValidationStatus == DetectedAnomaly.StatusPending
                            || a.ValidationStatus == DetectedAnomaly.StatusInReview
                            || a.ValidationStatus == "")
                        && a.CreatedAt <= detectedBefore
                        && a.Category != null
                        && ((a.Severity != null && a.Severity != "" && a.Severity == DetectedAnomaly.SeverityEmergency)
                            || ((a.Severity == null || a.Severity == "") && a.Category.IsEmergencyClass))
                        && a.Media != null
                        && a.Media.Mission != null
                        && !a.Media.Mission.MissionCode.StartsWith(MissionCodes.StandalonePrefix))
            .ToListAsync(ct);

        var sent = 0;
        foreach (var anomaly in anomalies)
        {
            // Đặt cờ cả khi nhiệm vụ chưa có Analyst để job không quét lại defect này mỗi phút.
            anomaly.EmergencyReviewNotifiedAt = now;
            var mission = anomaly.Media!.Mission!;
            var analysts = mission.ActiveAssignments()
                .Where(a => a.HasRole(MissionAssignment.AnalystRole))
                .Select(a => a.UserId)
                .Distinct();

            var title = $"[DUYỆT KHẨN] Khuyết tật khẩn chờ duyệt: {mission.MissionCode}";
            var body = $"Khuyết tật khẩn \"{anomaly.Category!.CategoryName}\" của nhiệm vụ \"{mission.Title}\" đã chờ duyệt quá {minutes} phút.";
            foreach (var analystId in analysts)
            {
                AddReminder(db, analystId, NotificationTypes.EmergencyDefectReviewOverdue, title, body,
                    NotificationTypes.DetectedAnomalyReference, anomaly.Id, now);
                sent++;
            }
        }
        return sent;
    }

    /// <summary>Phiếu đang làm: nhắc trước hạn (24 giờ thường / 2 giờ Emergency) và báo khi quá hạn → Technician + Manager.</summary>
    private static async Task<int> NotifyMaintenanceDeadlinesAsync(ApplicationDbContext db, DateTime now, CancellationToken ct)
    {
        var normalHours = await MissionResourceGuard.GetPositiveIntSettingAsync(
            db, SettingKeys.ReminderMaintenanceDueHours, DefaultMaintenanceDueHours, ct);
        var emergencyHours = await MissionResourceGuard.GetPositiveIntSettingAsync(
            db, SettingKeys.ReminderMaintenanceEmergencyDueHours, DefaultMaintenanceEmergencyDueHours, ct);
        var dueBefore = now.AddHours(Math.Max(normalHours, emergencyHours));

        var tickets = await db.MaintenanceTickets
            .Where(t => !t.IsDeleted
                        && WorkingTicketStatuses.Contains(t.Status)
                        && t.DueDate != null
                        && t.DueDate <= dueBefore
                        && (t.OverdueNotifiedAt == null || t.DueReminderNotifiedAt == null))
            .ToListAsync(ct);

        var sent = 0;
        foreach (var ticket in tickets)
        {
            var isEmergency = ticket.Priority == TicketPriority.Emergency;
            var due = ticket.DueDate!.Value;
            if (due <= now)
            {
                if (ticket.OverdueNotifiedAt != null)
                    continue;
                // Đã quá hạn thì nhắc "sắp đến hạn" không còn ý nghĩa: đóng luôn mốc đó.
                ticket.OverdueNotifiedAt = now;
                ticket.DueReminderNotifiedAt ??= now;
                sent += NotifyTicketParties(db, ticket, NotificationTypes.MaintenanceOverdue,
                    $"[QUÁ HẠN] Phiếu bảo trì {ticket.TicketCode}",
                    $"Phiếu bảo trì {ticket.TicketCode} đã quá hạn xử lý ({due:yyyy-MM-dd HH:mm} UTC).", now);
                continue;
            }

            var reminderHours = isEmergency ? emergencyHours : normalHours;
            if (ticket.DueReminderNotifiedAt != null || due > now.AddHours(reminderHours))
                continue;
            ticket.DueReminderNotifiedAt = now;
            sent += NotifyTicketParties(db, ticket, NotificationTypes.WithUrgency(NotificationTypes.MaintenanceDueSoon, isEmergency),
                $"[SẮP ĐẾN HẠN] Phiếu bảo trì {ticket.TicketCode}",
                $"Phiếu bảo trì {ticket.TicketCode} sẽ đến hạn lúc {due:yyyy-MM-dd HH:mm} UTC.", now);
        }
        return sent;
    }

    /// <summary>
    /// Phiếu nằm ở chờ nghiệm thu quá ngưỡng ngày mà không có thay đổi → nhắc Manager của phiếu nghiệm thu.
    /// Mốc tính từ lần thay đổi cuối (UpdatedAt, gồm cả lúc gửi nghiệm thu); chống trùng bằng thông báo đã gửi sau mốc đó,
    /// nên trả làm lại rồi gửi nghiệm thu lần nữa thì được nhắc lại một lần.
    /// </summary>
    private static async Task<int> NotifyPendingVerificationAsync(ApplicationDbContext db, DateTime now, CancellationToken ct)
    {
        var days = await MissionResourceGuard.GetPositiveIntSettingAsync(
            db, SettingKeys.ReminderMaintenanceVerificationDays, DefaultMaintenanceVerificationDays, ct);
        var idleSince = now.AddDays(-days);

        var tickets = await db.MaintenanceTickets
            .Where(t => !t.IsDeleted
                        && t.Status == TicketStatus.PendingVerification
                        && (t.UpdatedAt ?? t.CreatedAt) <= idleSince)
            .ToListAsync(ct);

        var sent = 0;
        foreach (var ticket in tickets)
        {
            var pendingSince = ticket.UpdatedAt ?? ticket.CreatedAt;
            var alreadyReminded = await db.Notifications.AnyAsync(n =>
                n.ReferenceId == ticket.Id && n.Type == NotificationTypes.MaintenanceVerificationPending && n.SentAt >= pendingSince, ct);
            if (alreadyReminded || ticket.ManagerId == Guid.Empty)
                continue;

            var waitingDays = (int)Math.Floor((now - pendingSince).TotalDays);
            AddReminder(db, ticket.ManagerId, NotificationTypes.MaintenanceVerificationPending,
                $"[CHỜ NGHIỆM THU] Phiếu bảo trì {ticket.TicketCode}",
                $"Phiếu bảo trì {ticket.TicketCode} đã chờ nghiệm thu {waitingDays} ngày. Hãy kiểm tra minh chứng để đóng phiếu hoặc trả làm lại.",
                NotificationTypes.MaintenanceTicketReference, ticket.Id, now);
            sent++;
        }
        return sent;
    }

    private static int NotifyTicketParties(ApplicationDbContext db, MaintenanceTicket ticket, string type, string title, string body, DateTime now)
    {
        var recipients = new[] { ticket.TechnicianId ?? Guid.Empty, ticket.ManagerId }
            .Where(id => id != Guid.Empty)
            .Distinct()
            .ToList();
        foreach (var userId in recipients)
            AddReminder(db, userId, type, title, body, NotificationTypes.MaintenanceTicketReference, ticket.Id, now);
        return recipients.Count;
    }

    /// <summary>Thông báo DB cho một người nhận + sự kiện outbox để NotificationService đẩy SignalR cho đúng bản ghi này.</summary>
    private static void AddReminder(ApplicationDbContext db, Guid userId, string type, string title, string body,
        string referenceType, Guid referenceId, DateTime now)
    {
        var notification = new Notification
        {
            UserId = userId,
            Type = type,
            Title = title,
            Body = body,
            ReferenceType = referenceType,
            ReferenceId = referenceId,
            SentAt = now
        };
        db.Notifications.Add(notification);

        var pushEvent = new NotificationPushEvent
        {
            UserId = userId,
            NotificationId = notification.Id,
            Type = type,
            Title = title,
            Body = body,
            ReferenceType = referenceType,
            ReferenceId = referenceId,
            SentAt = now
        };
        db.OutboxMessages.Add(new OutboxMessage
        {
            Id = Guid.NewGuid(),
            MessageType = nameof(NotificationPushEvent),
            Payload = JsonSerializer.Serialize(pushEvent),
            OccurredAt = now
        });
    }
}
