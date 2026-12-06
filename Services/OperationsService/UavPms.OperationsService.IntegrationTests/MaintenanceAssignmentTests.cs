using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Moq;
using NetTopologySuite.Geometries;
using UavPms.OperationsService.Application.Common.Exceptions;
using UavPms.OperationsService.Application.Features.Maintenance.DTOs;
using UavPms.OperationsService.Domain.Entities;
using UavPms.OperationsService.Domain.Enums;
using UavPms.OperationsService.Domain.Interfaces.Services;
using UavPms.OperationsService.Infrastructure.Persistence;
using UavPms.OperationsService.Infrastructure.Services;
using UavPms.Shared.Contracts.Constants;

namespace UavPms.OperationsService.IntegrationTests;

/// <summary>
/// Tickets created when an analyst confirms an anomaly have no technician, so MF04 needs
/// PUT /maintenance/tickets/{id}/assign and GET /maintenance/tickets/technicians before repair can start.
/// </summary>
[Collection(PostgresCollection.Name)]
public class MaintenanceAssignmentTests
{
    private readonly PostgresFixture _pg;

    public MaintenanceAssignmentTests(PostgresFixture pg) => _pg = pg;

    [Fact]
    public async Task AssignTechnician_OpenTicketWithoutTechnician_AssignsListsAndNotifies()
    {
        if (!_pg.Available) return;

        var tag = Guid.NewGuid().ToString("N")[..8];
        Guid managerId, technicianId, inspectorId, ticketId;
        await using (var db = _pg.CreateContext())
        {
            managerId = await InsertUserAsync(db, $"m-{tag}@it.test", "Manager");
            technicianId = await InsertUserAsync(db, $"t-{tag}@it.test", "Technician");
            inspectorId = await InsertUserAsync(db, $"i-{tag}@it.test", "Inspector");
            ticketId = await SeedUnassignedTicketAsync(db, tag, managerId, technicianId);
        }

        var current = new Mock<ICurrentUserServices>();
        current.SetupGet(u => u.UserId).Returns(managerId);
        current.SetupGet(u => u.IsAuthenticated).Returns(true);
        current.SetupGet(u => u.Roles).Returns(new[] { UserRoles.Manager });

        await using (var db = _pg.CreateContext(current.Object))
        {
            var service = new MaintenanceTicketService(db, current.Object);

            var technicians = await service.GetTechniciansAsync(ticketId);
            technicians.Should().Contain(t => t.Id == technicianId && t.ActiveTicketCount == 0);
            technicians.Should().NotContain(t => t.Id == inspectorId);

            var notTechnician = () => service.AssignTechnicianAsync(ticketId, new AssignTechnicianRequest { TechnicianId = inspectorId });
            await notTechnician.Should().ThrowAsync<BusinessRuleException>();

            var dto = await service.AssignTechnicianAsync(ticketId, new AssignTechnicianRequest { TechnicianId = technicianId, DueDate = DateTime.UtcNow.AddDays(3) });
            dto.TechnicianId.Should().Be(technicianId);
            dto.AssignedAt.Should().NotBeNull();

            (await service.GetTechniciansAsync(ticketId)).Single(t => t.Id == technicianId).ActiveTicketCount.Should().Be(1);

            // Bắt đầu sửa là việc của Technician được giao; Manager không làm thay (Human Owner chốt 30/11).
            var managerStarts = () => service.UpdateTicketStatusAsync(ticketId, "InProgress");
            await managerStarts.Should().ThrowAsync<ForbiddenException>().WithMessage("TICKET_WORK_REQUIRES_TECHNICIAN*");
        }

        await using (var db = _pg.CreateContext(current.Object))
        {
            var technicianUser = new Mock<ICurrentUserServices>();
            technicianUser.SetupGet(u => u.UserId).Returns(technicianId);
            technicianUser.SetupGet(u => u.IsAuthenticated).Returns(true);
            technicianUser.SetupGet(u => u.Roles).Returns(new[] { UserRoles.Technician });
            (await new MaintenanceTicketService(db, technicianUser.Object).UpdateTicketStatusAsync(ticketId, "InProgress")).Status.Should().Be("InProgress");
        }

        await using (var db = _pg.CreateContext(current.Object))
        {
            var reassign = () => new MaintenanceTicketService(db, current.Object).AssignTechnicianAsync(ticketId, new AssignTechnicianRequest { TechnicianId = technicianId });
            await reassign.Should().ThrowAsync<BusinessRuleException>().WithMessage("TICKET_NOT_OPEN*");
        }

        await using (var db = _pg.CreateContext())
        {
            (await db.Notifications.CountAsync(n => n.UserId == technicianId && n.Type == "MAINTENANCE_ASSIGNED" && n.ReferenceId == ticketId))
                .Should().Be(1);
        }
    }

