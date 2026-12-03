using System;
using System.Linq;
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
/// Rà 03/12 (Human Owner chốt): danh sách chọn Technician khi giao phiếu (GET /maintenance/tickets/technicians) chỉ gồm
/// người giao được. Không truyền phiếu: SystemAdmin thấy mọi Technician còn hoạt động, Manager chỉ thấy Technician cùng
/// vùng với mình. Truyền ticketId: chỉ Technician có vùng của phiếu (cùng luật khi giao), Manager ngoài vùng phiếu bị chặn.
/// </summary>
public class TechnicianPickerScopeTests
{
    [Fact]
    public async Task Manager_SeesOnlyActiveTechniciansOfOwnRegions()
    {
        var s = await SeedAsync();

        var list = await s.As(s.ManagerA, UserRoles.Manager).GetTechniciansAsync(null);

        list.Select(t => t.Id).Should().BeEquivalentTo(new[] { s.TechA });
    }

    [Fact]
    public async Task Admin_SeesAllActiveTechnicians()
    {
        var s = await SeedAsync();

        var list = await s.As(Guid.NewGuid(), UserRoles.SystemAdmin).GetTechniciansAsync(null);

        list.Select(t => t.Id).Should().BeEquivalentTo(new[] { s.TechA, s.TechB });
    }

    [Fact]
    public async Task WithTicket_OnlyTechniciansOfTheTicketRegion()
    {
        var s = await SeedAsync();

        var list = await s.As(Guid.NewGuid(), UserRoles.SystemAdmin).GetTechniciansAsync(s.TicketInB);

        list.Select(t => t.Id).Should().BeEquivalentTo(new[] { s.TechB });
    }

    [Fact]
    public async Task Manager_CannotListForTicketOutsideOwnRegion()
    {
        var s = await SeedAsync();

        var act = () => s.As(s.ManagerA, UserRoles.Manager).GetTechniciansAsync(s.TicketInB);

        await act.Should().ThrowAsync<ForbiddenException>();
    }

    private sealed record Seeded(ApplicationDbContext Db, Guid ManagerA, Guid TechA, Guid TechB, Guid TicketInB)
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

    private static async Task<Seeded> SeedAsync()
    {
        var db = new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options, Mock.Of<ICurrentUserServices>());
        var regionA = Guid.NewGuid();
        var regionB = Guid.NewGuid();
        var managerA = Guid.NewGuid();
        var techA = Guid.NewGuid();
        var techB = Guid.NewGuid();
        var suspendedA = Guid.NewGuid();
        db.Roles.Add(new Role { Id = 902, RoleName = UserRoles.Technician });
        db.Users.AddRange(
            new User { Id = managerA, FullName = "Manager A", Status = "Active" },
            new User { Id = techA, FullName = "Tech A", Status = "Active" },
            new User { Id = techB, FullName = "Tech B", Status = "Active" },
            new User { Id = suspendedA, FullName = "Tech A (khóa)", Status = "Suspended" });
        foreach (var id in new[] { techA, techB, suspendedA })
            db.UserRoles.Add(new UserRole { UserId = id, RoleId = 902 });
        db.UserGeographicScopes.AddRange(
            new UserGeographicScope { Id = Guid.NewGuid(), UserId = managerA, RegionId = regionA },
            new UserGeographicScope { Id = Guid.NewGuid(), UserId = techA, RegionId = regionA },
            new UserGeographicScope { Id = Guid.NewGuid(), UserId = suspendedA, RegionId = regionA },
            new UserGeographicScope { Id = Guid.NewGuid(), UserId = techB, RegionId = regionB });

        var tower = new Tower { Id = Guid.NewGuid(), RegionId = regionB, TowerCode = "T-B" };
        var mission = new Mission { Id = Guid.NewGuid(), MissionCode = "MS-B", Title = "B", ManagerId = Guid.NewGuid(), RegionId = regionB, Status = MissionStatus.Completed };
        var media = new InspectionMedia { Id = Guid.NewGuid(), MissionId = mission.Id, TowerId = tower.Id, MediaType = "Image", FileUrl = "b.jpg", ValidationStatus = "PendingReview" };
        var category = new DefectCategory { Id = 82, CategoryCode = "BIRD_NEST", CategoryName = "Tổ chim", SeverityWeight = 2 };
        var anomaly = new DetectedAnomaly { Id = Guid.NewGuid(), MediaId = media.Id, TowerId = tower.Id, CategoryId = category.Id, BoundingBox = "{}", ValidationStatus = DetectedAnomaly.StatusConfirmed };
        var ticket = new MaintenanceTicket { Id = Guid.NewGuid(), TicketCode = "TKT-B-1", AnomalyId = anomaly.Id, ManagerId = mission.ManagerId, Status = TicketStatus.Open, Description = "Tổ chim" };
        db.AddRange(tower, mission, media, category, anomaly, ticket);
        await db.SaveChangesAsync();
        return new Seeded(db, managerA, techA, techB, ticket.Id);
    }
}
