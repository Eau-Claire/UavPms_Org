using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Moq;
using NetTopologySuite.Geometries;
using UavPms.AIInspectionService.Application.Common.Exceptions;
using UavPms.AIInspectionService.Application.Features.Anomalies;
using UavPms.AIInspectionService.Domain.Entities;
using UavPms.AIInspectionService.Domain.Interfaces.Services;
using UavPms.AIInspectionService.Infrastructure.Persistence;
using UavPms.AIInspectionService.Infrastructure.Repositories;
using Xunit;
using UavPms.AIInspectionService.Tests.Common;

namespace UavPms.AIInspectionService.Tests.Features.AIAnalysis;

public class AnomalyTowerTests
{
    // Hoan Kiem, Ha Noi. 1e-3 deg of latitude ≈ 111 m; of longitude ≈ 104 m at this latitude.
    private const double Lat = 21.0285;
    private const double Lng = 105.8542;

    private static Point P(double lat, double lng) => new(lng, lat) { SRID = 4326 };

    private static ApplicationDbContext CreateContext()
    {
        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        return new ApplicationDbContext(options, Mock.Of<ICurrentUserServices>());
    }

    private static async Task<(DetectedAnomaly Anomaly, InspectionMedia Media)> SeedAnomalyAsync(
        ApplicationDbContext db, Point? anomalyLocation, Point? captureLocation, string status = "Pending")
    {
        // GetByIdWithDetailAsync includes the required Category navigation.
        var category = new DefectCategory { Id = 7, CategoryCode = "CI", CategoryName = "Corroded insulator" };
        var media = new InspectionMedia { Id = Guid.NewGuid(), MissionId = Guid.NewGuid(), FileUrl = "/v.mp4", MediaType = "Video", CaptureLocation = captureLocation };
        var anomaly = new DetectedAnomaly { Id = Guid.NewGuid(), MediaId = media.Id, CategoryId = category.Id, Location = anomalyLocation, ValidationStatus = status, BoundingBox = "{}" };
        db.DefectCategories.Add(category);
        db.InspectionMedia.Add(media);
        db.DetectedAnomalies.Add(anomaly);
        await db.SaveChangesAsync();
        return (anomaly, media);
    }

    private static Tower NewTower(string code, double lat, double lng) =>
        new() { Id = Guid.NewGuid(), RegionId = Guid.NewGuid(), TowerCode = code, Geom = P(lat, lng) };

    [Fact]
    public async Task Suggestions_ReturnTowersWithinRadius_ClosestFirst()
    {
        await using var db = CreateContext();
        var near = NewTower("NEAR", Lat + 0.0005, Lng);        // ~56 m north
        var mid = NewTower("MID", Lat, Lng + 0.0024);          // ~250 m east
        var far = NewTower("FAR", Lat + 0.02, Lng);            // ~2.2 km
        db.Towers.AddRange(far, mid, near);
        var (anomaly, _) = await SeedAnomalyAsync(db, P(Lat, Lng), null);
        anomaly.TowerId = mid.Id;
        await db.SaveChangesAsync();

        var result = await new GetAnomalyTowerSuggestionsQueryHandler(new AnomalyRepository(db), new GenericRepository<Tower>(db), AccessPolicyStub.AllowAll())
            .Handle(new GetAnomalyTowerSuggestionsQuery(anomaly.Id, RadiusMeters: 300), CancellationToken.None);

        result.Source.Should().Be("Anomaly");
        result.CurrentTowerId.Should().Be(mid.Id);
        result.Towers.Select(t => t.TowerCode).Should().Equal("NEAR", "MID");
        result.Towers[0].DistanceMeters.Should().BeApproximately(55.6, 1.0);
        result.Towers[1].DistanceMeters.Should().BeApproximately(249.3, 2.0);
        result.Towers.Single(t => t.TowerCode == "MID").IsCurrent.Should().BeTrue();
    }

