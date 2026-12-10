using System;
using System.Threading.Tasks;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Moq;
using UavPms.OperationsService.Application.Common.Exceptions;
using UavPms.OperationsService.Application.Features.Maintenance.DTOs;
using UavPms.OperationsService.Domain.Entities;
using UavPms.OperationsService.Domain.Enums;
using UavPms.OperationsService.Domain.Interfaces.Services;
using UavPms.OperationsService.Infrastructure.Persistence;
using UavPms.OperationsService.Infrastructure.Services;
using UavPms.Shared.Contracts.Constants;
using Xunit;

namespace UavPms.OperationsService.Tests.Features.Maintenance;

/// <summary>
/// Human Owner chốt 30/11: bắt đầu sửa (→ InProgress) và gửi nghiệm thu (→ PendingVerification) là việc của Technician được
/// giao. Manager và SystemAdmin không làm thay; Manager vẫn trả
/// làm lại và đóng phiếu.
/// </summary>
public class TicketWorkByTechnicianTests
{
    [Fact]
    public async Task RegionManager_CannotStartRepair()
    {
        var s = await SeedAsync(TicketStatus.Assigned);

        var act = () => s.As(s.ManagerId, UserRoles.Manager).UpdateTicketStatusAsync(s.TicketId, "InProgress");

        await act.Should().ThrowAsync<ForbiddenException>().WithMessage("*TICKET_WORK_REQUIRES_TECHNICIAN*");
        (await s.Db.MaintenanceTickets.SingleAsync(t => t.Id == s.TicketId)).Status.Should().Be(TicketStatus.Assigned);
    }

    [Fact]
    public async Task RegionManager_CannotSubmitForVerification()
    {
        var s = await SeedAsync(TicketStatus.InProgress, withProofs: true);

        var act = () => s.As(s.ManagerId, UserRoles.Manager).UpdateTicketStatusAsync(s.TicketId, "PendingVerification");

        await act.Should().ThrowAsync<ForbiddenException>().WithMessage("*TICKET_WORK_REQUIRES_TECHNICIAN*");
        (await s.Db.MaintenanceTickets.SingleAsync(t => t.Id == s.TicketId)).Status.Should().Be(TicketStatus.InProgress);
    }

    [Fact]
    public async Task AssignedTechnician_DoesTheRepairWork()
    {
        var s = await SeedAsync(TicketStatus.Assigned, withProofs: true);
        var service = s.As(s.TechnicianId, UserRoles.Technician);

        (await service.UpdateTicketStatusAsync(s.TicketId, "InProgress")).Status.Should().Be("InProgress");
        (await service.UpdateTicketStatusAsync(s.TicketId, new UpdateTicketStatusRequest
        {
            Status = "PendingVerification",
            RootCause = "Sứ cách điện bị nứt rạn do phóng điện bề mặt lâu ngày",
            CorrectiveAction = "Thay thế chuỗi sứ cách điện mới đạt chuẩn kỹ thuật",
            ExecutionMethod = "PowerCut",
            ActualCompletedAt = DateTime.UtcNow
        })).Status.Should().Be("PendingVerification");
    }

    [Fact]
    public async Task SystemAdmin_CannotStartRepair()
    {
        var s = await SeedAsync(TicketStatus.Assigned);
        var act = () => s.As(Guid.NewGuid(), UserRoles.SystemAdmin).UpdateTicketStatusAsync(s.TicketId, "InProgress");
        await act.Should().ThrowAsync<ForbiddenException>().WithMessage("*TICKET_WORK_REQUIRES_TECHNICIAN*");
    }

