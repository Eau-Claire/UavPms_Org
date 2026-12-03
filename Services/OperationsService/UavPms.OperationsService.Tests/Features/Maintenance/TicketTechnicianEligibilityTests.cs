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
/// Rà 03/12 (Human Owner chốt sửa): giao hoặc tạo phiếu bảo trì chỉ cho Technician còn hoạt động và có vùng của phiếu
/// (vùng của cột bị lỗi), cùng luật đã áp cho phân công nhiệm vụ. Trước đây chỉ kiểm tra role Technician.
/// </summary>
public class TicketTechnicianEligibilityTests
{
    [Fact]
    public async Task Assign_ActiveTechnicianInTicketRegion_Succeeds()
    {
        var s = await SeedAsync();
        var technicianId = await AddTechnicianAsync(s, "Active", inRegion: true);

        var dto = await s.Manager().AssignTechnicianAsync(s.TicketId, new AssignTechnicianRequest { TechnicianId = technicianId });

        dto.Status.Should().Be("Assigned");
    }

    [Theory]
    [InlineData("Suspended", true, "TECHNICIAN_INACTIVE")]
    [InlineData("Active", false, "TECHNICIAN_OUTSIDE_TICKET_REGION")]
    public async Task Assign_IneligibleTechnician_IsRejected(string status, bool inRegion, string code)
    {
        var s = await SeedAsync();
        var technicianId = await AddTechnicianAsync(s, status, inRegion);

        var act = () => s.Manager().AssignTechnicianAsync(s.TicketId, new AssignTechnicianRequest { TechnicianId = technicianId });

        (await act.Should().ThrowAsync<BusinessRuleException>()).Which.Code.Should().Be(code);
        var ticket = await s.Db.MaintenanceTickets.AsNoTracking().SingleAsync(t => t.Id == s.TicketId);
        ticket.TechnicianId.Should().BeNull();
        ticket.Status.Should().Be(TicketStatus.Open);
    }

    [Fact]
    public async Task CreateManually_WithTechnicianOutsideRegion_IsRejected()
    {
        var s = await SeedAsync();
        var technicianId = await AddTechnicianAsync(s, "Active", inRegion: false);

        var act = () => s.Manager().CreateTicketAsync(new CreateMaintenanceTicketRequest
        {
            AnomalyId = s.SecondAnomalyId, TechnicianId = technicianId, Priority = "High", Description = "Thay sứ"
        });

        (await act.Should().ThrowAsync<BusinessRuleException>()).Which.Code.Should().Be("TECHNICIAN_OUTSIDE_TICKET_REGION");
    }

    private sealed record Seeded(ApplicationDbContext Db, Guid TicketId, Guid SecondAnomalyId, Guid ManagerId, Guid RegionId)
    {
        public MaintenanceTicketService Manager()
        {
            var user = new Mock<ICurrentUserServices>();
            user.SetupGet(u => u.UserId).Returns(ManagerId);
            user.SetupGet(u => u.IsAuthenticated).Returns(true);
            user.SetupGet(u => u.Roles).Returns(new[] { UserRoles.Manager });
            return new MaintenanceTicketService(Db, user.Object);
        }
    }

    private static async Task<Guid> AddTechnicianAsync(Seeded s, string status, bool inRegion)
    {
        var technicianId = Guid.NewGuid();
        s.Db.Users.Add(new User { Id = technicianId, FullName = "Technician", Status = status });
        s.Db.UserRoles.Add(new UserRole { UserId = technicianId, RoleId = 901 });
        if (inRegion)
            s.Db.UserGeographicScopes.Add(new UserGeographicScope { Id = Guid.NewGuid(), UserId = technicianId, RegionId = s.RegionId });
        await s.Db.SaveChangesAsync();
        return technicianId;
    }

    private static async Task<Seeded> SeedAsync()
    {
        var db = new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .ConfigureWarnings(w => w.Ignore(Microsoft.EntityFrameworkCore.Diagnostics.InMemoryEventId.TransactionIgnoredWarning))
            .Options, Mock.Of<ICurrentUserServices>());

        var managerId = Guid.NewGuid();
        var regionId = Guid.NewGuid();
        db.Users.Add(new User { Id = managerId, FullName = "Manager", Status = "Active" });
        db.Roles.Add(new Role { Id = 901, RoleName = UserRoles.Technician });
        db.UserGeographicScopes.Add(new UserGeographicScope { Id = Guid.NewGuid(), UserId = managerId, RegionId = regionId });
        var tower = new Tower { Id = Guid.NewGuid(), RegionId = regionId, TowerCode = "T-EL" };
        var mission = new Mission { Id = Guid.NewGuid(), MissionCode = "MS-EL-1", Title = "Eligibility", ManagerId = managerId, RegionId = regionId, Status = MissionStatus.Completed };
        var media = new InspectionMedia { Id = Guid.NewGuid(), MissionId = mission.Id, TowerId = tower.Id, MediaType = "Image", FileUrl = "defect.jpg", ValidationStatus = "PendingReview" };
        var category = new DefectCategory { Id = 81, CategoryCode = "BROKEN_INSULATOR", CategoryName = "Sứ vỡ", SeverityWeight = 3 };
        var anomaly = new DetectedAnomaly { Id = Guid.NewGuid(), MediaId = media.Id, TowerId = tower.Id, CategoryId = category.Id, BoundingBox = "{}", ValidationStatus = DetectedAnomaly.StatusConfirmed };
        var second = new DetectedAnomaly { Id = Guid.NewGuid(), MediaId = media.Id, TowerId = tower.Id, CategoryId = category.Id, BoundingBox = "{}", ValidationStatus = DetectedAnomaly.StatusConfirmed };
        var ticket = new MaintenanceTicket { Id = Guid.NewGuid(), TicketCode = "TKT-EL-1", AnomalyId = anomaly.Id, ManagerId = managerId, Status = TicketStatus.Open, Description = "Sứ vỡ" };
        db.AddRange(mission, tower, media, category, anomaly, second, ticket);
        await db.SaveChangesAsync();
        return new Seeded(db, ticket.Id, second.Id, managerId, regionId);
    }
}
