using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Moq;
using UavPms.OperationsService.Application.Common.Exceptions;
using UavPms.OperationsService.Application.Features.Assessments;
using UavPms.OperationsService.Application.Features.Assessments.DTOs;
using UavPms.OperationsService.Application.Features.Drones.DTOs;
using UavPms.OperationsService.Domain.Entities;
using UavPms.OperationsService.Domain.Enums;
using UavPms.OperationsService.Domain.Interfaces.Services;
using UavPms.OperationsService.Infrastructure.Persistence;
using UavPms.OperationsService.Infrastructure.Services;
using UavPms.Shared.Contracts.Constants;
using Xunit;

namespace UavPms.OperationsService.Tests.Features.Drones;

public class UavManagementServiceTests
{
    private static Mock<ICurrentUserServices> CreateUserMock(Guid userId, string role)
    {
        var mock = new Mock<ICurrentUserServices>();
        mock.SetupGet(u => u.UserId).Returns(userId);
        mock.SetupGet(u => u.IsAuthenticated).Returns(true);
        mock.SetupGet(u => u.Roles).Returns(new[] { role });
        return mock;
    }

    private static ApplicationDbContext CreateContext(ICurrentUserServices currentUser)
    {
        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseInMemoryDatabase(databaseName: $"UAV_TestDb_{Guid.NewGuid()}")
            .Options;
        return new ApplicationDbContext(options, currentUser);
    }

    /// <summary>Gán một vùng mới cho người dùng; thao tác Drone được giới hạn theo vùng (spec §4).</summary>
    private static async Task<Guid> GrantRegionAsync(ApplicationDbContext db, Guid userId)
    {
        var regionId = Guid.NewGuid();
        db.Regions.Add(new Region
        {
            Id = regionId,
            Code = $"W-{regionId:N}"[..10],
            Name = "Operational Ward",
            Type = RegionTypes.Ward,
            IsActive = true
        });
        db.UserGeographicScopes.Add(new UserGeographicScope { Id = Guid.NewGuid(), UserId = userId, RegionId = regionId });
        await db.SaveChangesAsync();
        return regionId;
    }

    [Fact]
    public async Task CreateDroneAsync_ValidRequest_CreatesUavSuccessfully()
    {
        var managerId = Guid.NewGuid();
        var userMock = CreateUserMock(managerId, UserRoles.Manager);
        await using var db = CreateContext(userMock.Object);
        var inspectionMock = new Mock<IDroneTechnicalInspectionService>();
        var service = new UavManagementService(db, userMock.Object, inspectionMock.Object);
        var regionId = await GrantRegionAsync(db, managerId);

        var request = new CreateUavRequest
        {
            AssignedRegionId = regionId,
            Code = "UAV-101",
            Name = "Survey Hexacopter 01",
            Model = "DJI Matrice 350 RTK",
            Category = "Hexacopter",
            SerialNumber = "SN-M350-9921",
            FlightEnduranceMinutes = 45.0,
            OperationalRangeKm = 20.0,
            CameraPayloadInfo = "Zenmuse H20N Starlight Night Vision",
            BatteryLevel = 98.0
        };

        var result = await service.CreateDroneAsync(request, CancellationToken.None);

        result.Should().NotBeNull();
        result.Code.Should().Be("UAV-101");
        result.Name.Should().Be("Survey Hexacopter 01");
        result.FlightEnduranceMinutes.Should().Be(45.0);
        result.OperationalRangeKm.Should().Be(20.0);
        result.OperationalStatus.Should().Be("AVAILABLE");
        result.TechnicalHealth.Should().Be("UNKNOWN");

        var dbDrone = await db.Uavs.SingleOrDefaultAsync(x => x.UavCode == "UAV-101");
        dbDrone.Should().NotBeNull();
        dbDrone!.Name.Should().Be("Survey Hexacopter 01");
        dbDrone.BatteryLevel.Should().Be(98);
    }

