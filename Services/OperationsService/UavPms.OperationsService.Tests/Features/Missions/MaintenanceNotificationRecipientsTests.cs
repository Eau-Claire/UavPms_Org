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
using UavPms.Shared.Contracts.Events;
using Xunit;

namespace UavPms.OperationsService.Tests.Features.Missions;

/// <summary>
/// Spec Luồng 5 mục 3: phiếu tự sinh khi duyệt defect báo Technician được gán + Manager của nhiệm vụ;
/// tiến độ phiếu báo hai chiều Technician ↔ Manager, không báo cho chính người thao tác.
/// </summary>
public class MaintenanceNotificationRecipientsTests
{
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

    /// <summary>Nhiệm vụ có Analyst (và Technician nếu truyền) cùng một defect chờ duyệt đã gắn cột.</summary>
    private static async Task<(Mission Mission, Guid AnomalyId)> SeedReviewableDefectAsync(ApplicationDbContext db, Guid analystId, Guid? technicianId)
    {
        var managerId = Guid.NewGuid();
        db.Users.AddRange(new User { Id = analystId, FullName = "Analyst", Status = "Active" }, new User { Id = managerId, FullName = "Manager", Status = "Active" });
        var mission = new Mission { Id = Guid.NewGuid(), MissionCode = $"MS-{Guid.NewGuid():N}"[..12], Title = "Review", ManagerId = managerId, Status = MissionStatus.Completed };
        mission.Assignments.Add(new MissionAssignment
        {
            MissionId = mission.Id, UserId = analystId, AssignmentRole = MissionAssignment.AnalystRole,
            Status = MissionAssignmentStatus.Active, ResponseStatus = MissionAssignmentResponse.Accepted
        });
        if (technicianId is Guid techId)
        {
            db.Users.Add(new User { Id = techId, FullName = "Technician", Status = "Active" });
            mission.Assignments.Add(new MissionAssignment
            {
                MissionId = mission.Id, UserId = techId, AssignmentRole = MissionAssignment.TechnicianRole,
                Status = MissionAssignmentStatus.Active, ResponseStatus = MissionAssignmentResponse.Accepted, AssignedAt = DateTime.UtcNow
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
        tower.RegionId = mission.RegionId!.Value;
        await db.SaveChangesAsync();
        return (mission, anomaly.Id);
    }

    [Fact]
    public async Task ApprovingDefect_NotifiesAssignedTechnicianWithRealtimeEvent_AndMissionManager()
    {
        var analystId = Guid.NewGuid();
        var technicianId = Guid.NewGuid();
        var analyst = User(analystId, UserRoles.Analyst);
        await using var db = CreateContext(analyst);
        var (mission, anomalyId) = await SeedReviewableDefectAsync(db, analystId, technicianId);

        await new MissionLifecycleService(db, analyst).ReviewDetectionAsync(mission.Id, anomalyId, new ReviewDetectionRequest("Approved"), CancellationToken.None);

        var ticket = await db.MaintenanceTickets.SingleAsync(t => t.AnomalyId == anomalyId);
        var notifications = await db.Notifications.Where(n => n.ReferenceId == ticket.Id).ToListAsync();
        notifications.Should().HaveCount(2);
        notifications.Should().ContainSingle(n => n.UserId == technicianId && n.Type.StartsWith(NotificationTypes.MaintenanceAssigned));
        notifications.Should().ContainSingle(n => n.UserId == mission.ManagerId && n.Type.StartsWith(NotificationTypes.MaintenanceTicketCreated));
        notifications.Should().OnlyContain(n => n.ReferenceType == NotificationTypes.MaintenanceTicketReference);

        // Một sự kiện outbox để NotificationService đẩy SignalR cho đúng thông báo của Technician.
        var outbox = await db.OutboxMessages.Where(m => m.MessageType == nameof(MaintenanceTicketAssignedEvent)).ToListAsync();
        outbox.Should().ContainSingle().Which.Payload.Should().Contain(technicianId.ToString());
    }

    [Fact]
    public async Task ApprovingDefect_WithoutTechnician_NotifiesOnlyManager()
    {
        var analystId = Guid.NewGuid();
        var analyst = User(analystId, UserRoles.Analyst);
        await using var db = CreateContext(analyst);
        var (mission, anomalyId) = await SeedReviewableDefectAsync(db, analystId, technicianId: null);

        await new MissionLifecycleService(db, analyst).ReviewDetectionAsync(mission.Id, anomalyId, new ReviewDetectionRequest("Approved"), CancellationToken.None);

        var ticket = await db.MaintenanceTickets.SingleAsync(t => t.AnomalyId == anomalyId);
        (await db.Notifications.Where(n => n.ReferenceId == ticket.Id).ToListAsync())
            .Should().ContainSingle().Which.UserId.Should().Be(mission.ManagerId);
        (await db.OutboxMessages.AnyAsync(m => m.MessageType == nameof(MaintenanceTicketAssignedEvent))).Should().BeFalse();
    }

    [Fact]
    public async Task TicketProgress_NotifiesTheOtherParty_NeverTheActor()
    {
        var technicianId = Guid.NewGuid();
        var managerId = Guid.NewGuid();
        var technician = User(technicianId, UserRoles.Technician);
        await using var db = CreateContext(technician);
        var ticket = new MaintenanceTicket
        {
            Id = Guid.NewGuid(), TicketCode = "TK-2", AnomalyId = Guid.NewGuid(), ManagerId = managerId,
            TechnicianId = technicianId, Status = TicketStatus.Assigned, Description = "Fix"
        };
        db.MaintenanceTickets.Add(ticket);
        db.MaintenanceProofs.AddRange(
            new MaintenanceProof { TicketId = ticket.Id, UploadedBy = technicianId, ProofType = MaintenanceProof.ProofTypeBefore, FileUrl = "before.jpg", TechnicianNotes = "" },
            new MaintenanceProof { TicketId = ticket.Id, UploadedBy = technicianId, ProofType = MaintenanceProof.ProofTypeAfter, FileUrl = "after.jpg", TechnicianNotes = "" });
        await db.SaveChangesAsync();

        var technicianService = new MaintenanceTicketService(db, technician);
        await technicianService.UpdateTicketStatusAsync(ticket.Id, "InProgress");
        await technicianService.UpdateTicketStatusAsync(ticket.Id, "PendingVerification");

        // Đóng phiếu bởi SystemAdmin (cùng DB, bỏ qua kiểm tra vùng) để kiểm chiều Manager → Technician.
        var admin = User(Guid.NewGuid(), UserRoles.SystemAdmin);
        await new MaintenanceTicketService(db, admin).CloseTicketAsync(ticket.Id);

        var notifications = await db.Notifications.Where(n => n.ReferenceId == ticket.Id).ToListAsync();
        notifications.Where(n => n.UserId == managerId).Select(n => n.Type)
            .Should().BeEquivalentTo("MAINTENANCE_STARTED", "MAINTENANCE_PENDING_VERIFICATION");
        notifications.Where(n => n.UserId == technicianId).Select(n => n.Type)
            .Should().BeEquivalentTo("MAINTENANCE_CLOSED");
    }
}
