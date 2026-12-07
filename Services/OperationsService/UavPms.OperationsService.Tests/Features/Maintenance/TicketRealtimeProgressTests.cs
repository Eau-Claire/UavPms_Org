using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Moq;
using UavPms.OperationsService.Application.Common.Exceptions;
using UavPms.OperationsService.Domain.Entities;
using UavPms.OperationsService.Application.Features.Maintenance.DTOs;
using UavPms.OperationsService.Domain.Enums;
using UavPms.OperationsService.Domain.Interfaces.Services;
using UavPms.OperationsService.Infrastructure.Persistence;
using UavPms.OperationsService.Infrastructure.Services;
using UavPms.Shared.Contracts.Constants;
using UavPms.Shared.Contracts.Events;
using Xunit;

namespace UavPms.OperationsService.Tests.Features.Maintenance;

/// <summary>
/// P1-3: mỗi bước tiến độ phiếu bảo trì (bắt đầu sửa, tải minh chứng, gửi nghiệm thu, trả làm lại, đóng) ghi vào outbox
/// (cùng transaction với thay đổi) một MaintenanceTicketRealtimeEvent mang Manager + Technician của phiếu để màn chi tiết
/// tự cập nhật, và thông báo cho bên kia kèm NotificationPushEvent để chuông nhảy ngay không cần F5.
/// </summary>
public class TicketRealtimeProgressTests
{
    [Theory]
    [InlineData(TicketStatus.Open)]
    [InlineData(TicketStatus.Assigned)]
    [InlineData(TicketStatus.InProgress)]
    public async Task ManagerExtendsDueDate_EmitsRealtimeEvent(TicketStatus status)
    {
        var s = await SeedAsync(status);
        var dueDate = DateTime.UtcNow.AddDays(3);
        var result = await s.As(s.ManagerId, UserRoles.Manager).ExtendDueDateAsync(s.TicketId, dueDate);

        result.DueDate.Should().Be(dueDate);
        var evt = (await TicketEventsAsync(s)).Should().ContainSingle().Subject;
        evt.Type.Should().Be(MaintenanceTicketRealtimeEvent.DueDateChanged);
        evt.MissionId.Should().Be(s.MissionId);
    }

    [Fact]
    public async Task TechnicianLogsMaterial_SupersededByV3_ReturnsEndpointGoneWithoutRealtimeEvent()
    {
        var s = await SeedAsync(TicketStatus.InProgress);
        var act = () => s.As(s.TechnicianId, UserRoles.Technician).LogMaterialAsync(s.TicketId,
            new LogMaterialRequest { ComponentName = "Dây", Unit = "m", QuantityUsed = 1 });
        await act.Should().ThrowAsync<BusinessRuleException>().WithMessage("*ENDPOINT_GONE*");
        (await TicketEventsAsync(s)).Should().BeEmpty();
    }

    [Fact]
    public async Task TechnicianProgress_PushesBellToManager_AndTicketEventToBothParties()
    {
        var s = await SeedAsync(TicketStatus.Assigned);
        var technician = s.As(s.TechnicianId, UserRoles.Technician);

        await technician.UpdateTicketStatusAsync(s.TicketId, "InProgress");
        s.Db.MaintenanceProofs.Add(new MaintenanceProof { TicketId = s.TicketId, UploadedBy = s.TechnicianId, ProofType = MaintenanceProof.ProofTypeBefore, FileUrl = "before.jpg", TechnicianNotes = "" });
        await s.Db.SaveChangesAsync();
        await technician.UploadProofAsync(s.TicketId, Photo(), "xong", MaintenanceProof.ProofTypeAfter);
        await technician.UpdateTicketStatusAsync(s.TicketId, new UpdateTicketStatusRequest
        {
            Status = "PendingVerification",
            RootCause = "Sứ cách điện bị nứt rạn do phóng điện bề mặt lâu ngày",
            CorrectiveAction = "Thay thế chuỗi sứ cách điện mới đạt chuẩn kỹ thuật",
            ExecutionMethod = "PowerCut",
            ActualCompletedAt = DateTime.UtcNow
        });

        await AssertPushedAsync(s, s.ManagerId, "MAINTENANCE_STARTED", "MAINTENANCE_PENDING_VERIFICATION");
        var events = await TicketEventsAsync(s);
        events.Select(e => e.Type).Should().Equal(
            MaintenanceTicketRealtimeEvent.StatusChanged, MaintenanceTicketRealtimeEvent.ProofUploaded, MaintenanceTicketRealtimeEvent.StatusChanged);
        events.Select(e => e.Status).Should().Equal("InProgress", "InProgress", "PendingVerification");
        events.Should().OnlyContain(e => e.TicketId == s.TicketId && e.ManagerId == s.ManagerId
                                         && e.TechnicianId == s.TechnicianId && e.MissionId == s.MissionId);
    }