    [Fact]
    public async Task CreateDrone_UnknownBatteryStaysNull_RealZeroStaysZero()
    {
        var managerId = Guid.NewGuid();
        var userMock = CreateUserMock(managerId, UserRoles.Manager);
        await using var db = CreateContext(userMock.Object);
        var service = new UavManagementService(db, userMock.Object, Mock.Of<IDroneTechnicalInspectionService>());
        var regionId = await GrantRegionAsync(db, managerId);

        var unknown = await service.CreateDroneAsync(new CreateUavRequest
            { Code = "UAV-NO-BATTERY", Name = "No battery", Model = "M300", AssignedRegionId = regionId });
        var empty = await service.CreateDroneAsync(new CreateUavRequest
            { Code = "UAV-EMPTY-BATTERY", Name = "Empty battery", Model = "M300", AssignedRegionId = regionId, BatteryLevel = 0 });

        unknown.BatteryLevel.Should().BeNull();
        empty.BatteryLevel.Should().Be(0);
        (await db.Uavs.SingleAsync(d => d.Id == unknown.Id)).BatteryLevel.Should().BeNull();
        (await db.Uavs.SingleAsync(d => d.Id == empty.Id)).BatteryLevel.Should().Be(0);
    }

    [Fact]
    public async Task CreateDroneAsync_DuplicateCode_ThrowsBusinessRuleException()
    {
        var managerId = Guid.NewGuid();
        var userMock = CreateUserMock(managerId, UserRoles.Manager);
        await using var db = CreateContext(userMock.Object);
        var inspectionMock = new Mock<IDroneTechnicalInspectionService>();
        var service = new UavManagementService(db, userMock.Object, inspectionMock.Object);

        var regionId = await GrantRegionAsync(db, managerId);
        db.Uavs.Add(new Uav { Id = Guid.NewGuid(), UavCode = "UAV-001", Name = "Drone 1", Model = "M300", AssignedRegionId = regionId });
        await db.SaveChangesAsync();

        var request = new CreateUavRequest
        {
            AssignedRegionId = regionId,
            Code = "uav-001",
            Name = "Duplicate Drone",
            Model = "M300"
        };

        var act = async () => await service.CreateDroneAsync(request, CancellationToken.None);
        await act.Should().ThrowAsync<BusinessRuleException>()
            .WithMessage("*đã tồn tại*");
    }

    [Fact]
    public async Task UpdateDroneAsync_UpdatesFieldsAndIncrementsVersion()
    {
        var managerId = Guid.NewGuid();
        var userMock = CreateUserMock(managerId, UserRoles.Manager);
        await using var db = CreateContext(userMock.Object);
        var inspectionMock = new Mock<IDroneTechnicalInspectionService>();
        var service = new UavManagementService(db, userMock.Object, inspectionMock.Object);

        var droneId = Guid.NewGuid();
        var regionId = await GrantRegionAsync(db, managerId);
        var drone = new Uav
        {
            Id = droneId,
            AssignedRegionId = regionId,
            UavCode = "UAV-002",
            Name = "Original Name",
            Model = "M300",
            OperationalStatus = DroneOperationalStatus.Available,
            TechnicalHealth = TechnicalHealth.Healthy,
            Version = 1
        };
        db.Uavs.Add(drone);
        await db.SaveChangesAsync();

        var updateReq = new UpdateUavRequest
        {
            Name = "Updated Inspection Drone 02",
            OperationalStatus = DroneOperationalStatus.Maintenance,
            TechnicalHealth = TechnicalHealth.Warning,
            FlightEnduranceMinutes = 40.0
        };

        var result = await service.UpdateDroneAsync(droneId, updateReq, CancellationToken.None);

        result.Name.Should().Be("Updated Inspection Drone 02");
        result.OperationalStatus.Should().Be("MAINTENANCE");
        result.TechnicalHealth.Should().Be("WARNING");
        result.FlightEnduranceMinutes.Should().Be(40.0);

        var refreshed = await db.Uavs.FindAsync(droneId);
        refreshed!.Version.Should().BeGreaterThan(1);
    }

