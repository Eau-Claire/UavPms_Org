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
/// Hủy phiếu bảo trì: chỉ Manager/SystemAdmin, bắt buộc lý do, chỉ khi chưa bắt đầu sửa (Open / Assigned),
/// ghi audit và báo Technician + Manager phụ trách trong app; mỗi defect chỉ một phiếu đang mở.
/// </summary>
public class TicketCancelTests
{
    [Theory]
    [InlineData(TicketStatus.Open)]
    [InlineData(TicketStatus.Assigned)]
    public async Task Manager_CanCancelTicketNotStarted(TicketStatus status)
    {
        var s = await SeedAsync(status);

        var result = await s.As(s.ManagerId, UserRoles.Manager).UpdateTicketStatusAsync(s.TicketId, "Cancelled", "Defect báo nhầm");

        result.Status.Should().Be("Cancelled");
    }

    [Theory]
    [InlineData(TicketStatus.InProgress)]
    [InlineData(TicketStatus.PendingVerification)]
    public async Task StartedTicket_CannotBeCancelled(TicketStatus status)
    {
        var s = await SeedAsync(status);

        var act = () => s.As(s.ManagerId, UserRoles.Manager).UpdateTicketStatusAsync(s.TicketId, "Cancelled", "Defect báo nhầm");

        (await act.Should().ThrowAsync<BusinessRuleException>()).Which.Code.Should().Be("TICKET_CANCEL_NOT_ALLOWED");
        (await s.Db.Notifications.AnyAsync()).Should().BeFalse();
        (await s.Db.AuditLogs.AnyAsync(a => a.ActionType == "TicketCancelled")).Should().BeFalse();
    }

    [Theory]
    [InlineData(null)]
    [InlineData("   ")]
    public async Task Cancel_WithoutReason_IsRejected(string? reason)
    {
        var s = await SeedAsync(TicketStatus.Assigned);

        var act = () => s.As(s.ManagerId, UserRoles.Manager).UpdateTicketStatusAsync(s.TicketId, "Cancelled", reason);

        (await act.Should().ThrowAsync<BusinessRuleException>()).Which.Message.Should().Contain("reason");
        (await s.Db.MaintenanceTickets.SingleAsync()).Status.Should().Be(TicketStatus.Assigned);
    }

    [Fact]
    public async Task Cancel_WithTooLongReason_IsRejected()
    {
        var s = await SeedAsync(TicketStatus.Assigned);

        var act = () => s.As(s.ManagerId, UserRoles.Manager).UpdateTicketStatusAsync(s.TicketId, "Cancelled", new string('x', 501));

        await act.Should().ThrowAsync<BusinessRuleException>();
    }

    [Fact]
    public async Task Technician_CannotCancel()
    {
        var s = await SeedAsync(TicketStatus.Assigned);

        var act = () => s.As(s.TechnicianId, UserRoles.Technician).UpdateTicketStatusAsync(s.TicketId, "Cancelled", "Không làm nữa");

        await act.Should().ThrowAsync<ForbiddenException>().WithMessage("*TICKET_CANCEL_REQUIRES_MANAGER*");
    }

    [Fact]
    public async Task Cancel_WritesAuditWithReason()
    {
        var s = await SeedAsync(TicketStatus.Assigned);

        await s.As(s.ManagerId, UserRoles.Manager).UpdateTicketStatusAsync(s.TicketId, "Cancelled", "Cột đã được đơn vị khác sửa");

        var audit = await s.Db.AuditLogs.SingleAsync(a => a.ActionType == "TicketCancelled");
        audit.RecordId.Should().Be(s.TicketId);
        audit.UserId.Should().Be(s.ManagerId);
        audit.OldValues.Should().Contain("Assigned");
        using var newValues = JsonDocument.Parse(audit.NewValues!);
        newValues.RootElement.GetProperty("Reason").GetString().Should().Be("Cột đã được đơn vị khác sửa");
    }

    [Fact]
    public async Task ManagerCancels_TechnicianIsNotified_ManagerIsNot()
    {
        var s = await SeedAsync(TicketStatus.Assigned);

        await s.As(s.ManagerId, UserRoles.Manager).UpdateTicketStatusAsync(s.TicketId, "Cancelled", "Defect báo nhầm");

        var notification = (await s.Db.Notifications.Where(n => n.Type == NotificationTypes.MaintenanceCancelled).ToListAsync())
            .Should().ContainSingle().Subject;
        notification.UserId.Should().Be(s.TechnicianId);
        notification.Body.Should().Contain("Defect báo nhầm");
        (await PushesAsync(s)).Should().ContainSingle(p => p.NotificationId == notification.Id);
        NotificationTypes.SendsEmail(NotificationTypes.MaintenanceCancelled).Should().BeFalse();
    }

    [Fact]
    public async Task AdminCancels_TechnicianAndTicketManagerAreNotified()
    {
        var s = await SeedAsync(TicketStatus.Assigned);

        await s.As(Guid.NewGuid(), UserRoles.SystemAdmin).UpdateTicketStatusAsync(s.TicketId, "Cancelled", "Trùng phiếu");

        var recipients = await s.Db.Notifications.Where(n => n.Type == NotificationTypes.MaintenanceCancelled).Select(n => n.UserId).ToListAsync();
        recipients.Should().BeEquivalentTo(new[] { s.TechnicianId, s.ManagerId });
    }

