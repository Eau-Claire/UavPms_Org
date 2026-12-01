using System;
using System.Linq;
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
using Xunit;

namespace UavPms.OperationsService.Tests.Features.Missions;

/// <summary>
/// BRL-09 (Human Owner chốt 01/12): phiếu tự sinh khi duyệt khuyết tật luôn ở Open, chưa có Technician, để Manager /
/// SystemAdmin giao thủ công; Technician của nhiệm vụ không được tự giao hay nhận thông báo "được giao phiếu".
/// </summary>
public class AutoTicketManualAssignmentTests
{
    [Fact]
    public async Task ApprovingDefect_CreatesOpenUnassignedTicket_EvenWhenMissionHasTechnician()
    {
        var analystId = Guid.NewGuid();
        var technicianId = Guid.NewGuid();
        var analyst = User(analystId, UserRoles.Analyst);
        await using var db = CreateContext(analyst);
        var (missionId, anomalyId, managerId) = await SeedAsync(db, analystId, technicianId);

        await new MissionLifecycleService(db, analyst).ReviewDetectionAsync(missionId, anomalyId, new ReviewDetectionRequest("Approved"), CancellationToken.None);

        var ticket = await db.MaintenanceTickets.SingleAsync(t => t.AnomalyId == anomalyId);
        ticket.Status.Should().Be(TicketStatus.Open);
        ticket.TechnicianId.Should().BeNull();
        ticket.AssignedAt.Should().BeNull();

        (await db.Notifications.AnyAsync(n => n.UserId == technicianId)).Should().BeFalse();
        (await db.Notifications.CountAsync(n => n.UserId == managerId && n.ReferenceId == ticket.Id)).Should().Be(1);
    }

    private static ICurrentUserServices User(Guid userId, string role)
    {
        var mock = new Mock<ICurrentUserServices>();
        mock.SetupGet(u => u.UserId).Returns(userId);
        mock.SetupGet(u => u.IsAuthenticated).Returns(true);
        mock.SetupGet(u => u.Roles).Returns(new[] { role });
        return mock.Object;
    }

    private static ApplicationDbContext CreateContext(ICurrentUserServices user) =>
        new(new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .ConfigureWarnings(w => w.Ignore(Microsoft.EntityFrameworkCore.Diagnostics.InMemoryEventId.TransactionIgnoredWarning))
            .Options, user);

    private static async Task<(Guid MissionId, Guid AnomalyId, Guid ManagerId)> SeedAsync(ApplicationDbContext db, Guid analystId, Guid technicianId)
    {
        var managerId = Guid.NewGuid();
        db.Users.AddRange(
            new User { Id = analystId, FullName = "Analyst", Status = "Active" },
            new User { Id = managerId, FullName = "Manager", Status = "Active" },
            new User { Id = technicianId, FullName = "Technician", Status = "Active" });
        var mission = new Mission { Id = Guid.NewGuid(), MissionCode = $"MS-{Guid.NewGuid():N}"[..12], Title = "Review", ManagerId = managerId, Status = MissionStatus.Completed };
        foreach (var (userId, role) in new[] { (analystId, MissionAssignment.AnalystRole), (technicianId, MissionAssignment.TechnicianRole) })
        {
            mission.Assignments.Add(new MissionAssignment
            {
                MissionId = mission.Id, UserId = userId, AssignmentRole = role,
                Status = MissionAssignmentStatus.Active, ResponseStatus = MissionAssignmentResponse.Accepted, AssignedAt = DateTime.UtcNow.AddHours(-1)
            });
        }
        db.Missions.Add(mission);

        var tower = new Tower { Id = Guid.NewGuid(), RegionId = Guid.NewGuid(), TowerCode = "T-1" };
        var category = new DefectCategory { Id = 78, CategoryCode = "BROKEN", CategoryName = "Broken", SeverityWeight = 3 };
        var media = new InspectionMedia { Id = Guid.NewGuid(), MissionId = mission.Id, TowerId = tower.Id, MediaType = "Image", FileUrl = "x" };
        var anomaly = new DetectedAnomaly
        {
            Id = Guid.NewGuid(), MediaId = media.Id, Media = media, CategoryId = category.Id, Category = category, TowerId = tower.Id,
            BoundingBox = "{}", ValidationStatus = DetectedAnomaly.StatusPending
        };
        db.AddRange(tower, category, media, anomaly);
        TestRegion.PlaceWithMembers(db, mission);
        await db.SaveChangesAsync();
        return (mission.Id, anomaly.Id, managerId);
    }
}