    [Fact]
    public async Task DeleteDroneAsync_SoftDeletesAndDeactivatesFlightController()
    {
        var managerId = Guid.NewGuid();
        var userMock = CreateUserMock(managerId, UserRoles.Manager);
        await using var db = CreateContext(userMock.Object);
        var inspectionMock = new Mock<IDroneTechnicalInspectionService>();
        var service = new UavManagementService(db, userMock.Object, inspectionMock.Object);

        var droneId = Guid.NewGuid();
        var regionId = await GrantRegionAsync(db, managerId);
        var drone = new Uav { Id = droneId, UavCode = "UAV-003", Name = "Drone 3", Model = "M300", AssignedRegionId = regionId };
        var fc = new DroneFlightController
        {
            Id = Guid.NewGuid(),
            DroneId = droneId,
            FlightControllerUid = "FC-UID-333",
            UnpairedAt = null
        };
        drone.FlightControllers.Add(fc);
        db.Uavs.Add(drone);
        await db.SaveChangesAsync();

        var deleted = await service.DeleteDroneAsync(droneId, CancellationToken.None);
        deleted.Should().BeTrue();

        var refreshedDrone = await db.Uavs.FindAsync(droneId);
        refreshedDrone!.IsDeleted.Should().BeFalse();
        refreshedDrone.OperationalStatus.Should().Be(DroneOperationalStatus.Unavailable);

        var refreshedFc = await db.DroneFlightControllers.FindAsync(fc.Id);
        refreshedFc!.UnpairedAt.Should().NotBeNull();
    }

    [Fact]
    public async Task GetDronesAsync_FilterBySearchAndStatus_ReturnsFilteredResults()
    {
        var userId = Guid.NewGuid();
        var userMock = CreateUserMock(userId, UserRoles.Inspector);
        await using var db = CreateContext(userMock.Object);
        var inspectionMock = new Mock<IDroneTechnicalInspectionService>();
        var service = new UavManagementService(db, userMock.Object, inspectionMock.Object);

        var regionId = await GrantRegionAsync(db, userId);
        db.Uavs.AddRange(
            new Uav { Id = Guid.NewGuid(), UavCode = "UAV-101", Name = "Hexa Alpha", Model = "M300", OperationalStatus = DroneOperationalStatus.Available, TechnicalHealth = TechnicalHealth.Healthy, AssignedRegionId = regionId },
            new Uav { Id = Guid.NewGuid(), UavCode = "UAV-102", Name = "Quad Beta", Model = "Air3", OperationalStatus = DroneOperationalStatus.Maintenance, TechnicalHealth = TechnicalHealth.Critical, AssignedRegionId = regionId },
            new Uav { Id = Guid.NewGuid(), UavCode = "UAV-103", Name = "Hexa Gamma", Model = "M350", OperationalStatus = DroneOperationalStatus.Available, TechnicalHealth = TechnicalHealth.Warning, AssignedRegionId = regionId }
        );
        await db.SaveChangesAsync();

        var results = await service.GetDronesAsync(search: "Hexa", availableOnly: true, ct: CancellationToken.None);
        results.Should().HaveCount(2);
        results.Select(x => x.Code).Should().Contain(new[] { "UAV-101", "UAV-103" });
    }

    [Fact]
    public async Task Technician_CannotCreateUpdateOrDeleteDrone_EvenInOwnRegion()
    {
        // BD-06 thay kỳ vọng cũ (Technician CRUD Drone trong vùng): dữ liệu gốc UAV chỉ Manager/SystemAdmin; Technician làm BIST/FC.
        var techId = Guid.NewGuid();
        var userMock = CreateUserMock(techId, UserRoles.Technician);
        await using var db = CreateContext(userMock.Object);
        var service = new UavManagementService(db, userMock.Object, new Mock<IDroneTechnicalInspectionService>().Object);
        var regionId = await GrantRegionAsync(db, techId);
        var drone = new Uav { Id = Guid.NewGuid(), UavCode = "UAV-T01", Name = "Tech Drone", Model = "M300", AssignedRegionId = regionId };
        db.Uavs.Add(drone);
        await db.SaveChangesAsync();

        var create = () => service.CreateDroneAsync(new CreateUavRequest { Code = "UAV-T02", Name = "New", Model = "M300", AssignedRegionId = regionId });
        var update = () => service.UpdateDroneAsync(drone.Id, new UpdateUavRequest { Name = "Renamed" });
        var delete = () => service.DeleteDroneAsync(drone.Id);

        await create.Should().ThrowAsync<ForbiddenException>().WithMessage("INSUFFICIENT_PERMISSIONS");
        await update.Should().ThrowAsync<ForbiddenException>().WithMessage("INSUFFICIENT_PERMISSIONS");
        await delete.Should().ThrowAsync<ForbiddenException>().WithMessage("INSUFFICIENT_PERMISSIONS");
        (await db.Uavs.SingleAsync()).Name.Should().Be("Tech Drone");
    }