    [Fact]
    public async Task ManagerReworkAndClose_PushBellToTechnician_AndTicketEvents()
    {
        var s = await SeedAsync(TicketStatus.PendingVerification);
        var manager = s.As(s.ManagerId, UserRoles.Manager);

        await manager.UpdateTicketStatusAsync(s.TicketId, "InProgress", "Ảnh sau sửa bị mờ");
        await s.As(s.TechnicianId, UserRoles.Technician).UpdateTicketStatusAsync(s.TicketId, new UpdateTicketStatusRequest
        {
            Status = "PendingVerification",
            RootCause = "Sứ cách điện bị nứt rạn do phóng điện bề mặt lâu ngày",
            CorrectiveAction = "Thay thế chuỗi sứ cách điện mới và chụp lại ảnh rõ nét",
            ExecutionMethod = "Hotline",
            ActualCompletedAt = DateTime.UtcNow
        });
        await manager.CloseTicketAsync(s.TicketId, new CloseMaintenanceTicketRequest
        {
            VerificationNotes = "Đã nghiệm thu đạt yêu cầu kỹ thuật"
        });

        await AssertPushedAsync(s, s.TechnicianId, "MAINTENANCE_REWORK_REQUIRED", "MAINTENANCE_CLOSED");
        var events = await TicketEventsAsync(s);
        events.Select(e => e.Type).Should().Equal(
            MaintenanceTicketRealtimeEvent.StatusChanged, MaintenanceTicketRealtimeEvent.StatusChanged, MaintenanceTicketRealtimeEvent.Closed);
        events.Last().Status.Should().Be("Closed");
    }

    [Fact]
    public async Task AssigningTechnician_EmitsAssignedTicketEvent()
    {
        var s = await SeedAsync(TicketStatus.Open, withTechnician: false);

        await s.As(s.ManagerId, UserRoles.Manager).AssignTechnicianAsync(s.TicketId,
            new UavPms.OperationsService.Application.Features.Maintenance.DTOs.AssignTechnicianRequest { TechnicianId = s.TechnicianId });

        var evt = (await TicketEventsAsync(s)).Should().ContainSingle().Subject;
        evt.Type.Should().Be(MaintenanceTicketRealtimeEvent.Assigned);
        evt.Status.Should().Be("Assigned");
        evt.TechnicianId.Should().Be(s.TechnicianId);
    }

    // Mỗi thông báo của người nhận có đúng một NotificationPushEvent trỏ tới chính bản ghi đó (NotificationService không tạo bản thứ hai).
    private static async Task AssertPushedAsync(Seeded s, Guid recipient, params string[] types)
    {
        var notifications = await s.Db.Notifications.Where(n => n.UserId == recipient && n.ReferenceId == s.TicketId).ToListAsync();
        notifications.Select(n => n.Type).Should().BeEquivalentTo(types);
        notifications.Should().OnlyContain(n => n.ReferenceType == NotificationTypes.MaintenanceTicketReference);

        var pushes = (await s.Db.OutboxMessages.Where(m => m.MessageType == nameof(NotificationPushEvent)).ToListAsync())
            .Select(m => JsonSerializer.Deserialize<NotificationPushEvent>(m.Payload)!)
            .Where(p => p.UserId == recipient)
            .ToList();
        pushes.Select(p => p.NotificationId).Should().BeEquivalentTo(notifications.Select(n => n.Id));
    }