    [Fact]
    public async Task Suggestions_FallBackToMediaCaptureLocation_AndRespectLimit()
    {
        await using var db = CreateContext();
        db.Towers.AddRange(NewTower("A", Lat + 0.0001, Lng), NewTower("B", Lat + 0.0002, Lng), NewTower("C", Lat + 0.0003, Lng));
        var (anomaly, _) = await SeedAnomalyAsync(db, null, P(Lat, Lng));

        var result = await new GetAnomalyTowerSuggestionsQueryHandler(new AnomalyRepository(db), new GenericRepository<Tower>(db), AccessPolicyStub.AllowAll())
            .Handle(new GetAnomalyTowerSuggestionsQuery(anomaly.Id, Limit: 2), CancellationToken.None);

        result.Source.Should().Be("Media");
        result.Towers.Select(t => t.TowerCode).Should().Equal("A", "B");
    }

    [Fact]
    public async Task Suggestions_WithoutAnyLocation_ThrowLocationUnknown()
    {
        await using var db = CreateContext();
        var (anomaly, _) = await SeedAnomalyAsync(db, null, null);

        var act = () => new GetAnomalyTowerSuggestionsQueryHandler(new AnomalyRepository(db), new GenericRepository<Tower>(db), AccessPolicyStub.AllowAll())
            .Handle(new GetAnomalyTowerSuggestionsQuery(anomaly.Id), CancellationToken.None);

        (await act.Should().ThrowAsync<BusinessRuleException>()).Which.Code.Should().Be("LOCATION_UNKNOWN");
    }

    [Fact]
    public async Task Assign_SetsTowerOnPendingAnomaly()
    {
        await using var db = CreateContext();
        var tower = NewTower("T-1", Lat, Lng);
        db.Towers.Add(tower);
        var (anomaly, _) = await SeedAnomalyAsync(db, null, null);

        var result = await new AssignAnomalyTowerCommandHandler(new AnomalyRepository(db), new GenericRepository<Tower>(db), new UnitOfWork(db), AccessPolicyStub.AllowAll())
            .Handle(new AssignAnomalyTowerCommand(anomaly.Id, tower.Id), CancellationToken.None);

        result.Should().Be(new AnomalyTowerAssignmentDto(anomaly.Id, tower.Id, "T-1", "Pending", Lat, Lng));
        db.ChangeTracker.Clear();
        (await db.DetectedAnomalies.SingleAsync(a => a.Id == anomaly.Id)).TowerId.Should().Be(tower.Id);
    }

    private static Task<AnomalyTowerAssignmentDto> AssignAsync(ApplicationDbContext db, Guid anomalyId, Guid towerId) =>
        new AssignAnomalyTowerCommandHandler(new AnomalyRepository(db), new GenericRepository<Tower>(db), new UnitOfWork(db), AccessPolicyStub.AllowAll())
            .Handle(new AssignAnomalyTowerCommand(anomalyId, towerId), CancellationToken.None);

    private static async Task<Point?> StoredLocationAsync(ApplicationDbContext db, Guid anomalyId)
    {
        db.ChangeTracker.Clear();
        return (await db.DetectedAnomalies.SingleAsync(a => a.Id == anomalyId)).Location;
    }

    [Fact]
    public async Task Assign_AnomalyWithoutGps_TakesTowerLocation()
    {
        await using var db = CreateContext();
        var tower = NewTower("T-1", Lat, Lng);
        db.Towers.Add(tower);
        var (anomaly, _) = await SeedAnomalyAsync(db, null, null);

        await AssignAsync(db, anomaly.Id, tower.Id);

        var stored = await StoredLocationAsync(db, anomaly.Id);
        stored.Should().NotBeNull();
        stored!.Y.Should().Be(Lat);
        stored.X.Should().Be(Lng);
        stored.SRID.Should().Be(4326);
    }

