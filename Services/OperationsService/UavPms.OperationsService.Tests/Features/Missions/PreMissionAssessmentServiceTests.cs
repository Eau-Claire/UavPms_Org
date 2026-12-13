using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Moq;
using NetTopologySuite.Geometries;
using UavPms.OperationsService.Application.Common.Exceptions;
using UavPms.OperationsService.Application.Features.Assessments;
using UavPms.OperationsService.Application.Features.Assessments.DTOs;
using UavPms.OperationsService.Domain.Entities;
using UavPms.OperationsService.Domain.Enums;
using UavPms.OperationsService.Domain.Interfaces.Services;
using UavPms.OperationsService.Infrastructure.Persistence;
using UavPms.OperationsService.Infrastructure.Services;
using UavPms.Shared.Contracts.Constants;

namespace UavPms.OperationsService.Tests.Features.Missions;

public class PreMissionAssessmentServiceTests
{
    private static Mock<ICurrentUserServices> CreateUserMock(Guid userId, string role)
    {
        var mock = new Mock<ICurrentUserServices>();
        mock.SetupGet(u => u.UserId).Returns(userId);
        mock.SetupGet(u => u.IsAuthenticated).Returns(true);
        mock.SetupGet(u => u.Roles).Returns(new[] { role });
        return mock;
    }

    private static ApplicationDbContext CreateContext(ICurrentUserServices user)
    {
        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .ConfigureWarnings(w => w.Ignore(Microsoft.EntityFrameworkCore.Diagnostics.InMemoryEventId.TransactionIgnoredWarning))
            .Options;
        return new ApplicationDbContext(options, user);
    }

    private static async Task<Guid> SeedActiveProjectAsync(
        ApplicationDbContext db,
        Guid managerId,
        Guid regionId,
        DateTime startDate,
        DateTime endDate,
        params Guid[] towerIds)
    {
        var projectId = Guid.NewGuid();
        // BE-REQ-226: dự án gắn 1 tuyến; các cột seed được xếp liền nhau trên tuyến đó theo thứ tự truyền vào.
        var line = new TransmissionLine { Id = Guid.NewGuid(), RegionId = regionId, LineCode = $"LN-{projectId.ToString("N")[..6]}", Name = "MF01 Unit Test Line" };
        db.TransmissionLines.Add(line);
        var order = 1;
        foreach (var towerId in towerIds.Distinct())
        {
            var tower = await db.Towers.FindAsync(towerId);
            tower!.TransmissionLineId = line.Id;
            tower.SequenceOrder = order++;
        }
        var project = new InspectionProject
        {
            Id = projectId,
            ProjectCode = $"PRJ-{projectId.ToString("N")[..8].ToUpperInvariant()}",
            Name = "MF01 Unit Test Project",
            RegionId = regionId,
            ManagerId = managerId,
            Status = InspectionProjectStatus.Active,
            StartDate = startDate,
            EndDate = endDate,
            Lines = { new InspectionProjectLine { TransmissionLineId = line.Id } }
        };
        db.InspectionProjects.Add(project);
        await db.SaveChangesAsync();
        return projectId;
    }

    [Fact]
    public async Task CreateAssessment_ValidRequest_CreatesAssessmentWithAssets()
    {
        var managerId = Guid.NewGuid();
        var user = CreateUserMock(managerId, UserRoles.Manager);
        await using var db = CreateContext(user.Object);

        db.Users.Add(new User { Id = managerId, Status = "Active" });
        var region = new Region { Id = Guid.NewGuid(), Code = "REG-01", Type = RegionTypes.Ward };
        db.Regions.Add(region);
        db.UserGeographicScopes.Add(new UserGeographicScope { UserId = managerId, RegionId = region.Id });

        var tower = new Tower { Id = Guid.NewGuid(), RegionId = region.Id, TowerCode = "T-01", Geom = new Point(106.5, 10.5) { SRID = 4326 } };
        db.Towers.Add(tower);
        await db.SaveChangesAsync();

        var service = new PreMissionAssessmentService(db, user.Object);
        var start = DateTime.UtcNow.AddDays(1);
        var end = start.AddHours(4);
        var projectId = await SeedActiveProjectAsync(db, managerId, region.Id, start.AddDays(-1), end.AddDays(10), tower.Id);

        var result = await service.CreateAsync(region.Id, start, end, new[] { tower.Id }, null, null, CancellationToken.None, projectId: projectId);

        result.Should().NotBeNull();
        result.ManagerId.Should().Be(managerId);
        result.RegionId.Should().Be(region.Id);
        result.Status.Should().BeOneOf(PreMissionAssessmentStatus.Evaluating, PreMissionAssessmentStatus.NotReady);
        result.Towers.Should().HaveCount(1);
    }

    [Fact]
    public async Task CreateAssessment_WithBoundaryWkt_EnforcesBoundaryCoverage()
    {
        var managerId = Guid.NewGuid();
        var user = CreateUserMock(managerId, UserRoles.Manager);
        await using var db = CreateContext(user.Object);

        db.Users.Add(new User { Id = managerId, Status = "Active" });
        var region = new Region { Id = Guid.NewGuid(), Code = "REG-01", Type = RegionTypes.Ward };
        db.Regions.Add(region);
        db.UserGeographicScopes.Add(new UserGeographicScope { UserId = managerId, RegionId = region.Id });

        var geometryFactory = new GeometryFactory(new PrecisionModel(), 4326);
        var insidePoint = geometryFactory.CreatePoint(new Coordinate(106.5, 10.5));
        var outsidePoint = geometryFactory.CreatePoint(new Coordinate(109.0, 15.0));

        var assetInside = new Tower { Id = Guid.NewGuid(), RegionId = region.Id, TowerCode = "T-IN", Geom = insidePoint };
        var assetOutside = new Tower { Id = Guid.NewGuid(), RegionId = region.Id, TowerCode = "T-OUT", Geom = outsidePoint };
        db.Towers.AddRange(assetInside, assetOutside);
        await db.SaveChangesAsync();

        var service = new PreMissionAssessmentService(db, user.Object);
        var start = DateTime.UtcNow.AddDays(1);
        var end = start.AddHours(4);
        var boundaryWkt = "POLYGON((106 10, 107 10, 107 11, 106 11, 106 10))";
        var projectId = await SeedActiveProjectAsync(db, managerId, region.Id, start.AddDays(-1), end.AddDays(10), assetInside.Id, assetOutside.Id);

        // Tower outside boundary throws BusinessRuleException
        var act = () => service.CreateAsync(region.Id, start, end, new[] { assetOutside.Id }, boundaryWkt, null, CancellationToken.None, projectId: projectId);
        await act.Should().ThrowAsync<BusinessRuleException>().WithMessage("*TOWER_OUTSIDE_BOUNDARY*");

        // Tower inside boundary succeeds
        var success = await service.CreateAsync(region.Id, start, end, new[] { assetInside.Id }, boundaryWkt, null, CancellationToken.None, projectId: projectId);
        success.Should().NotBeNull();
        success.ProposedBoundary.Should().NotBeNull();
    }

