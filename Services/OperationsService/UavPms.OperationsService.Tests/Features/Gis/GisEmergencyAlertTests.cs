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
/// Mức khẩn trên bản đồ GIS là cờ isEmergency của từng sự cố theo AnomalySeverityRules.IsEmergency
/// (BE-REQ-210 Q1 Option A; BE-REQ-228 FR-008 bỏ lớp alerts[] riêng).
/// </summary>
public class GisEmergencyAlertTests
{
    [Fact]
    public async Task Anomalies_carry_emergency_flag_from_category_not_ticket_priority()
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
        await context.SaveChangesAsync();

        var repository = new GisRepository(context, new GeographicAccessFilter(context, user.Object));
        var response = await repository.GetInfrastructureAsync(new GisInfrastructureQuery(null), default);

        Assert.Null(typeof(GisInfrastructureResponse).GetProperty("Alerts"));
        var emergency = response.Anomalies.Single(a => a.AnomalyId == openEmergency.Id);
        Assert.True(emergency.IsEmergency);
        Assert.Equal("T-01", emergency.TowerCode);
        Assert.Equal(10.8, emergency.Latitude);
        Assert.Equal(106.7, emergency.Longitude);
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