    private static async Task<List<MaintenanceTicketRealtimeEvent>> TicketEventsAsync(Seeded s) =>
        (await s.Db.OutboxMessages.Where(m => m.MessageType == nameof(MaintenanceTicketRealtimeEvent)).OrderBy(m => m.OccurredAt).ToListAsync())
        .Select(m => JsonSerializer.Deserialize<MaintenanceTicketRealtimeEvent>(m.Payload)!)
        .ToList();

    private static IFormFile Photo() =>
        new FormFile(new MemoryStream(new byte[] { 0xFF, 0xD8, 0xFF }), 0, 3, "file", "after.jpg")
        {
            Headers = new HeaderDictionary(), ContentType = "image/jpeg"
        };

    private sealed record Seeded(ApplicationDbContext Db, Guid TicketId, Guid MissionId, Guid ManagerId, Guid TechnicianId)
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

    private static async Task<Seeded> SeedAsync(TicketStatus status, bool withTechnician = true)
    {
        var db = new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .ConfigureWarnings(w => w.Ignore(Microsoft.EntityFrameworkCore.Diagnostics.InMemoryEventId.TransactionIgnoredWarning))
            .Options, Mock.Of<ICurrentUserServices>());

        var managerId = Guid.NewGuid();
        var technicianId = Guid.NewGuid();
        var regionId = Guid.NewGuid();
        db.Users.AddRange(new User { Id = managerId, FullName = "Manager", Status = "Active" }, new User { Id = technicianId, FullName = "Technician", Status = "Active" });
        db.Roles.Add(new Role { Id = 901, RoleName = UserRoles.Technician });
        db.UserRoles.Add(new UserRole { UserId = technicianId, RoleId = 901 });
        db.UserGeographicScopes.Add(new UserGeographicScope { Id = Guid.NewGuid(), UserId = managerId, RegionId = regionId });
        // Technician chỉ được giao phiếu trong vùng của mình (rà 03/12).
        db.UserGeographicScopes.Add(new UserGeographicScope { Id = Guid.NewGuid(), UserId = technicianId, RegionId = regionId });
        var tower = new Tower { Id = Guid.NewGuid(), RegionId = regionId, TowerCode = "T-RT" };
        var mission = new Mission { Id = Guid.NewGuid(), MissionCode = "MS-RT-1", Title = "Realtime", ManagerId = managerId, RegionId = regionId, Status = MissionStatus.Completed };
        var media = new InspectionMedia { Id = Guid.NewGuid(), MissionId = mission.Id, TowerId = tower.Id, MediaType = "Image", FileUrl = "defect.jpg", ValidationStatus = "PendingReview" };
        var category = new DefectCategory { Id = 80, CategoryCode = "BIRD_NEST", CategoryName = "Tổ chim", SeverityWeight = 2 };
        var anomaly = new DetectedAnomaly { Id = Guid.NewGuid(), MediaId = media.Id, TowerId = tower.Id, CategoryId = category.Id, BoundingBox = "{}", ValidationStatus = DetectedAnomaly.StatusConfirmed };
        var ticket = new MaintenanceTicket
        {
            Id = Guid.NewGuid(), TicketCode = "TK-RT-1", AnomalyId = anomaly.Id, ManagerId = managerId,
            TechnicianId = withTechnician ? technicianId : null, Status = status, Description = "Tổ chim"
        };
        db.AddRange(mission, tower, media, category, anomaly, ticket);
        if (status == TicketStatus.PendingVerification)
        {
            db.MaintenanceProofs.AddRange(
                new MaintenanceProof { TicketId = ticket.Id, UploadedBy = technicianId, ProofType = MaintenanceProof.ProofTypeBefore, FileUrl = "before.jpg", TechnicianNotes = "" },
                new MaintenanceProof { TicketId = ticket.Id, UploadedBy = technicianId, ProofType = MaintenanceProof.ProofTypeAfter, FileUrl = "after.jpg", TechnicianNotes = "" });
        }
        await db.SaveChangesAsync();
        return new Seeded(db, ticket.Id, mission.Id, managerId, technicianId);
    }
}
