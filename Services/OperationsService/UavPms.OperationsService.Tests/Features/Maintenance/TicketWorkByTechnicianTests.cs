using System;
using System.Threading.Tasks;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Moq;
using UavPms.OperationsService.Application.Common.Exceptions;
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
/// giao (hoặc SystemAdmin). Manager của vùng không làm thay, để người nghiệm thu không tự gửi rồi tự duyệt; Manager vẫn trả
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

    [Theory]
    [InlineData(UserRoles.Technician)]
    [InlineData(UserRoles.SystemAdmin)]
    public async Task AssignedTechnicianOrAdmin_DoesTheRepairWork(string role)
    {
        var s = await SeedAsync(TicketStatus.Assigned, withProofs: true);
        var caller = role == UserRoles.Technician ? s.TechnicianId : Guid.NewGuid();
        var service = s.As(caller, role);

        (await service.UpdateTicketStatusAsync(s.TicketId, "InProgress")).Status.Should().Be("InProgress");
        (await service.UpdateTicketStatusAsync(s.TicketId, "PendingVerification")).Status.Should().Be("PendingVerification");
    }

    [Fact]
    public async Task RegionManager_StillReturnsForReworkAndCloses()
    {
        var s = await SeedAsync(TicketStatus.PendingVerification, withProofs: true);
        var manager = s.As(s.ManagerId, UserRoles.Manager);

        (await manager.UpdateTicketStatusAsync(s.TicketId, "InProgress", "Ảnh sau sửa bị mờ")).Status.Should().Be("InProgress");
        (await s.As(s.TechnicianId, UserRoles.Technician).UpdateTicketStatusAsync(s.TicketId, "PendingVerification")).Status.Should().Be("PendingVerification");
        (await manager.UpdateTicketStatusAsync(s.TicketId, "Closed")).Status.Should().Be("Closed");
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

    private static async Task<Seeded> SeedAsync(TicketStatus status, bool withProofs = false)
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
        var tower = new Tower { Id = Guid.NewGuid(), RegionId = regionId, TowerCode = "T-WORK" };
        var mission = new Mission { Id = Guid.NewGuid(), MissionCode = "MS-WORK-1", Title = "Work", ManagerId = managerId, RegionId = regionId, Status = MissionStatus.Completed };
        var media = new InspectionMedia { Id = Guid.NewGuid(), MissionId = mission.Id, TowerId = tower.Id, MediaType = "Image", FileUrl = "defect.jpg", ValidationStatus = "PendingReview" };
        db.Missions.Add(mission);
        var category = new DefectCategory { Id = 79, CategoryCode = "BIRD_NEST", CategoryName = "Tổ chim", SeverityWeight = 2 };
        var anomaly = new DetectedAnomaly { Id = Guid.NewGuid(), MediaId = media.Id, TowerId = tower.Id, CategoryId = category.Id, BoundingBox = "{}", ValidationStatus = DetectedAnomaly.StatusConfirmed };
        var ticket = new MaintenanceTicket
        {
            Id = Guid.NewGuid(), TicketCode = "TK-WORK-1", AnomalyId = anomaly.Id, ManagerId = managerId,
            TechnicianId = technicianId, Status = status, Description = "Tổ chim"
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