    [Fact]
    public async Task Manager_CannotCreateDroneInRegionOutsideScope()
    {
        var managerId = Guid.NewGuid();
        var userMock = CreateUserMock(managerId, UserRoles.Manager);
        await using var db = CreateContext(userMock.Object);
        var service = new UavManagementService(db, userMock.Object, new Mock<IDroneTechnicalInspectionService>().Object);
        await GrantRegionAsync(db, managerId);

        var act = () => service.CreateDroneAsync(
            new CreateUavRequest { Code = "UAV-X01", Name = "Other", Model = "M300", AssignedRegionId = Guid.NewGuid() });

        await act.Should().ThrowAsync<ForbiddenException>().WithMessage("DRONE_ACCESS_DENIED");
        (await db.Uavs.AnyAsync()).Should().BeFalse();
    }

    [Fact]
    public async Task Technician_CannotMoveDroneToRegionOutsideScope_OrTouchDroneOfOtherRegion()
    {
        var techId = Guid.NewGuid();
        var userMock = CreateUserMock(techId, UserRoles.Technician);
        await using var db = CreateContext(userMock.Object);
        var service = new UavManagementService(db, userMock.Object, new Mock<IDroneTechnicalInspectionService>().Object);
        var ownRegion = await GrantRegionAsync(db, techId);
        var ownDrone = new Uav { Id = Guid.NewGuid(), UavCode = "UAV-OWN", Name = "Own", Model = "M300", AssignedRegionId = ownRegion };
        var otherDrone = new Uav { Id = Guid.NewGuid(), UavCode = "UAV-OTH", Name = "Other", Model = "M300", AssignedRegionId = Guid.NewGuid() };
        db.Uavs.AddRange(ownDrone, otherDrone);
        await db.SaveChangesAsync();

        var move = () => service.UpdateDroneAsync(ownDrone.Id, new UpdateUavRequest { AssignedRegionId = Guid.NewGuid() });
        var editOther = () => service.UpdateDroneAsync(otherDrone.Id, new UpdateUavRequest { Name = "x" });
        var deleteOther = () => service.DeleteDroneAsync(otherDrone.Id);

        await move.Should().ThrowAsync<ForbiddenException>();
        await editOther.Should().ThrowAsync<ForbiddenException>();
        await deleteOther.Should().ThrowAsync<ForbiddenException>();
        (await db.Uavs.FindAsync(ownDrone.Id))!.AssignedRegionId.Should().Be(ownRegion);
        (await db.Uavs.FindAsync(otherDrone.Id))!.IsDeleted.Should().BeFalse();
    }

    [Fact]
    public async Task GetDronesAsync_ListsOnlyCallerRegions_SystemAdminSeesAll()
    {
        var techId = Guid.NewGuid();
        var techMock = CreateUserMock(techId, UserRoles.Technician);
        await using var db = CreateContext(techMock.Object);
        var regionId = await GrantRegionAsync(db, techId);
        db.Uavs.AddRange(
            new Uav { Id = Guid.NewGuid(), UavCode = "UAV-IN", Name = "In", Model = "M300", AssignedRegionId = regionId },
            new Uav { Id = Guid.NewGuid(), UavCode = "UAV-OUT", Name = "Out", Model = "M300", AssignedRegionId = Guid.NewGuid() },
            new Uav { Id = Guid.NewGuid(), UavCode = "UAV-NONE", Name = "No region", Model = "M300" });
        await db.SaveChangesAsync();

        var techList = await new UavManagementService(db, techMock.Object, new Mock<IDroneTechnicalInspectionService>().Object)
            .GetDronesAsync(ct: CancellationToken.None);
        var adminMock = CreateUserMock(Guid.NewGuid(), UserRoles.SystemAdmin);
        var adminList = await new UavManagementService(db, adminMock.Object, new Mock<IDroneTechnicalInspectionService>().Object)
            .GetDronesAsync(ct: CancellationToken.None);

        techList.Select(x => x.Code).Should().BeEquivalentTo(new[] { "UAV-IN" });
        adminList.Should().HaveCount(3);
    }

