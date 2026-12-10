using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Moq;
using UavPms.OperationsService.Application.Common.Exceptions;
using UavPms.OperationsService.Application.Features.Maintenance.DTOs;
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
/// BE-REQ-005: FR-011 (từ chối phải có lý do), BRL-09 (phiếu tự sinh luôn Open, Manager giao thủ công),
/// FR-014 (nghiệm thu cần ảnh trước + sau, trả làm lại cần lý do).
/// </summary>
public class Be005WorkflowRulesTests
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

    /// <summary>Nhiệm vụ có Analyst được giao và một defect đang chờ duyệt (đã gắn cột); trả về id nhiệm vụ và defect.</summary>
    private static async Task<(Guid MissionId, Guid AnomalyId)> SeedReviewableDefectAsync(
        ApplicationDbContext db, Guid analystId, params (Guid UserId, DateTime AssignedAt)[] technicians)
    {
        var managerId = Guid.NewGuid();
        db.Users.AddRange(new User { Id = analystId, FullName = "Analyst", Status = "Active" }, new User { Id = managerId, FullName = "Manager", Status = "Active" });
        var mission = new Mission { Id = Guid.NewGuid(), MissionCode = $"MS-{Guid.NewGuid():N}"[..12], Title = "Review", ManagerId = managerId, Status = MissionStatus.Completed };
        mission.Assignments.Add(new MissionAssignment
        {
            MissionId = mission.Id, UserId = analystId, AssignmentRole = MissionAssignment.AnalystRole,
            Status = MissionAssignmentStatus.Active, ResponseStatus = MissionAssignmentResponse.Accepted
        });
        foreach (var (technicianId, assignedAt) in technicians)
        {
            db.Users.Add(new User { Id = technicianId, FullName = "Technician", Status = "Active" });
            mission.Assignments.Add(new MissionAssignment
            {
                MissionId = mission.Id, UserId = technicianId, AssignmentRole = MissionAssignment.TechnicianRole,
                Status = MissionAssignmentStatus.Active, ResponseStatus = MissionAssignmentResponse.Accepted, AssignedAt = assignedAt
            });
        }
        db.Missions.Add(mission);

        var tower = new Tower { Id = Guid.NewGuid(), RegionId = Guid.NewGuid(), TowerCode = "T-1" };
        var category = new DefectCategory { Id = 77, CategoryCode = "BROKEN", CategoryName = "Broken", SeverityWeight = 3 };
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
        return (mission.Id, anomaly.Id);
    }

    [Fact]
    public async Task ApprovingDefect_LeavesTicketOpen_EvenWithMissionTechnicians()
    {
        var analystId = Guid.NewGuid();
        var analyst = User(analystId, UserRoles.Analyst);
        await using var db = CreateContext(analyst);
        var firstTechnician = Guid.NewGuid();
        var laterTechnician = Guid.NewGuid();
        // BRL-09 (Human Owner chốt 01/12): nhiệm vụ có Technician vẫn không tự giao phiếu.
        var (missionId, anomalyId) = await SeedReviewableDefectAsync(db, analystId,
            (laterTechnician, DateTime.UtcNow.AddHours(-1)), (firstTechnician, DateTime.UtcNow.AddHours(-5)));

        await new MissionLifecycleService(db, analyst).ReviewDetectionAsync(missionId, anomalyId, new ReviewDetectionRequest("Approved"), CancellationToken.None);

        var ticket = await db.MaintenanceTickets.SingleAsync(t => t.AnomalyId == anomalyId);
        ticket.TechnicianId.Should().BeNull();
        ticket.Status.Should().Be(TicketStatus.Open);
        ticket.AssignedAt.Should().BeNull();
    }

    [Fact]
    public async Task ApprovingDefect_SkipsTechnicianWhoLostRegionAccess()
    {
        var analystId = Guid.NewGuid();
        var analyst = User(analystId, UserRoles.Analyst);
        await using var db = CreateContext(analyst);
        var technicianId = Guid.NewGuid();
        var (missionId, anomalyId) = await SeedReviewableDefectAsync(db, analystId, (technicianId, DateTime.UtcNow));
        var scope = await db.UserGeographicScopes.SingleAsync(s => s.UserId == technicianId);
        db.UserGeographicScopes.Remove(scope);
        await db.SaveChangesAsync();

        await new MissionLifecycleService(db, analyst).ReviewDetectionAsync(missionId, anomalyId, new ReviewDetectionRequest("Approved"), CancellationToken.None);

        var ticket = await db.MaintenanceTickets.SingleAsync(t => t.AnomalyId == anomalyId);
        ticket.TechnicianId.Should().BeNull();
        ticket.Status.Should().Be(TicketStatus.Open);
    }

    [Fact]
    public async Task ApprovingDefect_WithoutTechnician_LeavesTicketOpen()
    {
        var analystId = Guid.NewGuid();
        var analyst = User(analystId, UserRoles.Analyst);
        await using var db = CreateContext(analyst);
        var (missionId, anomalyId) = await SeedReviewableDefectAsync(db, analystId);

        await new MissionLifecycleService(db, analyst).ReviewDetectionAsync(missionId, anomalyId, new ReviewDetectionRequest("Approved"), CancellationToken.None);

        var ticket = await db.MaintenanceTickets.SingleAsync(t => t.AnomalyId == anomalyId);
        ticket.TechnicianId.Should().BeNull();
        ticket.Status.Should().Be(TicketStatus.Open);
    }

    [Fact]
    public async Task RejectingDefect_RequiresReason()
    {
        var analystId = Guid.NewGuid();
        var analyst = User(analystId, UserRoles.Analyst);
        await using var db = CreateContext(analyst);
        var (missionId, anomalyId) = await SeedReviewableDefectAsync(db, analystId);
        var service = new MissionLifecycleService(db, analyst);

        var withoutReason = () => service.ReviewDetectionAsync(missionId, anomalyId, new ReviewDetectionRequest("Rejected"), CancellationToken.None);
        await withoutReason.Should().ThrowAsync<BusinessRuleException>().WithMessage("*REJECT_REASON_REQUIRED*");
        (await db.DetectedAnomalies.SingleAsync(a => a.Id == anomalyId)).ValidationStatus.Should().Be(DetectedAnomaly.StatusPending);

        await service.ReviewDetectionAsync(missionId, anomalyId, new ReviewDetectionRequest("Rejected", ReviewNotes: "Glare, not a defect"), CancellationToken.None);
        (await db.DetectedAnomalies.SingleAsync(a => a.Id == anomalyId)).ValidationStatus.Should().Be(DetectedAnomaly.StatusRejected);
    }

    [Fact]
    public async Task Verification_NeedsBeforeAndAfterPhotos_AndReworkNeedsReason()
    {
        var technicianId = Guid.NewGuid();
        var technician = User(technicianId, UserRoles.Technician);
        await using var db = CreateContext(technician);
        var region = new Region { Id = Guid.NewGuid(), Code = "REWORK" };
        var tower = new Tower { Id = Guid.NewGuid(), RegionId = region.Id, TowerCode = "T-REWORK" };
        var anomaly = new DetectedAnomaly { Id = Guid.NewGuid(), TowerId = tower.Id };
        db.AddRange(region, tower, anomaly, new UserGeographicScope { UserId = technicianId, RegionId = region.Id });
        var ticket = new MaintenanceTicket
        {
            Id = Guid.NewGuid(), TicketCode = "TK-1", AnomalyId = anomaly.Id, ManagerId = Guid.NewGuid(),
            TechnicianId = technicianId, Status = TicketStatus.InProgress, Description = "Fix"
        };
        db.MaintenanceTickets.Add(ticket);
        db.MaintenanceProofs.Add(new MaintenanceProof { TicketId = ticket.Id, UploadedBy = technicianId, ProofType = MaintenanceProof.ProofTypeAfter, FileUrl = "after.jpg", TechnicianNotes = "" });
        await db.SaveChangesAsync();
        var technicianService = new MaintenanceTicketService(db, technician);

        var submitRequest = new UpdateTicketStatusRequest
        {
            Status = "PendingVerification",
            RootCause = "Sứ cách điện bị nứt rạn do phóng điện bề mặt lâu ngày",
            CorrectiveAction = "Thay thế chuỗi sứ cách điện mới đạt chuẩn kỹ thuật",
            ExecutionMethod = "PowerCut",
            ActualCompletedAt = DateTime.UtcNow
        };
        var onlyAfter = () => technicianService.UpdateTicketStatusAsync(ticket.Id, submitRequest);
        await onlyAfter.Should().ThrowAsync<BusinessRuleException>().WithMessage("*REPAIR_PROOF_BEFORE_AFTER_REQUIRED*");

        db.MaintenanceProofs.Add(new MaintenanceProof { TicketId = ticket.Id, UploadedBy = technicianId, ProofType = MaintenanceProof.ProofTypeBefore, FileUrl = "before.jpg", TechnicianNotes = "" });
        await db.SaveChangesAsync();
        (await technicianService.UpdateTicketStatusAsync(ticket.Id, submitRequest)).Status.Should().Be("PendingVerification");

        var admin = User(Guid.NewGuid(), UserRoles.SystemAdmin);
        var adminService = new MaintenanceTicketService(db, admin);
        var reworkWithoutReason = () => adminService.UpdateTicketStatusAsync(ticket.Id, "InProgress");
        await reworkWithoutReason.Should().ThrowAsync<BusinessRuleException>().WithMessage("*REWORK_REASON_REQUIRED*");

        (await adminService.UpdateTicketStatusAsync(ticket.Id, "InProgress", "Ảnh sau sửa bị mờ")).Status.Should().Be("InProgress");
        (await db.Notifications.SingleAsync(n => n.UserId == technicianId)).Body.Should().Contain("Ảnh sau sửa bị mờ");
    }
}
