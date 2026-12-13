using System;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Moq;
using NetTopologySuite.Geometries;
using UavPms.OperationsService.Application.Common.Interfaces;
using UavPms.OperationsService.Application.Features.Projects.DTOs;
using UavPms.OperationsService.Domain.Entities;
using UavPms.OperationsService.Domain.Interfaces.Services;
using UavPms.OperationsService.Infrastructure.Authorization;
using UavPms.OperationsService.Infrastructure.Persistence;
using UavPms.OperationsService.Infrastructure.Services;
using UavPms.Shared.Contracts.Constants;
using Xunit;

namespace UavPms.OperationsService.Tests.Features.AuditLogs;

public sealed class AuditLogJsonbDefaultsTests
{
    [Fact]
    public void NewAuditLog_ShouldDefaultOldAndNewValuesToValidJsonObject()
    {
        var log = new AuditLog();

        var oldAction = () => JsonDocument.Parse(log.OldValues).Dispose();
        var newAction = () => JsonDocument.Parse(log.NewValues).Dispose();

        oldAction.Should().NotThrow("cột jsonb OldValues không được nhận chuỗi rỗng");
        newAction.Should().NotThrow("cột jsonb NewValues không được nhận chuỗi rỗng");
        log.OldValues.Should().Be("{}");
        log.NewValues.Should().Be("{}");
    }

    [Fact]
    public async Task CreateProject_ShouldWriteValidJsonbAuditLogs()
    {
        var userId = Guid.NewGuid();
        var cityId = Guid.NewGuid();
        var wardId = Guid.NewGuid();

        var current = new Mock<ICurrentUserServices>();
        current.Setup(x => x.IsAuthenticated).Returns(true);
        current.Setup(x => x.UserId).Returns(userId);
        current.Setup(x => x.Roles).Returns([UserRoles.SystemAdmin]);
        current.Setup(x => x.IpAddress).Returns("127.0.0.1");
        current.Setup(x => x.UserAgent).Returns("xUnit");

        var scopeAuthorizer = new Mock<IRegionScopeAuthorizer>();
        scopeAuthorizer
            .Setup(x => x.EnsureRegionGrantedAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);

        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;

        await using var db = new ApplicationDbContext(options, current.Object);
        db.Users.Add(new User
        {
            Id = userId,
            Email = "manager@uavpms.test",
            FullName = "Manager Test",
            Status = "Active"
        });
        db.Regions.AddRange(
            new Region
            {
                Id = cityId,
                Code = "HCM",
                Name = "TP. Hồ Chí Minh",
                Type = RegionTypes.City,
                IsActive = true,
                Geom = new Point(106.70, 10.77) { SRID = 4326 }
            },
            new Region
            {
                Id = wardId,
                Code = "HCM-Q1-BN",
                Name = "Phường Bến Nghé, Quận 1",
                Type = RegionTypes.Ward,
                ParentId = cityId,
                IsActive = true,
                Geom = new Point(106.701, 10.781) { SRID = 4326 }
            });
        // BE-REQ-226: tạo dự án bắt buộc có tuyến cùng vùng.
        var lineId = Guid.NewGuid();
        db.TransmissionLines.Add(new TransmissionLine { Id = lineId, RegionId = wardId, LineCode = "LN-JSONB-01", Name = "Tuyến jsonb" });
        await db.SaveChangesAsync();
        db.AuditLogs.RemoveRange(db.AuditLogs);
        await db.SaveChangesAsync();

        var service = new InspectionProjectService(
            db,
            current.Object,
            new GeographicAccessFilter(db, current.Object),
            scopeAuthorizer.Object);

        await service.CreateAsync(new CreateInspectionProjectRequest(
            "PRJ-JSONB-01",
            "Đợt kiểm tra jsonb",
            null,
            wardId,
            DateTime.UtcNow.AddDays(1),
            DateTime.UtcNow.AddDays(3),
            [lineId]), CancellationToken.None);

        var projectCreatedLogs = await db.AuditLogs
            .Where(l => l.TableName == "InspectionProjects" && l.ActionType == "PROJECT_CREATED")
            .ToListAsync();

        projectCreatedLogs.Should().ContainSingle();
        var log = projectCreatedLogs[0];
        var oldParse = () => JsonDocument.Parse(log.OldValues).Dispose();
        var newParse = () => JsonDocument.Parse(log.NewValues).Dispose();
        oldParse.Should().NotThrow();
        newParse.Should().NotThrow();
        log.OldValues.Should().Be("{}");
        log.NewValues.Should().Contain("PRJ-JSONB-01");
    }
}