    [Fact]
    public async Task GetDroneByIdAsync_OtherRegionForbidden_EvenWhenCallerIsOnMissionUsingDrone()
    {
        var inspectorId = Guid.NewGuid();
        var userMock = CreateUserMock(inspectorId, UserRoles.Inspector);
        await using var db = CreateContext(userMock.Object);
        var service = new UavManagementService(db, userMock.Object, new Mock<IDroneTechnicalInspectionService>().Object);
        var drone = new Uav { Id = Guid.NewGuid(), UavCode = "UAV-M1", Name = "Mission drone", Model = "M300", AssignedRegionId = Guid.NewGuid() };
        db.Uavs.Add(drone);
        await db.SaveChangesAsync();

        var beforeAssignment = () => service.GetDroneByIdAsync(drone.Id);
        await beforeAssignment.Should().ThrowAsync<ForbiddenException>();

        var mission = new Mission { Id = Guid.NewGuid(), UavId = drone.Id };
        mission.Assignments.Add(new MissionAssignment
        {
            Id = Guid.NewGuid(), MissionId = mission.Id, UserId = inspectorId,
            AssignmentRole = "INSPECTOR", Status = MissionAssignmentStatus.Active
        });
        db.Missions.Add(mission);
        await db.SaveChangesAsync();

        // BD-02 thay kỳ vọng cũ: assignment không thay được vùng; chỉ khi được gán vùng của Drone mới xem được.
        var afterAssignment = () => service.GetDroneByIdAsync(drone.Id);
        await afterAssignment.Should().ThrowAsync<ForbiddenException>();

        db.UserGeographicScopes.Add(new UserGeographicScope { Id = Guid.NewGuid(), UserId = inspectorId, RegionId = drone.AssignedRegionId!.Value });
        await db.SaveChangesAsync();
        (await service.GetDroneByIdAsync(drone.Id)).Code.Should().Be("UAV-M1");
    }

    [Fact]
    public async Task EstimateGisScopeDronesAsync_SingleFlightRange_ClassifiesSuitable()
    {
        var userId = Guid.NewGuid();
        var userMock = CreateUserMock(userId, UserRoles.Manager);
        await using var db = CreateContext(userMock.Object);
        var inspectionMock = new Mock<IDroneTechnicalInspectionService>();
        var service = new UavManagementService(db, userMock.Object, inspectionMock.Object);

        db.Uavs.Add(new Uav
        {
            Id = Guid.NewGuid(),
            UavCode = "UAV-001",
            Name = "Long Endurance Drone",
            FlightEnduranceMinutes = 45.0,
            OperationalRangeKm = 20.0,
            OperationalStatus = DroneOperationalStatus.Available,
            TechnicalHealth = TechnicalHealth.Healthy
        });
        await db.SaveChangesAsync();

        // 3km corridor, 5 towers -> ~16 mins total mission -> fits in 1 flight of 45 mins (36 mins effective)
        var request = new GisDroneEstimationRequest
        {
            CorridorLengthKm = 3.0,
            AssetCount = 5
        };

        var result = await service.EstimateGisScopeDronesAsync(request, CancellationToken.None);

        result.Drones.Should().HaveCount(1);
        result.Drones[0].Suitability.Should().Be("SUITABLE");
        result.Drones[0].EstimatedFlightsNeeded.Should().Be(1);
        result.Drones[0].Recommendation.Should().Contain("Một chuyến bay");
    }

    [Fact]
    public async Task EstimateGisScopeDronesAsync_LongScope_ClassifiesSuitableWithSplit()
    {
        var userId = Guid.NewGuid();
        var userMock = CreateUserMock(userId, UserRoles.Manager);
        await using var db = CreateContext(userMock.Object);
        var inspectionMock = new Mock<IDroneTechnicalInspectionService>();
        var service = new UavManagementService(db, userMock.Object, inspectionMock.Object);

        db.Uavs.Add(new Uav
        {
            Id = Guid.NewGuid(),
            UavCode = "UAV-002",
            Name = "Standard Drone",
            FlightEnduranceMinutes = 30.0,
            OperationalRangeKm = 10.0,
            OperationalStatus = DroneOperationalStatus.Available,
            TechnicalHealth = TechnicalHealth.Healthy
        });
        await db.SaveChangesAsync();

        // 12km corridor, 25 towers -> ~95 mins mission -> requires 4 flights
        var request = new GisDroneEstimationRequest
        {
            CorridorLengthKm = 12.0,
            AssetCount = 25
        };

        var result = await service.EstimateGisScopeDronesAsync(request, CancellationToken.None);

        result.Drones[0].Suitability.Should().Be("SUITABLE_WITH_SPLIT");
        result.Drones[0].EstimatedFlightsNeeded.Should().BeGreaterThan(1);
        result.Drones[0].Recommendation.Should().Contain("chia thành");
    }