    [Fact]
    public async Task CreateAssessment_WithIdempotencyKey_ReturnsExistingInstance()
    {
        var managerId = Guid.NewGuid();
        var user = CreateUserMock(managerId, UserRoles.Manager);
        await using var db = CreateContext(user.Object);

        db.Users.Add(new User { Id = managerId, Status = "Active" });
        var region = new Region { Id = Guid.NewGuid(), Code = "REG-01", Type = RegionTypes.Ward };
        db.Regions.Add(region);
        db.UserGeographicScopes.Add(new UserGeographicScope { UserId = managerId, RegionId = region.Id });

        var tower = new Tower { Id = Guid.NewGuid(), RegionId = region.Id, TowerCode = "T-01", Geom = new Point(106.5, 10.5) { SRID = 4326 } };
        db.Towers.Add(tower);
        await db.SaveChangesAsync();

        var service = new PreMissionAssessmentService(db, user.Object);
        var start = DateTime.UtcNow.AddDays(1);
        var end = start.AddHours(4);
        var key = "IDEMP-ASSESSMENT-001";
        var projectId = await SeedActiveProjectAsync(db, managerId, region.Id, start.AddDays(-1), end.AddDays(10), tower.Id);

        var first = await service.CreateAsync(region.Id, start, end, new[] { tower.Id }, null, key, CancellationToken.None, projectId: projectId);
        var second = await service.CreateAsync(region.Id, start, end, new[] { tower.Id }, null, key, CancellationToken.None, projectId: projectId);

        second.Id.Should().Be(first.Id);
    }

    [Fact]
    public async Task CreateAssessment_DbUpdateExceptionWithSameIdempotencyKey_RecoversGracefully()
    {
        var managerId = Guid.NewGuid();
        var user = CreateUserMock(managerId, UserRoles.Manager);
        await using var db = CreateContext(user.Object);

        db.Users.Add(new User { Id = managerId, Status = "Active" });
        var region = new Region { Id = Guid.NewGuid(), Code = "REG-01", Type = RegionTypes.Ward };
        db.Regions.Add(region);
        db.UserGeographicScopes.Add(new UserGeographicScope { UserId = managerId, RegionId = region.Id });

        var tower = new Tower { Id = Guid.NewGuid(), RegionId = region.Id, TowerCode = "T-01", Geom = new Point(106.5, 10.5) { SRID = 4326 } };
        db.Towers.Add(tower);

        var key = "RACE-KEY-001";
        var start = DateTime.UtcNow.AddDays(1);
        var end = start.AddHours(4);
        var projectId = await SeedActiveProjectAsync(db, managerId, region.Id, start.AddDays(-1), end.AddDays(10), tower.Id);
        var existing = new PreMissionAssessment
        {
            Id = Guid.NewGuid(),
            ProjectId = projectId,
            RegionId = region.Id,
            ManagerId = managerId,
            PlannedStart = start,
            PlannedEnd = end,
            IdempotencyKey = key,
            Status = PreMissionAssessmentStatus.Ready
        };
        existing.Towers.Add(new PreMissionAssessmentTower { AssessmentId = existing.Id, TowerId = tower.Id, Sequence = 1 });
        db.PreMissionAssessments.Add(existing);
        await db.SaveChangesAsync();

        var service = new PreMissionAssessmentService(db, user.Object);
        var result = await service.CreateAsync(region.Id, start, end, new[] { tower.Id }, null, key, CancellationToken.None, projectId: projectId);

        result.Should().NotBeNull();
        result.Id.Should().Be(existing.Id);

        // Same key, different window: the key is not silently reused for another request.
        var reused = () => service.CreateAsync(region.Id, start, end.AddHours(1), new[] { tower.Id }, null, key, CancellationToken.None, projectId: projectId);
        await reused.Should().ThrowAsync<BusinessRuleException>().WithMessage("IDEMPOTENCY_KEY_REUSED*");
    }