    [Fact]
    public async Task ActiveMissionTechnician_CanReadOpenUnassignedTicket_ButCannotRepairIt()
    {
        var s = await SeedAsync(TicketStatus.Open, withTechnician: false);
        var technician = s.As(s.TechnicianId, UserRoles.Technician);

        (await technician.GetMyTicketsAsync()).Should().ContainSingle(t => t.Id == s.TicketId);
        (await technician.GetTicketsAsync(0, 10, null, null)).Items.Should().ContainSingle(t => t.Id == s.TicketId);
        (await technician.GetTicketByIdAsync(s.TicketId)).Id.Should().Be(s.TicketId);
        var start = () => technician.UpdateTicketStatusAsync(s.TicketId, "InProgress");
        await start.Should().ThrowAsync<ForbiddenException>();

        var outsider = s.As(Guid.NewGuid(), UserRoles.Technician);
        (await outsider.GetMyTicketsAsync()).Should().BeEmpty();
        var read = () => outsider.GetTicketByIdAsync(s.TicketId);
        await read.Should().ThrowAsync<NotFoundException>();
    }

    [Fact]
    public async Task FR006_AssignedTechnicianWithoutRegion_CanReadButCannotStartOrUploadProof()
    {
        var s = await SeedAsync(TicketStatus.Assigned);
        var grant = await s.Db.UserGeographicScopes.SingleAsync(g => g.UserId == s.TechnicianId);
        s.Db.UserGeographicScopes.Remove(grant);
        await s.Db.SaveChangesAsync();
        var service = s.As(s.TechnicianId, UserRoles.Technician);

        (await service.GetTicketByIdAsync(s.TicketId)).Id.Should().Be(s.TicketId);
        var start = () => service.UpdateTicketStatusAsync(s.TicketId, "InProgress");
        await start.Should().ThrowAsync<ForbiddenException>();
        var upload = () => service.UploadProofAsync(s.TicketId, null!, null);
        await upload.Should().ThrowAsync<ForbiddenException>();
        (await s.Db.MaintenanceTickets.SingleAsync(t => t.Id == s.TicketId)).Status.Should().Be(TicketStatus.Assigned);
    }

    [Theory]
    [InlineData(UserRoles.Inspector)]
    [InlineData(UserRoles.Analyst)]
    public async Task FR006_RegionalReader_CanReadTicketAndCannotStartRepair(string role)
    {
        var s = await SeedAsync(TicketStatus.Assigned);
        var service = s.As(s.ManagerId, role);

        (await service.GetTicketsAsync(0, 10, null, null)).Items.Should().ContainSingle(t => t.Id == s.TicketId);
        (await service.GetTicketByIdAsync(s.TicketId)).Id.Should().Be(s.TicketId);
        var start = () => service.UpdateTicketStatusAsync(s.TicketId, "InProgress");
        await start.Should().ThrowAsync<ForbiddenException>();
    }

    [Fact]
    public async Task SystemAdmin_CannotUploadProof()
    {
        var s = await SeedAsync(TicketStatus.InProgress);
        var admin = s.As(Guid.NewGuid(), UserRoles.SystemAdmin);
        var proof = () => admin.UploadProofAsync(s.TicketId, null!, null);
        await proof.Should().ThrowAsync<ForbiddenException>();
    }

    [Fact]
    public async Task RegionManager_StillReturnsForReworkAndCloses()
    {
        var s = await SeedAsync(TicketStatus.PendingVerification, withProofs: true);
        var manager = s.As(s.ManagerId, UserRoles.Manager);

        (await manager.UpdateTicketStatusAsync(s.TicketId, "InProgress", "Ảnh sau sửa bị mờ")).Status.Should().Be("InProgress");
        (await s.As(s.TechnicianId, UserRoles.Technician).UpdateTicketStatusAsync(s.TicketId, new UpdateTicketStatusRequest
        {
            Status = "PendingVerification",
            RootCause = "Sứ cách điện bị nứt rạn do phóng điện bề mặt lâu ngày",
            CorrectiveAction = "Thay thế chuỗi sứ cách điện mới và chụp lại ảnh rõ nét",
            ExecutionMethod = "Hotline",
            ActualCompletedAt = DateTime.UtcNow
        })).Status.Should().Be("PendingVerification");
        (await manager.UpdateTicketStatusAsync(s.TicketId, new UpdateTicketStatusRequest
        {
            Status = "Closed",
            VerificationNotes = "Đã nghiệm thu đạt yêu cầu kỹ thuật"
        })).Status.Should().Be("Closed");
    }

