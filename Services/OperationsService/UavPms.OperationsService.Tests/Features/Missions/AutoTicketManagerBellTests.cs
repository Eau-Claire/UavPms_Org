using System;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Moq;
using UavPms.OperationsService.Application.Features.Missions.DTOs;
using UavPms.OperationsService.Domain.Entities;
using UavPms.OperationsService.Domain.Enums;
using UavPms.OperationsService.Domain.Interfaces.Services;
using UavPms.OperationsService.Infrastructure.Persistence;
using UavPms.OperationsService.Infrastructure.Services;
using UavPms.OperationsService.Tests.Common;
using UavPms.Shared.Contracts.Constants;
using UavPms.Shared.Contracts.Events;
using Xunit;

namespace UavPms.OperationsService.Tests.Features.Missions;

/// <summary>
/// BRL-09: phiếu tự sinh chờ Manager giao, nên thông báo cho Manager phải nhảy chuông ngay (NotificationPushEvent trỏ đúng
/// bản ghi), giống các bước tiến độ phiếu khác, không bắt Manager F5.
/// </summary>
public class AutoTicketManagerBellTests
{
    [Fact]
    public async Task ApprovingDefect_PushesManagerNotificationRealtime()
    {
        var analystId = Guid.NewGuid();
        var managerId = Guid.NewGuid();
        var user = new Mock<ICurrentUserServices>();
        user.SetupGet(u => u.UserId).Returns(analystId);
        user.SetupGet(u => u.IsAuthenticated).Returns(true);
        user.SetupGet(u => u.Roles).Returns(new[] { UserRoles.Analyst });
        await using var db = new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .ConfigureWarnings(w => w.Ignore(Microsoft.EntityFrameworkCore.Diagnostics.InMemoryEventId.TransactionIgnoredWarning))
            .Options, user.Object);

        db.Users.AddRange(new User { Id = analystId, FullName = "Analyst", Status = "Active" }, new User { Id = managerId, FullName = "Manager", Status = "Active" });
        var mission = new Mission { Id = Guid.NewGuid(), MissionCode = "MS-BELL-1", Title = "Bell", ManagerId = managerId, Status = MissionStatus.Completed };
        mission.Assignments.Add(new MissionAssignment
        {
            MissionId = mission.Id, UserId = analystId, AssignmentRole = MissionAssignment.AnalystRole,
            Status = MissionAssignmentStatus.Active, ResponseStatus = MissionAssignmentResponse.Accepted
        });
        db.Missions.Add(mission);
        var tower = new Tower { Id = Guid.NewGuid(), RegionId = Guid.NewGuid(), TowerCode = "T-BELL" };
        var category = new DefectCategory { Id = 81, CategoryCode = "BROKEN", CategoryName = "Broken", SeverityWeight = 3 };
        var media = new InspectionMedia { Id = Guid.NewGuid(), MissionId = mission.Id, TowerId = tower.Id, MediaType = "Image", FileUrl = "x" };
        var anomaly = new DetectedAnomaly
        {
            Id = Guid.NewGuid(), MediaId = media.Id, Media = media, CategoryId = category.Id, Category = category, TowerId = tower.Id,
            BoundingBox = "{}", ValidationStatus = DetectedAnomaly.StatusPending
        };
        db.AddRange(tower, category, media, anomaly);
        TestRegion.PlaceWithMembers(db, mission);
        await db.SaveChangesAsync();

        await new MissionLifecycleService(db, user.Object).ReviewDetectionAsync(mission.Id, anomaly.Id, new ReviewDetectionRequest("Approved"), CancellationToken.None);

        var notification = await db.Notifications.SingleAsync(n => n.UserId == managerId && n.Type.StartsWith(NotificationTypes.MaintenanceTicketCreated));
        var pushes = (await db.OutboxMessages.Where(m => m.MessageType == nameof(NotificationPushEvent)).ToListAsync())
            .Select(m => JsonSerializer.Deserialize<NotificationPushEvent>(m.Payload)!)
            .ToList();
        pushes.Should().ContainSingle(p => p.UserId == managerId).Which.NotificationId.Should().Be(notification.Id);
    }
}