    [Fact]
    public async Task Evaluate_DetectsEligiblePersonnel_AndChecksScheduleConflictAndScope()
    {
        var managerId = Guid.NewGuid();
        var user = CreateUserMock(managerId, UserRoles.Manager);
        await using var db = CreateContext(user.Object);

        db.Users.Add(new User { Id = managerId, Status = "Active" });
        var region = new Region { Id = Guid.NewGuid(), Code = "REG-01", Type = RegionTypes.Ward };
        db.Regions.Add(region);
        db.UserGeographicScopes.Add(new UserGeographicScope { UserId = managerId, RegionId = region.Id });

        var roleInspector = new Role { RoleName = UserRoles.Inspector };
        var roleAnalyst = new Role { RoleName = UserRoles.Analyst };
        var roleTech = new Role { RoleName = "Technician" };
        db.Roles.AddRange(roleInspector, roleAnalyst, roleTech);

        var eligibleInspector = new User { Id = Guid.NewGuid(), Status = "Active", IsEmailVerified = true, FullName = "Inspector Clean" };
        eligibleInspector.UserRoles.Add(new UserRole { Role = roleInspector });
        db.UserGeographicScopes.Add(new UserGeographicScope { UserId = eligibleInspector.Id, RegionId = region.Id });

        var eligibleAnalyst = new User { Id = Guid.NewGuid(), Status = "Active", IsEmailVerified = true, FullName = "Analyst Clean" };
        eligibleAnalyst.UserRoles.Add(new UserRole { Role = roleAnalyst });
        db.UserGeographicScopes.Add(new UserGeographicScope { UserId = eligibleAnalyst.Id, RegionId = region.Id });

        var eligibleTech = new User { Id = Guid.NewGuid(), Status = "Active", IsEmailVerified = true, FullName = "Tech Clean" };
        eligibleTech.UserRoles.Add(new UserRole { Role = roleTech });
        db.UserGeographicScopes.Add(new UserGeographicScope { UserId = eligibleTech.Id, RegionId = region.Id });

        var busyInspector = new User { Id = Guid.NewGuid(), Status = "Active", IsEmailVerified = true, FullName = "Inspector Busy" };
        busyInspector.UserRoles.Add(new UserRole { Role = roleInspector });
        db.UserGeographicScopes.Add(new UserGeographicScope { UserId = busyInspector.Id, RegionId = region.Id });

        var outOfScopeInspector = new User { Id = Guid.NewGuid(), Status = "Active", IsEmailVerified = true, FullName = "Inspector OutOfScope" };
        outOfScopeInspector.UserRoles.Add(new UserRole { Role = roleInspector });
        db.UserGeographicScopes.Add(new UserGeographicScope { UserId = outOfScopeInspector.Id, RegionId = Guid.NewGuid() }); // Different region

        db.Users.AddRange(eligibleInspector, eligibleAnalyst, eligibleTech, busyInspector, outOfScopeInspector);

        var tower = new Tower { Id = Guid.NewGuid(), RegionId = region.Id, TowerCode = "T-01", Geom = new Point(106.5, 10.5) { SRID = 4326 } };
        db.Towers.Add(tower);

        var start = DateTime.UtcNow.AddDays(2);
        var end = start.AddHours(4);

        // Add conflicting booking for busyInspector
        db.ResourceBookings.Add(new ResourceBooking
        {
            UserId = busyInspector.Id,
            StartAt = start.AddHours(-1),
            EndAt = start.AddHours(2),
            Status = ResourceBookingStatus.Active
        });

        // Add an available drone with valid technical inspection
        var drone = new Uav { Id = Guid.NewGuid(), UavCode = "DRONE-01", AssignedRegionId = region.Id, OperationalStatus = DroneOperationalStatus.Available };
        drone.TechnicalInspections.Add(new DroneTechnicalInspection
        {
            DroneId = drone.Id,
            Status = DroneTechnicalInspectionStatus.Passed,
            Health = TechnicalHealth.Healthy,
            CompletedAt = DateTime.UtcNow.AddDays(-1),
            ValidUntil = DateTime.UtcNow.AddDays(10)
        });
        db.Uavs.Add(drone);

        await db.SaveChangesAsync();

        var service = new PreMissionAssessmentService(db, user.Object);
        var projectId = await SeedActiveProjectAsync(db, managerId, region.Id, start.AddDays(-1), end.AddDays(10), tower.Id);
        var assessment = await service.CreateAsync(region.Id, start, end, new[] { tower.Id }, null, null, CancellationToken.None, projectId: projectId);

        var evaluated = await service.EvaluateAsync(assessment.Id, CancellationToken.None);

        evaluated.Status.Should().Be(PreMissionAssessmentStatus.Ready);
        evaluated.PersonnelCandidates.Should().HaveCount(4);

        var cleanCand = evaluated.PersonnelCandidates.Single(x => x.UserId == eligibleInspector.Id);
        cleanCand.IsEligible.Should().BeTrue();
        cleanCand.AvailabilityStatus.Should().Be(ResourceAvailabilityStatus.Available);

        var busyCand = evaluated.PersonnelCandidates.Single(x => x.UserId == busyInspector.Id);
        busyCand.IsEligible.Should().BeFalse();
        busyCand.ReasonCode.Should().Be("SCHEDULE_CONFLICT");
        busyCand.AvailabilityStatus.Should().Be(ResourceAvailabilityStatus.Unavailable);

        evaluated.PersonnelCandidates.Should().NotContain(x => x.UserId == outOfScopeInspector.Id);
    }

    /// <summary>Phiếu có Inspector bị trùng booking ở khung giờ ban đầu, để đổi lịch có thể giải xung đột.</summary>
    private static async Task<(ApplicationDbContext Db, PreMissionAssessmentService Service, PreMissionAssessment Assessment, Guid BusyInspectorId)>
        SeedAssessmentWithBookedInspectorAsync(DateTime start, DateTime end)
    {
        var managerId = Guid.NewGuid();
        var user = CreateUserMock(managerId, UserRoles.Manager);
        var db = CreateContext(user.Object);

        db.Users.Add(new User { Id = managerId, Status = "Active" });
        var region = new Region { Id = Guid.NewGuid(), Code = "REG-RESCHEDULE", Type = RegionTypes.Ward };
        db.Regions.Add(region);
        db.UserGeographicScopes.Add(new UserGeographicScope { UserId = managerId, RegionId = region.Id });

        var roleInspector = new Role { RoleName = UserRoles.Inspector };
        db.Roles.Add(roleInspector);
        var busyInspector = new User { Id = Guid.NewGuid(), Status = "Active", IsEmailVerified = true, FullName = "Inspector Busy" };
        busyInspector.UserRoles.Add(new UserRole { Role = roleInspector });
        db.UserGeographicScopes.Add(new UserGeographicScope { UserId = busyInspector.Id, RegionId = region.Id });
        db.Users.Add(busyInspector);
        db.ResourceBookings.Add(new ResourceBooking
        {
            UserId = busyInspector.Id,
            StartAt = start.AddHours(-1),
            EndAt = end.AddHours(1),
            Status = ResourceBookingStatus.Active
        });

        var tower = new Tower { Id = Guid.NewGuid(), RegionId = region.Id, TowerCode = "T-01", Geom = new Point(106.5, 10.5) { SRID = 4326 } };
        db.Towers.Add(tower);
        await db.SaveChangesAsync();

        var service = new PreMissionAssessmentService(db, user.Object);
        var projectId = await SeedActiveProjectAsync(db, managerId, region.Id, start.AddDays(-1), end.AddDays(30), tower.Id);
        var assessment = await service.CreateAsync(region.Id, start, end, new[] { tower.Id }, null, null, CancellationToken.None, projectId: projectId);
        return (db, service, assessment, busyInspector.Id);
    }

