using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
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
using UavPms.Shared.Contracts.Events;
using Xunit;

namespace UavPms.OperationsService.Tests.Features.Maintenance;

/// <summary>
/// Mỗi phiếu chỉ một Technician: giao lại cho người khác thì người cũ mất quyền ngay, được báo trong app và nhận
/// sự kiện realtime để màn của họ tải lại; người mới nhận thông báo "phiếu mới".
/// </summary>
public class TicketReassignTechnicianTests
{
    [Fact]
    public async Task Reassign_NotifiesBothTechnicians_AndEventCarriesPrevious()
    {
        var s = await SeedAsync(TicketStatus.Assigned);

        await s.As(s.ManagerId, UserRoles.Manager).AssignTechnicianAsync(s.TicketId, new AssignTechnicianRequest { TechnicianId = s.SecondTechId });

        (await TypesFor(s, s.SecondTechId)).Should().Equal(NotificationTypes.MaintenanceAssigned);
        (await TypesFor(s, s.FirstTechId)).Should().Equal(NotificationTypes.MaintenanceUnassigned);
        var unassigned = await s.Db.Notifications.SingleAsync(n => n.UserId == s.FirstTechId);
        (await PushesAsync(s)).Should().Contain(p => p.NotificationId == unassigned.Id && p.UserId == s.FirstTechId);

        var evt = (await TicketEventsAsync(s)).Should().ContainSingle().Subject;
        evt.Type.Should().Be(MaintenanceTicketRealtimeEvent.Assigned);
        evt.TechnicianId.Should().Be(s.SecondTechId);
        evt.PreviousTechnicianId.Should().Be(s.FirstTechId);
    }

    [Fact]
    public async Task Reassign_PreviousTechnicianLosesAccess_NewTechnicianCanWork()
    {
        var s = await SeedAsync(TicketStatus.Assigned);
        await s.As(s.ManagerId, UserRoles.Manager).AssignTechnicianAsync(s.TicketId, new AssignTechnicianRequest { TechnicianId = s.SecondTechId });
        var previous = s.As(s.FirstTechId, UserRoles.Technician);

        await previous.Invoking(p => p.GetTicketByIdAsync(s.TicketId)).Should().ThrowAsync<ForbiddenException>();
        await previous.Invoking(p => p.UpdateTicketStatusAsync(s.TicketId, "InProgress")).Should().ThrowAsync<ForbiddenException>();
        (await previous.GetMyTicketsAsync()).Should().BeEmpty();

        var started = await s.As(s.SecondTechId, UserRoles.Technician).UpdateTicketStatusAsync(s.TicketId, "InProgress");
        started.Status.Should().Be("InProgress");
    }

    [Fact]
    public async Task ReassignSameTechnician_DoesNotRepeatNotification()
    {
        var s = await SeedAsync(TicketStatus.Assigned);

        await s.As(s.ManagerId, UserRoles.Manager).AssignTechnicianAsync(s.TicketId,
            new AssignTechnicianRequest { TechnicianId = s.FirstTechId, DueDate = DateTime.UtcNow.AddDays(2) });

        (await s.Db.Notifications.CountAsync()).Should().Be(0);
        (await TicketEventsAsync(s)).Should().ContainSingle().Which.PreviousTechnicianId.Should().BeNull();
    }

    [Fact]
    public async Task FirstAssignment_HasNoPreviousTechnician()
    {
        var s = await SeedAsync(TicketStatus.Open, assigned: false);

        await s.As(s.ManagerId, UserRoles.Manager).AssignTechnicianAsync(s.TicketId, new AssignTechnicianRequest { TechnicianId = s.FirstTechId });

        (await TypesFor(s, s.FirstTechId)).Should().Equal(NotificationTypes.MaintenanceAssigned);
        (await TicketEventsAsync(s)).Should().ContainSingle().Which.PreviousTechnicianId.Should().BeNull();
    }

    [Fact]
    public async Task Reassign_AfterWorkStarted_IsRejected()
    {
        var s = await SeedAsync(TicketStatus.InProgress);

        var act = () => s.As(s.ManagerId, UserRoles.Manager).AssignTechnicianAsync(s.TicketId, new AssignTechnicianRequest { TechnicianId = s.SecondTechId });

        (await act.Should().ThrowAsync<BusinessRuleException>()).Which.Message.Should().Contain("Only Open or Assigned");
    }

