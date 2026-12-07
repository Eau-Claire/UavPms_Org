using Microsoft.EntityFrameworkCore;
using Moq;
using NetTopologySuite.Geometries;
using UavPms.OperationsService.Application.Features.Gis.Infrastructure;
using UavPms.OperationsService.Domain.Entities;
using UavPms.OperationsService.Domain.Enums;
using UavPms.OperationsService.Domain.Interfaces.Services;
using UavPms.OperationsService.Infrastructure.Authorization;
using UavPms.OperationsService.Infrastructure.Persistence;
using UavPms.OperationsService.Infrastructure.Repositories;

namespace UavPms.OperationsService.Tests.Features.Gis;

/// <summary>
/// "Cảnh báo khẩn cấp" trên bản đồ GIS là sự cố mở có isEmergency == true theo AnomalySeverityRules.IsEmergency
/// (BE-REQ-210 Q1 Option A: bỏ SeverityWeight >= 4, bỏ HasEmergencyTicket, và không đọc bảng EmergencyAlert legacy).
/// </summary>
public class GisEmergencyAlertTests
{
    [Fact]
    public async Task Alerts_are_open_emergency_anomalies_not_legacy_alert_rows()
    {
        var user = new Mock<ICurrentUserServices>();
        user.SetupGet(u => u.UserId).Returns(Guid.NewGuid());
        user.SetupGet(u => u.IsAuthenticated).Returns(true);
        user.SetupGet(u => u.Roles).Returns(new[] { "Manager" });
        await using var context = new ApplicationDbContext(
            new DbContextOptionsBuilder<ApplicationDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options, user.Object);

        var region = new Region { Id = Guid.NewGuid(), Code = "R1", Name = "Region 1" };
        var tower = new Tower { Id = Guid.NewGuid(), RegionId = region.Id, TowerCode = "T-01", Geom = new Point(106.7, 10.8) { SRID = 4326 } };
        var emergencyClass = new DefectCategory { Id = 1, CategoryCode = "BROKEN", CategoryName = "Đứt sợi dây dẫn", SeverityWeight = 0.9, IsEmergencyClass = true };
        var normalClass = new DefectCategory { Id = 2, CategoryCode = "NEST", CategoryName = "Tổ chim", SeverityWeight = 0.6, IsEmergencyClass = false };
        context.AddRange(region, tower, emergencyClass, normalClass);
        context.UserGeographicScopes.Add(new UserGeographicScope { UserId = user.Object.UserId, RegionId = region.Id });

        var openEmergency = Anomaly(tower.Id, emergencyClass.Id, DetectedAnomaly.StatusInReview);
        var resolvedEmergency = Anomaly(tower.Id, emergencyClass.Id, DetectedAnomaly.StatusResolved);
        var rejectedEmergency = Anomaly(tower.Id, emergencyClass.Id, DetectedAnomaly.StatusRejected);
        var normal = Anomaly(tower.Id, normalClass.Id, DetectedAnomaly.StatusConfirmed);
        var normalWithEmergencyTicket = Anomaly(tower.Id, normalClass.Id, DetectedAnomaly.StatusConfirmed);
        context.DetectedAnomalies.AddRange(openEmergency, resolvedEmergency, rejectedEmergency, normal, normalWithEmergencyTicket);
        context.MaintenanceTickets.Add(new MaintenanceTicket
        {
            Id = Guid.NewGuid(), TicketCode = "MT-1", AnomalyId = normalWithEmergencyTicket.Id, Priority = TicketPriority.Emergency
        });
        // Dòng legacy còn Open trỏ vào sự cố đã xử lý xong không được hiện thành cảnh báo.
        context.EmergencyAlerts.Add(new EmergencyAlert { Id = Guid.NewGuid(), AnomalyId = resolvedEmergency.Id, Priority = "Critical", Status = "Open" });
        await context.SaveChangesAsync();

        var repository = new GisRepository(context, new GeographicAccessFilter(context, user.Object));
        var response = await repository.GetInfrastructureAsync(new GisInfrastructureQuery(null), default);

        // BE-REQ-210 Q1 Option A: chỉ lỗi mở có isEmergency=true vào alerts[] (bỏ HasEmergencyTicket).
        Assert.Equal(
            new[] { openEmergency.Id },
            response.Alerts.Select(a => a.AnomalyId));
        var alert = response.Alerts.Single(a => a.AnomalyId == openEmergency.Id);
        Assert.True(alert.IsEmergency);
        Assert.Equal("Emergency", alert.Priority);
        Assert.Equal("Đứt sợi dây dẫn", alert.Title);
        Assert.Equal("T-01", alert.TowerCode);
        Assert.Equal(10.8, alert.Latitude);
        Assert.Equal(106.7, alert.Longitude);
        Assert.False(response.Anomalies.Single(a => a.AnomalyId == normalWithEmergencyTicket.Id).IsEmergency);
    }

    private static DetectedAnomaly Anomaly(Guid towerId, int categoryId, string status) => new()
    {
        Id = Guid.NewGuid(),
        MediaId = Guid.NewGuid(),
        TowerId = towerId,
        CategoryId = categoryId,
        BoundingBox = "{}",
        ValidationStatus = status,
    };
}