    [Fact]
    public async Task ReEvaluate_WithNewSchedule_RecalculatesBookingConflictOnSameAssessment()
    {
        var start = DateTime.UtcNow.AddDays(2);
        var end = start.AddHours(3);
        var (db, service, assessment, busyInspectorId) = await SeedAssessmentWithBookedInspectorAsync(start, end);
        await using var _ = db;

        var before = await service.EvaluateAsync(assessment.Id, CancellationToken.None);
        before.PersonnelCandidates.Single(x => x.UserId == busyInspectorId).ReasonCode.Should().Be("SCHEDULE_CONFLICT");

        var newStart = start.AddDays(1);
        var newEnd = end.AddDays(1);
        var moved = await service.ReEvaluateAsync(assessment.Id,
            new ReEvaluateAssessmentRequest { PlannedStart = newStart, PlannedEnd = newEnd }, CancellationToken.None);

        moved.Id.Should().Be(assessment.Id);
        moved.PersonnelCandidates.Single(x => x.UserId == busyInspectorId).IsEligible.Should().BeTrue();

        db.ChangeTracker.Clear();
        var stored = await db.PreMissionAssessments.SingleAsync(x => x.Id == assessment.Id);
        stored.PlannedStart.Should().Be(newStart);
        stored.PlannedEnd.Should().Be(newEnd);

        // Chỉ gửi PlannedEnd: PlannedStart giữ giá trị đang lưu.
        var extended = await service.ReEvaluateAsync(assessment.Id,
            new ReEvaluateAssessmentRequest { PlannedEnd = newEnd.AddHours(1) }, CancellationToken.None);
        extended.PlannedStart.Should().Be(newStart);
        extended.PlannedEnd.Should().Be(newEnd.AddHours(1));
    }

    [Fact]
    public async Task ReEvaluate_WithInvalidSchedule_IsRejectedAndNothingIsSaved()
    {
        var start = DateTime.UtcNow.AddDays(2);
        var end = start.AddHours(3);
        var (db, service, assessment, _) = await SeedAssessmentWithBookedInspectorAsync(start, end);
        await using var __ = db;
        var headcountBefore = AssessmentFindings.ReadHeadcount(assessment.Findings);

        var endBeforeStart = () => service.ReEvaluateAsync(assessment.Id,
            new ReEvaluateAssessmentRequest(InspectorCount: 3) { PlannedEnd = start }, CancellationToken.None);
        await endBeforeStart.Should().ThrowAsync<BusinessRuleException>().WithMessage("INVALID_PLANNED_TIME*");

        var endInPast = () => service.ReEvaluateAsync(assessment.Id,
            new ReEvaluateAssessmentRequest
            {
                PlannedStart = DateTime.UtcNow.AddHours(-3),
                PlannedEnd = DateTime.UtcNow.AddHours(-1)
            }, CancellationToken.None);
        await endInPast.Should().ThrowAsync<BusinessRuleException>().WithMessage("INVALID_PLANNED_TIME*");

        db.ChangeTracker.Clear();
        var stored = await db.PreMissionAssessments.SingleAsync(x => x.Id == assessment.Id);
        stored.PlannedStart.Should().Be(start);
        stored.PlannedEnd.Should().Be(end);
        AssessmentFindings.ReadHeadcount(stored.Findings).Should().Be(headcountBefore);
    }

    [Theory]
    [InlineData(PreMissionAssessmentStatus.Completed, "ASSESSMENT_ALREADY_COMPLETED")]
    [InlineData(PreMissionAssessmentStatus.Cancelled, "ASSESSMENT_CANCELLED")]
    public async Task ReEvaluate_WithNewSchedule_OnClosedAssessment_IsRejected(PreMissionAssessmentStatus status, string code)
    {
        var start = DateTime.UtcNow.AddDays(2);
        var end = start.AddHours(3);
        var (db, service, assessment, _) = await SeedAssessmentWithBookedInspectorAsync(start, end);
        await using var __ = db;
        assessment.Status = status;
        await db.SaveChangesAsync();

        var act = () => service.ReEvaluateAsync(assessment.Id,
            new ReEvaluateAssessmentRequest { PlannedStart = start.AddDays(1), PlannedEnd = end.AddDays(1) }, CancellationToken.None);
        await act.Should().ThrowAsync<BusinessRuleException>().WithMessage(code + "*");

        db.ChangeTracker.Clear();
        var stored = await db.PreMissionAssessments.SingleAsync(x => x.Id == assessment.Id);
        stored.PlannedStart.Should().Be(start);
        stored.PlannedEnd.Should().Be(end);
    }

    [Fact]
    public async Task ReEvaluate_ClearsPreviousCandidates_PreventingDuplicates()
    {
        var managerId = Guid.NewGuid();
        var user = CreateUserMock(managerId, UserRoles.Manager);
        await using var db = CreateContext(user.Object);

        db.Users.Add(new User { Id = managerId, Status = "Active" });
        var region = new Region { Id = Guid.NewGuid(), Code = "REG-01", Type = RegionTypes.Ward };
        db.Regions.Add(region);
        db.UserGeographicScopes.Add(new UserGeographicScope { UserId = managerId, RegionId = region.Id });

        var roleInspector = new Role { RoleName = UserRoles.Inspector };
        db.Roles.Add(roleInspector);
        var inspector = new User { Id = Guid.NewGuid(), Status = "Active", IsEmailVerified = true };
        inspector.UserRoles.Add(new UserRole { Role = roleInspector });
        db.UserGeographicScopes.Add(new UserGeographicScope { UserId = inspector.Id, RegionId = region.Id });
        db.Users.Add(inspector);

        var drone = new Uav { Id = Guid.NewGuid(), UavCode = "DRONE-01", AssignedRegionId = region.Id, OperationalStatus = DroneOperationalStatus.Available };
        drone.TechnicalInspections.Add(new DroneTechnicalInspection
        {
            DroneId = drone.Id,
            Status = DroneTechnicalInspectionStatus.Passed,
            Health = TechnicalHealth.Healthy,
            CompletedAt = DateTime.UtcNow.AddDays(-1),
            ValidUntil = DateTime.UtcNow.AddDays(10)
        });
        db.Uavs.Add(drone);

        var tower = new Tower { Id = Guid.NewGuid(), RegionId = region.Id, TowerCode = "T-01", Geom = new Point(106.5, 10.5) { SRID = 4326 } };
        db.Towers.Add(tower);
        await db.SaveChangesAsync();

        var service = new PreMissionAssessmentService(db, user.Object);
        var start = DateTime.UtcNow.AddDays(1);
        var end = start.AddHours(4);
        var projectId = await SeedActiveProjectAsync(db, managerId, region.Id, start.AddDays(-1), end.AddDays(10), tower.Id);
        var assessment = await service.CreateAsync(region.Id, start, end, new[] { tower.Id }, null, null, CancellationToken.None, projectId: projectId);

        await service.EvaluateAsync(assessment.Id, CancellationToken.None);
        var reevaluated = await service.EvaluateAsync(assessment.Id, CancellationToken.None);

        // Candidates must not duplicate
        reevaluated.PersonnelCandidates.Should().HaveCount(1);
        reevaluated.DroneCandidates.Should().HaveCount(1);
    }