    [Fact]
    public async Task CancelledTicket_IsTerminal()
    {
        var s = await SeedAsync(TicketStatus.Assigned);
        var manager = s.As(s.ManagerId, UserRoles.Manager);
        await manager.UpdateTicketStatusAsync(s.TicketId, "Cancelled", "Defect báo nhầm");

        var again = () => manager.UpdateTicketStatusAsync(s.TicketId, "Cancelled", "Lần nữa");

        await again.Should().ThrowAsync<BusinessRuleException>();
    }

    [Fact]
    public async Task CreateTicket_WhileDefectHasOpenTicket_IsConflict()
    {
        var s = await SeedAsync(TicketStatus.InProgress);

        var act = () => s.As(s.ManagerId, UserRoles.Manager).CreateTicketAsync(NewTicketRequest(s));

        (await act.Should().ThrowAsync<BusinessRuleException>()).Which.Code.Should().Be(ConflictErrorCodes.TicketAlreadyOpen);
        ConflictErrorCodes.IsConflict(ConflictErrorCodes.TicketAlreadyOpen).Should().BeTrue();
    }

    [Fact]
    public async Task CreateTicket_AfterCancel_IsAllowed()
    {
        var s = await SeedAsync(TicketStatus.Assigned);
        var manager = s.As(s.ManagerId, UserRoles.Manager);
        await manager.UpdateTicketStatusAsync(s.TicketId, "Cancelled", "Giao nhầm người");

        var created = await manager.CreateTicketAsync(NewTicketRequest(s));

        created.Status.Should().Be("Assigned");
        (await s.Db.MaintenanceTickets.CountAsync(t => t.AnomalyId == s.AnomalyId)).Should().Be(2);
    }

    private static CreateMaintenanceTicketRequest NewTicketRequest(Seeded s) => new()
    {
        AnomalyId = s.AnomalyId, TechnicianId = s.TechnicianId, Priority = "High", Description = "Sửa lại tổ chim"
    };

    private static async Task<List<NotificationPushEvent>> PushesAsync(Seeded s) =>
        (await s.Db.OutboxMessages.Where(m => m.MessageType == nameof(NotificationPushEvent)).ToListAsync())
        .Select(m => JsonSerializer.Deserialize<NotificationPushEvent>(m.Payload)!)
        .ToList();

    private sealed record Seeded(ApplicationDbContext Db, Guid TicketId, Guid AnomalyId, Guid ManagerId, Guid TechnicianId)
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

    private static async Task<Seeded> SeedAsync(TicketStatus status)
    {
        var db = new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .ConfigureWarnings(w => w.Ignore(Microsoft.EntityFrameworkCore.Diagnostics.InMemoryEventId.TransactionIgnoredWarning))
            .Options, Mock.Of<ICurrentUserServices>());

        var managerId = Guid.NewGuid();
        var technicianId = Guid.NewGuid();
        var regionId = Guid.NewGuid();
        db.Users.AddRange(new User { Id = managerId, FullName = "Manager", Status = "Active" }, new User { Id = technicianId, FullName = "Technician", Status = "Active" });
        db.Roles.Add(new Role { Id = 903, RoleName = UserRoles.Technician });
        db.UserRoles.Add(new UserRole { UserId = technicianId, RoleId = 903 });
        db.UserGeographicScopes.Add(new UserGeographicScope { Id = Guid.NewGuid(), UserId = managerId, RegionId = regionId });
        db.UserGeographicScopes.Add(new UserGeographicScope { Id = Guid.NewGuid(), UserId = technicianId, RegionId = regionId });
        var tower = new Tower { Id = Guid.NewGuid(), RegionId = regionId, TowerCode = "T-CX" };
        var mission = new Mission { Id = Guid.NewGuid(), MissionCode = "MS-CX-1", Title = "Cancel", ManagerId = managerId, RegionId = regionId, Status = MissionStatus.Completed };
        var media = new InspectionMedia { Id = Guid.NewGuid(), MissionId = mission.Id, TowerId = tower.Id, MediaType = "Image", FileUrl = "defect.jpg", ValidationStatus = "PendingReview" };
        var category = new DefectCategory { Id = 82, CategoryCode = "BIRD_NEST", CategoryName = "Tổ chim", SeverityWeight = 2 };
        var anomaly = new DetectedAnomaly { Id = Guid.NewGuid(), MediaId = media.Id, TowerId = tower.Id, CategoryId = category.Id, BoundingBox = "{}", ValidationStatus = DetectedAnomaly.StatusConfirmed };
        var ticket = new MaintenanceTicket
        {
            Id = Guid.NewGuid(), TicketCode = "TK-CX-1", AnomalyId = anomaly.Id, ManagerId = managerId,
            TechnicianId = status == TicketStatus.Open ? null : technicianId, Status = status, Description = "Tổ chim"
        };
        db.AddRange(mission, tower, media, category, anomaly, ticket);
        await db.SaveChangesAsync();
        return new Seeded(db, ticket.Id, anomaly.Id, managerId, technicianId);
    }
}