    private sealed record Seeded(ApplicationDbContext Db, Guid TicketId, Guid ManagerId, Guid TechnicianId)
    {
        public MaintenanceTicketService As(Guid userId, string role)
        {
            var user = new Mock<ICurrentUserServices>();
            user.SetupGet(u => u.UserId).Returns(userId);
            user.SetupGet(u => u.IsAuthenticated).Returns(true);
            user.SetupGet(u => u.Roles).Returns(new[] { role });
            return new MaintenanceTicketService(Db, user.Object);
        }
    }

    private static async Task<Seeded> SeedAsync(TicketStatus status, bool withProofs = false, bool withTechnician = true)
    {
        var db = new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .ConfigureWarnings(w => w.Ignore(Microsoft.EntityFrameworkCore.Diagnostics.InMemoryEventId.TransactionIgnoredWarning))
            .Options, Mock.Of<ICurrentUserServices>());

        var managerId = Guid.NewGuid();
        var technicianId = Guid.NewGuid();
        var regionId = Guid.NewGuid();
        db.Users.AddRange(new User { Id = managerId, FullName = "Manager", Status = "Active" }, new User { Id = technicianId, FullName = "Technician", Status = "Active" });
        db.UserGeographicScopes.Add(new UserGeographicScope { Id = Guid.NewGuid(), UserId = managerId, RegionId = regionId });
        db.UserGeographicScopes.Add(new UserGeographicScope { Id = Guid.NewGuid(), UserId = technicianId, RegionId = regionId });
        var tower = new Tower { Id = Guid.NewGuid(), RegionId = regionId, TowerCode = "T-WORK" };
        var mission = new Mission { Id = Guid.NewGuid(), MissionCode = "MS-WORK-1", Title = "Work", ManagerId = managerId, RegionId = regionId, Status = MissionStatus.Completed };
        var media = new InspectionMedia { Id = Guid.NewGuid(), MissionId = mission.Id, TowerId = tower.Id, MediaType = "Image", FileUrl = "defect.jpg", ValidationStatus = "PendingReview" };
        db.Missions.Add(mission);
        db.MissionAssignments.Add(new MissionAssignment
        {
            Id = Guid.NewGuid(), MissionId = mission.Id, UserId = technicianId,
            AssignmentRole = MissionAssignment.TechnicianRole, Status = MissionAssignmentStatus.Active,
            AssignedById = managerId
        });
        var category = new DefectCategory { Id = 79, CategoryCode = "BIRD_NEST", CategoryName = "Tổ chim", SeverityWeight = 2 };
        var anomaly = new DetectedAnomaly { Id = Guid.NewGuid(), MediaId = media.Id, TowerId = tower.Id, CategoryId = category.Id, BoundingBox = "{}", ValidationStatus = DetectedAnomaly.StatusConfirmed };
        var ticket = new MaintenanceTicket
        {
            Id = Guid.NewGuid(), TicketCode = "TK-WORK-1", AnomalyId = anomaly.Id, ManagerId = managerId,
            TechnicianId = withTechnician ? technicianId : null, Status = status, Description = "Tổ chim"
        };
        db.AddRange(tower, media, category, anomaly, ticket);
        if (withProofs)
        {
            db.MaintenanceProofs.Add(new MaintenanceProof { TicketId = ticket.Id, UploadedBy = technicianId, ProofType = MaintenanceProof.ProofTypeBefore, FileUrl = "before.jpg", TechnicianNotes = "" });
            db.MaintenanceProofs.Add(new MaintenanceProof { TicketId = ticket.Id, UploadedBy = technicianId, ProofType = MaintenanceProof.ProofTypeAfter, FileUrl = "after.jpg", TechnicianNotes = "" });
        }
        await db.SaveChangesAsync();
        return new Seeded(db, ticket.Id, managerId, technicianId);
    }
}