    [Fact]
    public async Task GetAsync_AutoExpiresAssessment_WhenValidUntilPassed()
    {
        var managerId = Guid.NewGuid();
        var user = CreateUserMock(managerId, UserRoles.Manager);
        await using var db = CreateContext(user.Object);

        db.Users.Add(new User { Id = managerId, Status = "Active" });
        var region = new Region { Id = Guid.NewGuid(), Code = "REG-01", Type = RegionTypes.Ward };
        db.Regions.Add(region);
        // Người tạo không được bỏ qua vùng (BD-07): Manager đọc hồ sơ vì có vùng của hồ sơ.
        db.UserGeographicScopes.Add(new UserGeographicScope { UserId = managerId, RegionId = region.Id });

        var assessment = new PreMissionAssessment
        {
            ManagerId = managerId,
            RegionId = region.Id,
            PlannedStart = DateTime.UtcNow.AddDays(1),
            PlannedEnd = DateTime.UtcNow.AddDays(1).AddHours(4),
            Status = PreMissionAssessmentStatus.Ready,
            ValidUntil = DateTime.UtcNow.AddMinutes(-5) // Expired 5 min ago
        };
        db.PreMissionAssessments.Add(assessment);
        await db.SaveChangesAsync();

        var service = new PreMissionAssessmentService(db, user.Object);
        var fetched = await service.GetAsync(assessment.Id, CancellationToken.None);

        fetched.Status.Should().Be(PreMissionAssessmentStatus.Expired);
    }

    [Fact]
    public async Task GetAsync_DifferentManagerSameRegionScope_AllowsAccess()
    {
        var creatorManagerId = Guid.NewGuid();
        var shiftManagerId = Guid.NewGuid();
        var regionId = Guid.NewGuid();

        var shiftUser = CreateUserMock(shiftManagerId, UserRoles.Manager);
        await using var db = CreateContext(shiftUser.Object);

        db.Users.Add(new User { Id = creatorManagerId, Status = "Active" });
        db.Users.Add(new User { Id = shiftManagerId, Status = "Active" });
        db.Regions.Add(new Region { Id = regionId, Code = "REG-SCOPE-01" });
        db.UserGeographicScopes.Add(new UserGeographicScope { UserId = shiftManagerId, RegionId = regionId });

        var assessment = new PreMissionAssessment
        {
            ManagerId = creatorManagerId,
            RegionId = regionId,
            PlannedStart = DateTime.UtcNow.AddDays(1),
            PlannedEnd = DateTime.UtcNow.AddDays(1).AddHours(4),
            Status = PreMissionAssessmentStatus.Ready
        };
        db.PreMissionAssessments.Add(assessment);
        await db.SaveChangesAsync();

        var service = new PreMissionAssessmentService(db, shiftUser.Object);
        var result = await service.GetAsync(assessment.Id, CancellationToken.None);

        result.Should().NotBeNull();
        result.Id.Should().Be(assessment.Id);
    }

    [Fact]
    public async Task GetAsync_DifferentManagerDifferentRegionScope_ThrowsForbiddenException()
    {
        var creatorManagerId = Guid.NewGuid();
        var otherManagerId = Guid.NewGuid();
        var regionId = Guid.NewGuid();
        var otherRegionId = Guid.NewGuid();

        var otherUser = CreateUserMock(otherManagerId, UserRoles.Manager);
        await using var db = CreateContext(otherUser.Object);

        db.Users.Add(new User { Id = creatorManagerId, Status = "Active" });
        db.Users.Add(new User { Id = otherManagerId, Status = "Active" });
        db.Regions.Add(new Region { Id = regionId, Code = "REG-SCOPE-02" });
        db.Regions.Add(new Region { Id = otherRegionId, Code = "REG-SCOPE-03" });
        db.UserGeographicScopes.Add(new UserGeographicScope { UserId = otherManagerId, RegionId = otherRegionId });

        var assessment = new PreMissionAssessment
        {
            ManagerId = creatorManagerId,
            RegionId = regionId,
            PlannedStart = DateTime.UtcNow.AddDays(1),
            PlannedEnd = DateTime.UtcNow.AddDays(1).AddHours(4),
            Status = PreMissionAssessmentStatus.Ready
        };
        db.PreMissionAssessments.Add(assessment);
        await db.SaveChangesAsync();

        var service = new PreMissionAssessmentService(db, otherUser.Object);
        var act = () => service.GetAsync(assessment.Id, CancellationToken.None);

        await act.Should().ThrowAsync<ForbiddenException>().WithMessage("*ASSESSMENT_ACCESS_DENIED*");
    }

    [Fact]
    public async Task MarkCompletedAsync_ValidAssessment_MarksCompletedSuccessfully()
    {
        var managerId = Guid.NewGuid();
        var user = CreateUserMock(managerId, UserRoles.Manager);
        await using var db = CreateContext(user.Object);

        db.Users.Add(new User { Id = managerId, Status = "Active" });
        var region = new Region { Id = Guid.NewGuid(), Code = "REG-01", Type = RegionTypes.Ward };
        db.Regions.Add(region);
        db.UserGeographicScopes.Add(new UserGeographicScope { UserId = managerId, RegionId = region.Id });

        var assessment = new PreMissionAssessment
        {
            ManagerId = managerId,
            RegionId = region.Id,
            PlannedStart = DateTime.UtcNow.AddDays(1),
            PlannedEnd = DateTime.UtcNow.AddDays(1).AddHours(4),
            Status = PreMissionAssessmentStatus.Ready
        };
        db.PreMissionAssessments.Add(assessment);

        var missionId = Guid.NewGuid();
        var mission = new Mission
        {
            Id = missionId,
            MissionCode = "MS-VALID-01",
            Title = "Valid Mission",
            PreMissionAssessmentId = assessment.Id
        };
        db.Missions.Add(mission);
        await db.SaveChangesAsync();

        var service = new PreMissionAssessmentService(db, user.Object);

        var result = await service.MarkCompletedAsync(assessment.Id, missionId, CancellationToken.None);

        result.Should().NotBeNull();
        result.Status.Should().Be(PreMissionAssessmentStatus.Completed);
        result.Mission.Should().NotBeNull();
        result.Mission!.Id.Should().Be(missionId);
        result.Version.Should().Be(2);

        var dto = result.ToDto();
        dto.Status.Should().Be("Completed");
        dto.ConsumedByMissionId.Should().Be(missionId);
        dto.CompletedMissionId.Should().Be(missionId);
        dto.CompletedByMissionId.Should().Be(missionId);
    }