    [Fact]
    public async Task Close_RequiresManagerAndPendingVerification_AndLocksTheTicket()
    {
        if (!_pg.Available) return;

        var tag = Guid.NewGuid().ToString("N")[..8];
        Guid managerId, technicianId, ticketId;
        await using (var db = _pg.CreateContext())
        {
            managerId = await InsertUserAsync(db, $"m-{tag}@it.test", "Manager");
            technicianId = await InsertUserAsync(db, $"t-{tag}@it.test", "Technician");
            ticketId = await SeedUnassignedTicketAsync(db, tag, managerId, technicianId);
            var ticket = await db.MaintenanceTickets.SingleAsync(t => t.Id == ticketId);
            ticket.TechnicianId = technicianId;
            ticket.Status = TicketStatus.InProgress;
            // FR-014: gửi nghiệm thu cần đủ ảnh trước và sau khi sửa.
            db.MaintenanceProofs.Add(new MaintenanceProof { TicketId = ticketId, UploadedBy = technicianId, ProofType = MaintenanceProof.ProofTypeBefore, FileUrl = "uav-media/before.jpg", TechnicianNotes = "" });
            db.MaintenanceProofs.Add(new MaintenanceProof { TicketId = ticketId, UploadedBy = technicianId, FileUrl = "uav-media/proof.jpg", TechnicianNotes = "" });
            await db.SaveChangesAsync();
        }

        await using (var db = _pg.CreateContext(Current(managerId, UserRoles.Manager)))
        {
            var close = () => new MaintenanceTicketService(db, Current(managerId, UserRoles.Manager)).CloseTicketAsync(ticketId);
            await close.Should().ThrowAsync<BusinessRuleException>().WithMessage("TICKET_NOT_PENDING_VERIFICATION*");
        }

        await using (var db = _pg.CreateContext(Current(technicianId, UserRoles.Technician)))
        {
            var technician = new MaintenanceTicketService(db, Current(technicianId, UserRoles.Technician));
            (await technician.UpdateTicketStatusAsync(ticketId, new UpdateTicketStatusRequest
            {
                Status = "PendingVerification",
                RootCause = "Sứ cách điện bị nứt rạn do phóng điện bề mặt lâu ngày",
                CorrectiveAction = "Thay thế chuỗi sứ cách điện mới đạt chuẩn kỹ thuật",
                ExecutionMethod = "PowerCut",
                ActualCompletedAt = DateTime.UtcNow
            })).Status.Should().Be("PendingVerification");

            var selfClose = () => technician.UpdateTicketStatusAsync(ticketId, "Closed");
            await selfClose.Should().ThrowAsync<ForbiddenException>().WithMessage("TICKET_CLOSE_REQUIRES_MANAGER*");
        }

        await using (var db = _pg.CreateContext(Current(managerId, UserRoles.Manager)))
        {
            var manager = new MaintenanceTicketService(db, Current(managerId, UserRoles.Manager));
            (await manager.UpdateTicketStatusAsync(ticketId, new UpdateTicketStatusRequest
            {
                Status = "Closed",
                VerificationNotes = "Đã nghiệm thu đạt yêu cầu kỹ thuật"
            })).Status.Should().Be("Closed");

            // Khai báo vật tư đã ngừng nhận mới ở V3 (410 ENDPOINT_GONE, supersede FR-014).
            var technician = new MaintenanceTicketService(db, Current(technicianId, UserRoles.Technician));
            var lateMaterial = () => technician.LogMaterialAsync(ticketId, new LogMaterialRequest { ComponentName = "Insulator", Unit = "pcs", QuantityUsed = 1 });
            await lateMaterial.Should().ThrowAsync<BusinessRuleException>().WithMessage("*ENDPOINT_GONE*");
            var managerMaterial = () => manager.LogMaterialAsync(ticketId, new LogMaterialRequest { ComponentName = "Insulator", Unit = "pcs", QuantityUsed = 1 });
            await managerMaterial.Should().ThrowAsync<BusinessRuleException>().WithMessage("*ENDPOINT_GONE*");

            var list = await manager.GetTicketsAsync(0, 50, "Closed", null);
            var row = list.Items.Single(t => t.Id == ticketId);
            row.TowerId.Should().NotBeNull();
            row.Technician.Should().NotBeNull();
        }

        await using (var db = _pg.CreateContext())
        {
            var anomalyId = (await db.MaintenanceTickets.SingleAsync(t => t.Id == ticketId)).AnomalyId;
            (await db.DetectedAnomalies.SingleAsync(a => a.Id == anomalyId)).ValidationStatus.Should().Be("Resolved");
        }
    }