    [Fact]
    public async Task EstimateGisScopeDronesAsync_CriticalTechnicalHealth_ReportedSeparatelyFromSuitability()
    {
        var userId = Guid.NewGuid();
        var userMock = CreateUserMock(userId, UserRoles.Manager);
        await using var db = CreateContext(userMock.Object);
        var inspectionMock = new Mock<IDroneTechnicalInspectionService>();
        var service = new UavManagementService(db, userMock.Object, inspectionMock.Object);

        db.Uavs.Add(new Uav
        {
            Id = Guid.NewGuid(),
            UavCode = "UAV-004",
            Name = "Damaged Drone",
            FlightEnduranceMinutes = 30.0,
            OperationalRangeKm = 10.0,
            OperationalStatus = DroneOperationalStatus.Available,
            TechnicalHealth = TechnicalHealth.Critical
        });
        await db.SaveChangesAsync();

        var request = new GisDroneEstimationRequest { CorridorLengthKm = 2.0, AssetCount = 4 };
        var result = await service.EstimateGisScopeDronesAsync(request, CancellationToken.None);

        // BR-20/BR-21: suitability judges only the scope; the health problem is reported in IsTechnicallyReady.
        result.Drones[0].Suitability.Should().Be("SUITABLE");
        result.Drones[0].IsTechnicallyReady.Should().BeFalse();
        result.Drones[0].TechnicalHealth.Should().Be("Critical");
    }

    [Fact]
    public async Task SubmitBasicTechnicalCheckAsync_InvokesInspectionServiceWithChecklist()
    {
        var techId = Guid.NewGuid();
        var userMock = CreateUserMock(techId, UserRoles.Technician);
        await using var db = CreateContext(userMock.Object);

        var droneId = Guid.NewGuid();
        db.Uavs.Add(new Uav
        {
            Id = droneId,
            UavCode = "UAV-005",
            Name = "Inspection Drone 05",
            BatteryLevel = 90.0,
            OperationalStatus = DroneOperationalStatus.Available
        });
        await db.SaveChangesAsync();

        var inspectionMock = new Mock<IDroneTechnicalInspectionService>();
        inspectionMock.Setup(x => x.SubmitInspectionAsync(It.IsAny<DroneInspectionSubmitRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new DroneTechnicalInspection
            {
                Id = Guid.NewGuid(),
                DroneId = droneId,
                Status = DroneTechnicalInspectionStatus.Passed,
                Health = TechnicalHealth.Healthy,
                CompletedAt = DateTime.UtcNow,
                ValidUntil = DateTime.UtcNow.AddDays(7)
            });

        var service = new UavManagementService(db, userMock.Object, inspectionMock.Object);

        var checkRequest = new BasicTechnicalCheckRequest
        {
            FrameBodyPassed = true,
            PropellersPassed = true,
            MotorsPassed = true,
            CameraPayloadPassed = true,
            BatteryPassed = true,
            BatteryPercent = 90,
            BatteryVoltage = 24.5m,
            GpsPassed = true,
            GpsSatelliteCount = 20,
            CommunicationPassed = true,
            FlightControllerPassed = true,
            FlightControllerUid = "BF-F405-A1B2C3D4"
        };

        var result = await service.SubmitBasicTechnicalCheckAsync(droneId, checkRequest, CancellationToken.None);

        result.Should().NotBeNull();
        result.Status.Should().Be("Passed");
        result.Health.Should().Be("Healthy");

        inspectionMock.Verify(x => x.SubmitInspectionAsync(
            It.Is<DroneInspectionSubmitRequest>(r =>
                r.DroneId == droneId &&
                r.FlightControllerUid == "BF-F405-A1B2C3D4" &&
                // 8 hạng mục checklist + BATTERY_VOLTAGE (BRL-04: điện áp client gửi được giữ như số đo riêng)
                r.Metrics!.Count == 9),
            It.IsAny<CancellationToken>()), Times.Once);
    }
}