    [Fact]
    public async Task MarkCompletedAsync_MissionNotFound_ThrowsNotFoundException()
    {
        var managerId = Guid.NewGuid();
        var user = CreateUserMock(managerId, UserRoles.Manager);
        await using var db = CreateContext(user.Object);

        db.Users.Add(new User { Id = managerId, Status = "Active" });
        var region = new Region { Id = Guid.NewGuid(), Code = "REG-01", Type = RegionTypes.Ward };
        db.Regions.Add(region);
        db.UserGeographicScopes.Add(new UserGeographicScope { UserId = managerId, RegionId = region.Id });

        var assessment = new PreMissionAssessment
        {
            ManagerId = managerId,
            RegionId = region.Id,
            PlannedStart = DateTime.UtcNow.AddDays(1),
            PlannedEnd = DateTime.UtcNow.AddDays(1).AddHours(4),
            Status = PreMissionAssessmentStatus.Ready
        };
        db.PreMissionAssessments.Add(assessment);
        await db.SaveChangesAsync();

        var service = new PreMissionAssessmentService(db, user.Object);
        var randomMissionId = Guid.NewGuid();

        var act = () => service.MarkCompletedAsync(assessment.Id, randomMissionId, CancellationToken.None);
        await act.Should().ThrowAsync<NotFoundException>();
    }

    [Fact]
    public async Task MarkCompletedAsync_MissingMissionId_ThrowsBusinessRuleException()
    {
        var managerId = Guid.NewGuid();
        var user = CreateUserMock(managerId, UserRoles.Manager);
        await using var db = CreateContext(user.Object);

        db.Users.Add(new User { Id = managerId, Status = "Active" });
        var region = new Region { Id = Guid.NewGuid(), Code = "REG-01", Type = RegionTypes.Ward };
        db.Regions.Add(region);
        db.UserGeographicScopes.Add(new UserGeographicScope { UserId = managerId, RegionId = region.Id });

        var assessment = new PreMissionAssessment
        {
            ManagerId = managerId,
            RegionId = region.Id,
            PlannedStart = DateTime.UtcNow.AddDays(1),
            PlannedEnd = DateTime.UtcNow.AddDays(1).AddHours(4),
            Status = PreMissionAssessmentStatus.Ready
        };
        db.PreMissionAssessments.Add(assessment);
        await db.SaveChangesAsync();

        var service = new PreMissionAssessmentService(db, user.Object);

        var act = () => service.MarkCompletedAsync(assessment.Id, null, CancellationToken.None);
        await act.Should().ThrowAsync<BusinessRuleException>().WithMessage("*MISSION_REQUIRED*");
    }

    [Fact]
    public async Task MarkCompletedAsync_DraftAssessment_ThrowsBusinessRuleException()
    {
        var managerId = Guid.NewGuid();
        var user = CreateUserMock(managerId, UserRoles.Manager);
        await using var db = CreateContext(user.Object);

        db.Users.Add(new User { Id = managerId, Status = "Active" });
        var region = new Region { Id = Guid.NewGuid(), Code = "REG-01", Type = RegionTypes.Ward };
        db.Regions.Add(region);
        db.UserGeographicScopes.Add(new UserGeographicScope { UserId = managerId, RegionId = region.Id });

        var assessment = new PreMissionAssessment
        {
            ManagerId = managerId,
            RegionId = region.Id,
            PlannedStart = DateTime.UtcNow.AddDays(1),
            PlannedEnd = DateTime.UtcNow.AddDays(1).AddHours(4),
            Status = PreMissionAssessmentStatus.Evaluating
        };
        db.PreMissionAssessments.Add(assessment);
        await db.SaveChangesAsync();

        var service = new PreMissionAssessmentService(db, user.Object);

        var act = () => service.MarkCompletedAsync(assessment.Id, Guid.NewGuid(), CancellationToken.None);
        await act.Should().ThrowAsync<BusinessRuleException>().WithMessage("*INVALID_ASSESSMENT_STATUS*");
    }

    [Fact]
    public async Task MarkCompletedAsync_AlreadyCompleted_ThrowsBusinessRuleException()
    {
        var managerId = Guid.NewGuid();
        var user = CreateUserMock(managerId, UserRoles.Manager);
        await using var db = CreateContext(user.Object);

        db.Users.Add(new User { Id = managerId, Status = "Active" });
        var region = new Region { Id = Guid.NewGuid(), Code = "REG-01", Type = RegionTypes.Ward };
        db.Regions.Add(region);
        db.UserGeographicScopes.Add(new UserGeographicScope { UserId = managerId, RegionId = region.Id });

        var assessment = new PreMissionAssessment
        {
            ManagerId = managerId,
            RegionId = region.Id,
            PlannedStart = DateTime.UtcNow.AddDays(1),
            PlannedEnd = DateTime.UtcNow.AddDays(1).AddHours(4),
            Status = PreMissionAssessmentStatus.Completed
        };
        db.PreMissionAssessments.Add(assessment);
        db.Missions.Add(new Mission { Id = Guid.NewGuid(), Title = "Existing", PreMissionAssessmentId = assessment.Id });
        await db.SaveChangesAsync();

        var service = new PreMissionAssessmentService(db, user.Object);

        var act = () => service.MarkCompletedAsync(assessment.Id, Guid.NewGuid(), CancellationToken.None);
        await act.Should().ThrowAsync<BusinessRuleException>().WithMessage("*ASSESSMENT_ALREADY_COMPLETED*");
    }