    [Fact]
    public async Task ListTickets_Search_MatchesTicketTowerOrTechnician_InSql()
    {
        if (!_pg.Available) return;

        var tag = Guid.NewGuid().ToString("N")[..8];
        Guid managerId, technicianId, ticketId;
        await using (var db = _pg.CreateContext())
        {
            managerId = await InsertUserAsync(db, $"m-{tag}@it.test", "Manager");
            technicianId = await InsertUserAsync(db, $"t-{tag}@it.test", "Technician");
            ticketId = await SeedUnassignedTicketAsync(db, tag, managerId, technicianId);
            var ticket = await db.MaintenanceTickets.SingleAsync(t => t.Id == ticketId);
            ticket.TechnicianId = technicianId;
            ticket.Status = TicketStatus.Assigned;
            await db.SaveChangesAsync();
        }

        await using (var db = _pg.CreateContext(Current(managerId, UserRoles.Manager)))
        {
            var manager = new MaintenanceTicketService(db, Current(managerId, UserRoles.Manager));

            foreach (var term in new[] { $"tk-{tag}", $"T-{tag.ToUpperInvariant()}", "it USER" })
            {
                var page = await manager.GetTicketsAsync(0, 50, null, null, term);
                page.Items.Select(t => t.Id).Should().Contain(ticketId, $"search '{term}'");
            }

            var noMatch = await manager.GetTicketsAsync(0, 50, null, null, $"no-such-{tag}");
            noMatch.Items.Should().BeEmpty();
            noMatch.TotalCount.Should().Be(0);
        }
    }

    private static ICurrentUserServices Current(Guid userId, string role)
    {
        var current = new Mock<ICurrentUserServices>();
        current.SetupGet(u => u.UserId).Returns(userId);
        current.SetupGet(u => u.IsAuthenticated).Returns(true);
        current.SetupGet(u => u.Roles).Returns(new[] { role });
        return current.Object;
    }

    private static async Task<Guid> SeedUnassignedTicketAsync(ApplicationDbContext db, string tag, Guid managerId, Guid technicianId)
    {
        var region = new Region { Id = Guid.NewGuid(), Code = $"R-{tag}", Name = "Region", Type = "Province" };
        var tower = new Tower { Id = Guid.NewGuid(), RegionId = region.Id, TowerCode = $"T-{tag}", Geom = new Point(105.85, 21.03) { SRID = 4326 } };
        var mission = new Mission { Id = Guid.NewGuid(), MissionCode = $"M-{tag}", Title = "Mission", ManagerId = managerId, Status = MissionStatus.InProgress, RegionId = region.Id };
        var category = new DefectCategory { CategoryCode = $"C-{tag}", CategoryName = "Insulator crack", Description = "", SeverityWeight = 1 };
        db.AddRange(region, tower, mission, category);
        // Manager thao tác phiếu vì có vùng của phiếu, không phải vì đứng tên phụ trách (FR-001).
        db.UserGeographicScopes.Add(new UserGeographicScope { UserId = managerId, RegionId = region.Id });
        // Technician chỉ được liệt kê / giao phiếu trong vùng của mình (rà 03/12).
        db.UserGeographicScopes.Add(new UserGeographicScope { UserId = technicianId, RegionId = region.Id });
        await db.SaveChangesAsync();

        var media = new InspectionMedia { Id = Guid.NewGuid(), MissionId = mission.Id, TowerId = tower.Id, MediaType = "Image", ValidationStatus = "PendingReview", FileUrl = "uav-media/it.jpg", CapturedAt = DateTime.UtcNow };
        var run = new AIAnalysisRun { Id = Guid.NewGuid(), MediaId = media.Id, ExecutionLocation = AIAnalysisRun.Cloud, ModelName = "MockAI", Status = AIAnalysisStatus.Completed };
        var anomaly = new DetectedAnomaly { Id = Guid.NewGuid(), MediaId = media.Id, AnalysisRunId = run.Id, CategoryId = category.Id, TowerId = tower.Id, BoundingBox = "{}", ConfidenceScore = 0.9, ValidationStatus = "Confirmed", AnalystNotes = "" };
        var ticket = new MaintenanceTicket { Id = Guid.NewGuid(), TicketCode = $"TK-{tag}", AnomalyId = anomaly.Id, ManagerId = managerId, Status = TicketStatus.Open, Description = "Fix" };
        db.AddRange(media, run, anomaly, ticket);
        await db.SaveChangesAsync();
        return ticket.Id;
    }

    /// <summary>Users carry PasswordHash, which only IdentityService maps, so they are inserted in SQL.</summary>
    private static async Task<Guid> InsertUserAsync(ApplicationDbContext db, string email, string role)
    {
        var userId = Guid.NewGuid();
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO "Users" ("Id", "FullName", "Email", "Phone", "Status", "IsEmailVerified", "PasswordHash", "CreatedAt", "IsDeleted")
            VALUES ({userId}, 'IT user', {email}, '', 'Active', true, 'x', now(), false)
            """);
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO "Roles" ("RoleName", "Description") VALUES ({role}, '') ON CONFLICT ("RoleName") DO NOTHING
            """);
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO "UserRoles" ("UserId", "RoleId", "AssignedAt")
            SELECT {userId}, "Id", now() FROM "Roles" WHERE "RoleName" = {role}
            """);
        return userId;
    }
}
