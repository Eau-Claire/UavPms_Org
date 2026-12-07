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
/// Regression tests cho BE-REQ-203 JUDGE B-01:
/// Phiếu bảo trì sinh từ báo lỗi hiện trường gắn Span (TowerId = null, MediaId = null, SpanId != null)
/// phải hiển thị trong GET /maintenance/tickets và cho phép Manager cùng vùng giao việc, chặn Manager ngoài vùng.
/// </summary>
[Collection(PostgresCollection.Name)]
public sealed class Be203SpanTicketScopeRegressionTests
{
    private readonly PostgresFixture _pg;

    public Be203SpanTicketScopeRegressionTests(PostgresFixture pg) => _pg = pg;

    [Fact]
    public async Task SpanFieldReportTicket_ListAndAssign_AllowedForRegionManager_DeniedForOtherRegion()
    {
        if (!_pg.Available) return;

        var tag = Guid.NewGuid().ToString("N")[..8];
        Guid managerAId, managerBId, techAId, reporterId, ticketId;

        await using (var db = _pg.CreateContext())
        {
            managerAId = await InsertUserAsync(db, $"ma-{tag}@it.test", UserRoles.Manager);
            managerBId = await InsertUserAsync(db, $"mb-{tag}@it.test", UserRoles.Manager);
            techAId = await InsertUserAsync(db, $"ta-{tag}@it.test", UserRoles.Technician);
            reporterId = await InsertUserAsync(db, $"ia-{tag}@it.test", UserRoles.Inspector);

            var regionA = new Region { Id = Guid.NewGuid(), Code = $"RA203-{tag}", Name = "Region A", Type = "Province" };
            var regionB = new Region { Id = Guid.NewGuid(), Code = $"RB203-{tag}", Name = "Region B", Type = "Province" };
            db.Regions.AddRange(regionA, regionB);

            var lineA = new TransmissionLine { Id = Guid.NewGuid(), RegionId = regionA.Id, LineCode = $"LA203-{tag}", Name = "Line A", VoltageKv = 110, IsActive = true };
            var t1 = new Tower { Id = Guid.NewGuid(), RegionId = regionA.Id, TowerCode = $"T1-{tag}", Geom = new Point(106.70, 10.77) { SRID = 4326 }, IsActive = true };
            var t2 = new Tower { Id = Guid.NewGuid(), RegionId = regionA.Id, TowerCode = $"T2-{tag}", Geom = new Point(106.71, 10.78) { SRID = 4326 }, IsActive = true };
            db.TransmissionLines.Add(lineA);
            db.Towers.AddRange(t1, t2);
            await db.SaveChangesAsync();

            t1.TransmissionLineId = lineA.Id;
            t1.SequenceOrder = 1;
            t2.TransmissionLineId = lineA.Id;
            t2.SequenceOrder = 2;

            var spanA = new Span
            {
                Id = Guid.NewGuid(),
                TransmissionLineId = lineA.Id,
                FromTowerId = t1.Id,
                ToTowerId = t2.Id,
                SpanCode = $"{lineA.LineCode}:{t1.TowerCode}-{t2.TowerCode}",
                SequenceOrder = 1,
                Geom = new LineString(new[] { new Coordinate(106.70, 10.77), new Coordinate(106.71, 10.78) }) { SRID = 4326 },
                LengthMeters = 1400,
                IsActive = true
            };
            var category = new DefectCategory { CategoryCode = $"C203-{tag}", CategoryName = "Other", Description = "", SeverityWeight = 0.6 };
            db.Spans.Add(spanA);
            db.DefectCategories.Add(category);
            db.UserGeographicScopes.AddRange(
                new UserGeographicScope { UserId = managerAId, RegionId = regionA.Id },
                new UserGeographicScope { UserId = managerBId, RegionId = regionB.Id },
                new UserGeographicScope { UserId = techAId, RegionId = regionA.Id });
            await db.SaveChangesAsync();

            var anomaly = new DetectedAnomaly
            {
                Id = Guid.NewGuid(),
                MediaId = null,
                TargetAssetType = "Span",
                TowerId = null,
                SpanId = spanA.Id,
                ReportedById = reporterId,
                CategoryId = category.Id,
                Severity = "Normal",
                Description = "Day chong set bi tuoc lop ma ngoai tai khoang cot nay",
                BoundingBox = "{}",
                ConfidenceScore = 0.6,
                ValidationStatus = "Confirmed",
                AnalystNotes = "Confirmed span field report"
            };
            var ticket = new MaintenanceTicket
            {
                Id = Guid.NewGuid(),
                TicketCode = $"TK-SP-{tag}",
                AnomalyId = anomaly.Id,
                ManagerId = managerAId,
                TechnicianId = null,
                Status = TicketStatus.Open,
                Priority = TicketPriority.High,
                Description = "Sua chua khoang cot"
            };
            db.DetectedAnomalies.Add(anomaly);
            db.MaintenanceTickets.Add(ticket);
            await db.SaveChangesAsync();
            ticketId = ticket.Id;
        }

        // Manager cùng vùng phải thấy phiếu và giao được việc
        await using (var db = _pg.CreateContext(Current(managerAId, UserRoles.Manager)))
        {
            var service = new MaintenanceTicketService(db, Current(managerAId, UserRoles.Manager));
            var list = await service.GetTicketsAsync(0, 50, null, null);
            list.Items.Select(i => i.Id).Should().Contain(ticketId);

            var assigned = await service.AssignTechnicianAsync(ticketId, new AssignTechnicianRequest { TechnicianId = techAId });
            assigned.TechnicianId.Should().Be(techAId);
            assigned.Status.Should().Be("Assigned");
        }

        // Manager khác vùng không thấy phiếu và bị chặn 403 khi thao tác
        await using (var db = _pg.CreateContext(Current(managerBId, UserRoles.Manager)))
        {
            var service = new MaintenanceTicketService(db, Current(managerBId, UserRoles.Manager));
            var list = await service.GetTicketsAsync(0, 50, null, null);
            list.Items.Select(i => i.Id).Should().NotContain(ticketId);

            var forbidden = () => service.AssignTechnicianAsync(ticketId, new AssignTechnicianRequest { TechnicianId = techAId });
            await forbidden.Should().ThrowAsync<ForbiddenException>().WithMessage("*TICKET_REGION_SCOPE_REQUIRED*");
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