    [Fact]
    public async Task MarkCompletedAsync_MissionFromDifferentAssessment_ThrowsBusinessRuleException()
    {
        var managerId = Guid.NewGuid();
        var user = CreateUserMock(managerId, UserRoles.Manager);
        await using var db = CreateContext(user.Object);

        db.Users.Add(new User { Id = managerId, Status = "Active" });
        var region = new Region { Id = Guid.NewGuid(), Code = "REG-02" };
        db.Regions.Add(region);
        db.UserGeographicScopes.Add(new UserGeographicScope { UserId = managerId, RegionId = region.Id });

        var assessment = new PreMissionAssessment
        {
            ManagerId = managerId,
            RegionId = region.Id,
            PlannedStart = DateTime.UtcNow.AddDays(1),
            PlannedEnd = DateTime.UtcNow.AddDays(1).AddHours(4),
            Status = PreMissionAssessmentStatus.Ready
        };
        db.PreMissionAssessments.Add(assessment);

        var otherAssessmentId = Guid.NewGuid();
        var otherMission = new Mission
        {
            Id = Guid.NewGuid(),
            MissionCode = "MS-OTHER-01",
            Title = "Other Mission",
            PreMissionAssessmentId = otherAssessmentId
        };
        db.Missions.Add(otherMission);
        await db.SaveChangesAsync();

        var service = new PreMissionAssessmentService(db, user.Object);
        var act = () => service.MarkCompletedAsync(assessment.Id, otherMission.Id, CancellationToken.None);
        await act.Should().ThrowAsync<BusinessRuleException>().WithMessage("*INVALID_MISSION_REFERENCE*");
    }

    [Fact]
    public async Task MarkCompletedAsync_ExpiredAssessment_ThrowsBusinessRuleException()
    {
        var managerId = Guid.NewGuid();
        var user = CreateUserMock(managerId, UserRoles.Manager);
        await using var db = CreateContext(user.Object);

        db.Users.Add(new User { Id = managerId, Status = "Active" });
        var region = new Region { Id = Guid.NewGuid(), Code = "REG-03" };
        db.Regions.Add(region);
        db.UserGeographicScopes.Add(new UserGeographicScope { UserId = managerId, RegionId = region.Id });

        var assessment = new PreMissionAssessment
        {
            ManagerId = managerId,
            RegionId = region.Id,
            PlannedStart = DateTime.UtcNow.AddDays(-2),
            PlannedEnd = DateTime.UtcNow.AddDays(-1),
            Status = PreMissionAssessmentStatus.Expired
        };
        db.PreMissionAssessments.Add(assessment);
        await db.SaveChangesAsync();

        var service = new PreMissionAssessmentService(db, user.Object);
        var act = () => service.MarkCompletedAsync(assessment.Id, null, CancellationToken.None);
        await act.Should().ThrowAsync<BusinessRuleException>().WithMessage("*INVALID_ASSESSMENT_STATUS*");
    }

    [Fact]
    public async Task ListAsync_FilterByStatus_ReturnsOnlyMatchingStatus()
    {
        var managerId = Guid.NewGuid();
        var user = CreateUserMock(managerId, UserRoles.Manager);
        await using var db = CreateContext(user.Object);

        db.Users.Add(new User { Id = managerId, Status = "Active" });
        var region = new Region { Id = Guid.NewGuid(), Code = "REG-01", Type = RegionTypes.Ward };
        db.Regions.Add(region);
        // Người tạo không được bỏ qua vùng (BD-07): Manager đọc hồ sơ vì có vùng của hồ sơ.
        db.UserGeographicScopes.Add(new UserGeographicScope { UserId = managerId, RegionId = region.Id });

        var a1 = new PreMissionAssessment
        {
            ManagerId = managerId,
            RegionId = region.Id,
            PlannedStart = DateTime.UtcNow.AddDays(1),
            PlannedEnd = DateTime.UtcNow.AddDays(1).AddHours(4),
            Status = PreMissionAssessmentStatus.Completed
        };
        var a2 = new PreMissionAssessment
        {
            ManagerId = managerId,
            RegionId = region.Id,
            PlannedStart = DateTime.UtcNow.AddDays(1),
            PlannedEnd = DateTime.UtcNow.AddDays(1).AddHours(4),
            Status = PreMissionAssessmentStatus.NotReady
        };
        var a3 = new PreMissionAssessment
        {
            ManagerId = managerId,
            RegionId = region.Id,
            PlannedStart = DateTime.UtcNow.AddDays(1),
            PlannedEnd = DateTime.UtcNow.AddDays(1).AddHours(4),
            Status = PreMissionAssessmentStatus.Ready
        };
        db.PreMissionAssessments.AddRange(a1, a2, a3);
        await db.SaveChangesAsync();

        var service = new PreMissionAssessmentService(db, user.Object);

        // Filter by COMPLETED
        var completedList = await service.ListAsync("COMPLETED", CancellationToken.None);
        completedList.Should().HaveCount(1);
        completedList.Single().Id.Should().Be(a1.Id);

        // Filter by NOT_READY
        var notReadyList = await service.ListAsync("NOT_READY", CancellationToken.None);
        notReadyList.Should().HaveCount(1);
        notReadyList.Single().Id.Should().Be(a2.Id);
    }

    [Fact]
    public async Task ListAsync_LegacyStatusQuery_MapsConsumedAndIncomplete()
    {
        var managerId = Guid.NewGuid();
        var user = CreateUserMock(managerId, UserRoles.Manager);
        await using var db = CreateContext(user.Object);

        db.Users.Add(new User { Id = managerId, Status = "Active" });
        var region = new Region { Id = Guid.NewGuid(), Code = "REG-01", Type = RegionTypes.Ward };
        db.Regions.Add(region);
        // Người tạo không được bỏ qua vùng (BD-07): Manager đọc hồ sơ vì có vùng của hồ sơ.
        db.UserGeographicScopes.Add(new UserGeographicScope { UserId = managerId, RegionId = region.Id });

        var a1 = new PreMissionAssessment
        {
            ManagerId = managerId,
            RegionId = region.Id,
            PlannedStart = DateTime.UtcNow.AddDays(1),
            PlannedEnd = DateTime.UtcNow.AddDays(1).AddHours(4),
            Status = PreMissionAssessmentStatus.Completed
        };
        var a2 = new PreMissionAssessment
        {
            ManagerId = managerId,
            RegionId = region.Id,
            PlannedStart = DateTime.UtcNow.AddDays(1),
            PlannedEnd = DateTime.UtcNow.AddDays(1).AddHours(4),
            Status = PreMissionAssessmentStatus.NotReady
        };
        db.PreMissionAssessments.AddRange(a1, a2);
        await db.SaveChangesAsync();

        var service = new PreMissionAssessmentService(db, user.Object);

        // Legacy "CONSUMED" maps to Completed
        var consumedList = await service.ListAsync("CONSUMED", CancellationToken.None);
        consumedList.Should().HaveCount(1);
        consumedList.Single().Id.Should().Be(a1.Id);

        // Legacy "INCOMPLETE" maps to NotReady
        var incompleteList = await service.ListAsync("INCOMPLETE", CancellationToken.None);
        incompleteList.Should().HaveCount(1);
        incompleteList.Single().Id.Should().Be(a2.Id);
    }