    [Fact]
    public async Task Assign_AnomalyWithOwnGps_KeepsItsLocation()
    {
        await using var db = CreateContext();
        var tower = NewTower("T-1", Lat, Lng);
        db.Towers.Add(tower);
        var (anomaly, _) = await SeedAnomalyAsync(db, P(Lat + 0.001, Lng + 0.001), null);

        var result = await AssignAsync(db, anomaly.Id, tower.Id);

        result.Latitude.Should().Be(Lat + 0.001);
        result.Longitude.Should().Be(Lng + 0.001);
        (await StoredLocationAsync(db, anomaly.Id))!.Y.Should().Be(Lat + 0.001);
    }

    [Fact]
    public async Task Reassign_LocationCopiedFromOldTower_FollowsNewTower()
    {
        await using var db = CreateContext();
        var first = NewTower("T-1", Lat, Lng);
        var second = NewTower("T-2", Lat + 0.002, Lng + 0.002);
        db.Towers.AddRange(first, second);
        var (anomaly, _) = await SeedAnomalyAsync(db, null, null);

        await AssignAsync(db, anomaly.Id, first.Id);
        var result = await AssignAsync(db, anomaly.Id, second.Id);

        result.Latitude.Should().Be(Lat + 0.002);
        var stored = await StoredLocationAsync(db, anomaly.Id);
        stored!.Y.Should().Be(Lat + 0.002);
        stored.X.Should().Be(Lng + 0.002);
    }

    [Fact]
    public async Task Assign_TowerWithoutGeom_LeavesLocationEmpty()
    {
        await using var db = CreateContext();
        var tower = new Tower { Id = Guid.NewGuid(), RegionId = Guid.NewGuid(), TowerCode = "T-0" };
        db.Towers.Add(tower);
        var (anomaly, _) = await SeedAnomalyAsync(db, null, null);

        var result = await AssignAsync(db, anomaly.Id, tower.Id);

        result.Latitude.Should().BeNull();
        (await StoredLocationAsync(db, anomaly.Id)).Should().BeNull();
    }

    [Theory]
    // FR-011: sau khi duyệt (kể cả Resolved) cột bị khóa.
    [InlineData("Resolved", false, "ANOMALY_REVIEW_FINALIZED")]
    [InlineData("Confirmed", false, "ANOMALY_REVIEW_FINALIZED")]
    [InlineData("Pending", true, "ANOMALY_SUPERSEDED")]
    public async Task Assign_RejectsResolvedOrSupersededAnomaly(string status, bool superseded, string expectedCode)
    {
        await using var db = CreateContext();
        var tower = NewTower("T-1", Lat, Lng);
        db.Towers.Add(tower);
        var (anomaly, _) = await SeedAnomalyAsync(db, null, null, status);
        if (superseded)
        {
            anomaly.SupersededById = Guid.NewGuid();
            await db.SaveChangesAsync();
        }

        var act = () => new AssignAnomalyTowerCommandHandler(new AnomalyRepository(db), new GenericRepository<Tower>(db), new UnitOfWork(db), AccessPolicyStub.AllowAll())
            .Handle(new AssignAnomalyTowerCommand(anomaly.Id, tower.Id), CancellationToken.None);

        (await act.Should().ThrowAsync<BusinessRuleException>()).Which.Code.Should().Be(expectedCode);
    }

    [Fact]
    public async Task Assign_UnknownTower_ThrowsNotFound()
    {
        await using var db = CreateContext();
        var (anomaly, _) = await SeedAnomalyAsync(db, null, null);

        var act = () => new AssignAnomalyTowerCommandHandler(new AnomalyRepository(db), new GenericRepository<Tower>(db), new UnitOfWork(db), AccessPolicyStub.AllowAll())
            .Handle(new AssignAnomalyTowerCommand(anomaly.Id, Guid.NewGuid()), CancellationToken.None);

        await act.Should().ThrowAsync<NotFoundException>();
    }
}