    [Fact]
    public async Task Picker_CountsTheNewlyAssignedTicket()
    {
        var s = await SeedAsync(TicketStatus.Assigned);
        var manager = s.As(s.ManagerId, UserRoles.Manager);

        await manager.AssignTechnicianAsync(s.TicketId, new AssignTechnicianRequest { TechnicianId = s.SecondTechId });
        var picker = await manager.GetTechniciansAsync(s.TicketId);

        picker.Single(t => t.Id == s.SecondTechId).ActiveTicketCount.Should().Be(1);
        picker.Single(t => t.Id == s.FirstTechId).ActiveTicketCount.Should().Be(0);
    }

    private static Task<List<string>> TypesFor(Seeded s, Guid userId) =>
        s.Db.Notifications.Where(n => n.UserId == userId).Select(n => n.Type).ToListAsync();

    private static async Task<List<NotificationPushEvent>> PushesAsync(Seeded s) =>
        (await s.Db.OutboxMessages.Where(m => m.MessageType == nameof(NotificationPushEvent)).ToListAsync())
        .Select(m => JsonSerializer.Deserialize<NotificationPushEvent>(m.Payload)!)
        .ToList();

    private static async Task<List<MaintenanceTicketRealtimeEvent>> TicketEventsAsync(Seeded s) =>
        (await s.Db.OutboxMessages.Where(m => m.MessageType == nameof(MaintenanceTicketRealtimeEvent)).ToListAsync())
        .Select(m => JsonSerializer.Deserialize<MaintenanceTicketRealtimeEvent>(m.Payload)!)
        .ToList();

    private sealed record Seeded(ApplicationDbContext Db, Guid TicketId, Guid ManagerId, Guid FirstTechId, Guid SecondTechId)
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

    private static async Task<Seeded> SeedAsync(TicketStatus status, bool assigned = true)
    {
        var db = new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .ConfigureWarnings(w => w.Ignore(Microsoft.EntityFrameworkCore.Diagnostics.InMemoryEventId.TransactionIgnoredWarning))
            .Options, Mock.Of<ICurrentUserServices>());

        var managerId = Guid.NewGuid();
        var firstTechId = Guid.NewGuid();
        var secondTechId = Guid.NewGuid();
        var regionId = Guid.NewGuid();
        db.Users.AddRange(
            new User { Id = managerId, FullName = "Manager", Status = "Active" },
            new User { Id = firstTechId, FullName = "Khánh", Status = "Active" },
            new User { Id = secondTechId, FullName = "An", Status = "Active" });
        db.Roles.Add(new Role { Id = 902, RoleName = UserRoles.Technician });
        db.UserRoles.AddRange(new UserRole { UserId = firstTechId, RoleId = 902 }, new UserRole { UserId = secondTechId, RoleId = 902 });
        foreach (var userId in new[] { managerId, firstTechId, secondTechId })
        {
            db.UserGeographicScopes.Add(new UserGeographicScope { Id = Guid.NewGuid(), UserId = userId, RegionId = regionId });
        }

        var tower = new Tower { Id = Guid.NewGuid(), RegionId = regionId, TowerCode = "T-RA" };
        var mission = new Mission { Id = Guid.NewGuid(), MissionCode = "MS-RA-1", Title = "Reassign", ManagerId = managerId, RegionId = regionId, Status = MissionStatus.Completed };
        var media = new InspectionMedia { Id = Guid.NewGuid(), MissionId = mission.Id, TowerId = tower.Id, MediaType = "Image", FileUrl = "defect.jpg", ValidationStatus = "PendingReview" };
        var category = new DefectCategory { Id = 81, CategoryCode = "BROKEN_WIRE", CategoryName = "Đứt sợi dây dẫn", SeverityWeight = 3 };
        var anomaly = new DetectedAnomaly { Id = Guid.NewGuid(), MediaId = media.Id, TowerId = tower.Id, CategoryId = category.Id, BoundingBox = "{}", ValidationStatus = DetectedAnomaly.StatusConfirmed };
        var ticket = new MaintenanceTicket
        {
            Id = Guid.NewGuid(), TicketCode = "TK-RA-1", AnomalyId = anomaly.Id, ManagerId = managerId,
            TechnicianId = assigned ? firstTechId : null, Status = status, Description = "Đứt sợi dây dẫn"
        };
        db.AddRange(mission, tower, media, category, anomaly, ticket);
        await db.SaveChangesAsync();
        return new Seeded(db, ticket.Id, managerId, firstTechId, secondTechId);
    }
}