    [Theory]
    [InlineData("CONSUMED", PreMissionAssessmentStatus.Completed)]
    [InlineData("consumed", PreMissionAssessmentStatus.Completed)]
    [InlineData("COMPLETED", PreMissionAssessmentStatus.Completed)]
    [InlineData("completed", PreMissionAssessmentStatus.Completed)]
    [InlineData("INCOMPLETE", PreMissionAssessmentStatus.NotReady)]
    [InlineData("incomplete", PreMissionAssessmentStatus.NotReady)]
    [InlineData("NOT_READY", PreMissionAssessmentStatus.NotReady)]
    [InlineData("not_ready", PreMissionAssessmentStatus.NotReady)]
    [InlineData("NOTREADY", PreMissionAssessmentStatus.NotReady)]
    [InlineData("READY", PreMissionAssessmentStatus.Ready)]
    [InlineData("DRAFT", PreMissionAssessmentStatus.Evaluating)]
    [InlineData("EVALUATING", PreMissionAssessmentStatus.Evaluating)]
    [InlineData("EXPIRED", PreMissionAssessmentStatus.Expired)]
    [InlineData("CANCELLED", PreMissionAssessmentStatus.Cancelled)]
    public void NormalizeAssessmentStatusFilter_NormalizesCorrectly(string input, PreMissionAssessmentStatus expected)
    {
        var result = PreMissionAssessmentService.NormalizeAssessmentStatusFilter(input);
        result.Should().Be(expected);
    }

    [Fact]
    public void NormalizeAssessmentStatusFilter_InvalidString_ReturnsNull()
    {
        var result = PreMissionAssessmentService.NormalizeAssessmentStatusFilter("INVALID_STATUS");
        result.Should().BeNull();
    }

    [Fact]
    public async Task EvaluateAsync_ShouldTriggerRealtimeAssessmentStatusChanged()
    {
        var managerId = Guid.NewGuid();
        var user = CreateUserMock(managerId, UserRoles.Manager);
        await using var db = CreateContext(user.Object);

        db.Users.Add(new User { Id = managerId, Status = "Active" });
        var region = new Region { Id = Guid.NewGuid(), Code = "REG-REALTIME" };
        db.Regions.Add(region);
        db.UserGeographicScopes.Add(new UserGeographicScope { UserId = managerId, RegionId = region.Id });

        var assessment = new PreMissionAssessment
        {
            Id = Guid.NewGuid(),
            ManagerId = managerId,
            RegionId = region.Id,
            Region = region,
            PlannedStart = DateTime.UtcNow.AddDays(1),
            PlannedEnd = DateTime.UtcNow.AddDays(1).AddHours(3),
            Status = PreMissionAssessmentStatus.Evaluating
        };
        db.PreMissionAssessments.Add(assessment);
        await db.SaveChangesAsync();

        var notifierMock = new Mock<UavPms.OperationsService.Application.Common.Interfaces.IMissionRealtimeNotifier>();
        var service = new PreMissionAssessmentService(db, user.Object, notifierMock.Object);

        var result = await service.EvaluateAsync(assessment.Id, CancellationToken.None);

        result.Status.Should().Be(PreMissionAssessmentStatus.NotReady);
        notifierMock.Verify(n => n.NotifyAssessmentAsync(
            It.Is<UavPms.Shared.Contracts.Events.AssessmentRealtimeEventDto>(e =>
                e.AssessmentId == assessment.Id.ToString() &&
                e.Type == "AssessmentStatusChanged" &&
                e.Status == "NotReady"),
            It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task CancelAsync_ShouldSetCancelledStatus_AndBroadcastEvent()
    {
        var managerId = Guid.NewGuid();
        var user = CreateUserMock(managerId, UserRoles.Manager);
        await using var db = CreateContext(user.Object);

        db.Users.Add(new User { Id = managerId, Status = "Active" });
        var region = new Region { Id = Guid.NewGuid(), Code = "REG-CANCEL" };
        db.Regions.Add(region);
        db.UserGeographicScopes.Add(new UserGeographicScope { UserId = managerId, RegionId = region.Id });

        var assessment = new PreMissionAssessment
        {
            Id = Guid.NewGuid(),
            ManagerId = managerId,
            RegionId = region.Id,
            Region = region,
            PlannedStart = DateTime.UtcNow.AddDays(1),
            PlannedEnd = DateTime.UtcNow.AddDays(1).AddHours(3),
            Status = PreMissionAssessmentStatus.Ready
        };
        db.PreMissionAssessments.Add(assessment);
        await db.SaveChangesAsync();

        var notifierMock = new Mock<UavPms.OperationsService.Application.Common.Interfaces.IMissionRealtimeNotifier>();
        var service = new PreMissionAssessmentService(db, user.Object, notifierMock.Object);

        var result = await service.CancelAsync(assessment.Id, "Bad weather forecast", CancellationToken.None);

        result.Status.Should().Be(PreMissionAssessmentStatus.Cancelled);
        var inDb = await db.PreMissionAssessments.FindAsync(assessment.Id);
        inDb.Should().NotBeNull();
        inDb!.Status.Should().Be(PreMissionAssessmentStatus.Cancelled);

        notifierMock.Verify(n => n.NotifyAssessmentAsync(
            It.Is<UavPms.Shared.Contracts.Events.AssessmentRealtimeEventDto>(e =>
                e.AssessmentId == assessment.Id.ToString() &&
                e.Type == "AssessmentCancelled" &&
                e.Status == "Cancelled"),
            It.IsAny<CancellationToken>()), Times.Once);
    }
}

