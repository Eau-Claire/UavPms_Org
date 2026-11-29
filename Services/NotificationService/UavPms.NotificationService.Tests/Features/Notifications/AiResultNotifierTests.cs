using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Moq;
using UavPms.NotificationService.Domain.Entities;
using UavPms.NotificationService.Domain.Interfaces.Services;
using UavPms.NotificationService.Infrastructure.Persistence;
using UavPms.NotificationService.Infrastructure.Services;
using UavPms.Shared.Contracts.Constants;
using UavPms.Shared.Contracts.Events;
using Xunit;

namespace UavPms.NotificationService.Tests.Features.Notifications;

/// <summary>
/// Spec Luồng 5 mục 3 + BE-REQ-005: kết quả AI chỉ báo Analyst được giao của nhiệm vụ, tài khoản Active và có vùng của nhiệm vụ.
/// Trước đây mỗi defect gửi CriticalAlert cho mọi SystemAdmin + Manager toàn hệ thống.
/// </summary>
public class AiResultNotifierTests
{
    private readonly Guid _regionId = Guid.NewGuid();
    private readonly Mock<IRealtimeNotificationService> _realtime = new();

    private static ApplicationDbContext CreateDb() =>
        new(new DbContextOptionsBuilder<ApplicationDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options, null);

    private Guid AddUser(ApplicationDbContext db, string status = "Active", bool inRegion = true)
    {
        var user = new User { Id = Guid.NewGuid(), FullName = "U", Email = $"{Guid.NewGuid():N}@example.com", Status = status };
        db.Users.Add(user);
        if (inRegion)
            db.UserGeographicScopes.Add(new UserGeographicScope { UserId = user.Id, RegionId = _regionId });
        return user.Id;
    }

    private Mission AddMission(ApplicationDbContext db, string code = "MS-001", Guid? managerId = null)
    {
        var mission = new Mission { Id = Guid.NewGuid(), MissionCode = code, Title = "T", ManagerId = managerId ?? Guid.NewGuid(), RegionId = _regionId, Status = "Completed" };
        db.Missions.Add(mission);
        return mission;
    }

    private static void Assign(ApplicationDbContext db, Mission mission, Guid userId, string role) =>
        db.MissionAssignments.Add(new MissionAssignment { MissionId = mission.Id, UserId = userId, AssignmentRole = role, Status = "Active" });

    private static AiDetectionCompletedEvent Emergency(Mission mission, Guid anomalyId) => new()
    {
        MissionId = mission.Id, AnomalyId = anomalyId, DefectType = "Cháy", IsEmergencyClass = true
    };

    [Fact]
    public async Task EmergencyDefect_NotifiesOnlyAssignedActiveAnalystInRegion_Once()
    {
        await using var db = CreateDb();
        var manager = AddUser(db);
        var mission = AddMission(db, managerId: manager);
        var analyst = AddUser(db);
        var analystNoRegion = AddUser(db, inRegion: false);
        var analystSuspended = AddUser(db, status: "Suspended");
        var inspector = AddUser(db);
        var otherMissionAnalyst = AddUser(db);
        Assign(db, mission, analyst, "ANALYST");
        Assign(db, mission, analystNoRegion, "ANALYST");
        Assign(db, mission, analystSuspended, "Analyst");
        Assign(db, mission, inspector, "INSPECTOR");
        Assign(db, AddMission(db, "MS-002"), otherMissionAnalyst, "ANALYST");
        await db.SaveChangesAsync();
        var notifier = new AiResultNotifier(db, _realtime.Object);
        var anomalyId = Guid.NewGuid();

        (await notifier.NotifyEmergencyDefectAsync(Emergency(mission, anomalyId))).Should().Be(1);
        // Sự kiện trùng (giao lại từ RabbitMQ) không tạo thêm thông báo.
        (await notifier.NotifyEmergencyDefectAsync(Emergency(mission, anomalyId))).Should().Be(0);

        var notification = (await db.Notifications.ToListAsync()).Should().ContainSingle().Subject;
        notification.UserId.Should().Be(analyst);
        notification.Type.Should().Be(NotificationTypes.CriticalAlert);
        notification.ReferenceType.Should().Be(NotificationTypes.DetectedAnomalyReference);
        notification.ReferenceId.Should().Be(anomalyId);
        _realtime.Verify(r => r.SendToUserAsync(analyst, It.IsAny<Notification>(), It.IsAny<CancellationToken>()), Times.Once);
        _realtime.Verify(r => r.SendToUserAsync(It.IsAny<Guid>(), It.IsAny<Notification>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Theory]
    [InlineData(false, "MS-003")]
    [InlineData(true, "STD-abc")]
    public async Task NonEmergencyDefect_OrStandaloneMission_NotifiesNobody(bool isEmergency, string missionCode)
    {
        await using var db = CreateDb();
        var mission = AddMission(db, missionCode);
        Assign(db, mission, AddUser(db), "ANALYST");
        await db.SaveChangesAsync();

        var detection = Emergency(mission, Guid.NewGuid());
        detection.IsEmergencyClass = isEmergency;
        (await new AiResultNotifier(db, _realtime.Object).NotifyEmergencyDefectAsync(detection)).Should().Be(0);
        (await db.Notifications.AnyAsync()).Should().BeFalse();
    }

    [Fact]
    public async Task ConfirmationEvent_WithoutAnomalyId_IsIgnored()
    {
        await using var db = CreateDb();
        var mission = AddMission(db);
        Assign(db, mission, AddUser(db), "ANALYST");
        await db.SaveChangesAsync();

        // DefectDetectedEvent (Analyst xác nhận) đọc thành AiDetectionCompletedEvent sẽ không có AnomalyId.
        var confirmation = new AiDetectionCompletedEvent { MissionId = mission.Id, IsEmergencyClass = true };
        (await new AiResultNotifier(db, _realtime.Object).NotifyEmergencyDefectAsync(confirmation)).Should().Be(0);
    }

    [Fact]
    public async Task ResultReady_KeepsOneUnreadPerAnalystAndMission()
    {
        await using var db = CreateDb();
        var mission = AddMission(db);
        var analyst = AddUser(db);
        Assign(db, mission, analyst, "ANALYST");
        await db.SaveChangesAsync();
        var notifier = new AiResultNotifier(db, _realtime.Object);

        (await notifier.NotifyResultReadyAsync(mission.Id, savedDetections: 0)).Should().Be(0);
        (await notifier.NotifyResultReadyAsync(mission.Id, savedDetections: 3)).Should().Be(1);
        // Lượt AI tiếp theo của cùng lô khi Analyst chưa đọc: không tạo thêm.
        (await notifier.NotifyResultReadyAsync(mission.Id, savedDetections: 2)).Should().Be(0);

        var first = await db.Notifications.SingleAsync();
        first.Type.Should().Be(NotificationTypes.AiResultReady);
        first.ReferenceType.Should().Be(NotificationTypes.MissionReference);
        first.ReferenceId.Should().Be(mission.Id);

        // Đã đọc thì lượt sau được báo lại.
        first.MarkAsRead();
        await db.SaveChangesAsync();
        (await notifier.NotifyResultReadyAsync(mission.Id, savedDetections: 1)).Should().Be(1);
        (await db.Notifications.CountAsync(n => n.UserId == analyst)).Should().Be(2);
    }
}
