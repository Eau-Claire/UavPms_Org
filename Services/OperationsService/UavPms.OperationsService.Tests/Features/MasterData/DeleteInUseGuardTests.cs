using System;
using System.Threading.Tasks;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Moq;
using UavPms.OperationsService.Application.Common.Exceptions;
using UavPms.OperationsService.Application.Features.Assessments;
using UavPms.OperationsService.Application.Features.Regions.Commands.DeleteRegion;
using UavPms.OperationsService.Application.Features.Regions.Queries.GetRegionById;
using UavPms.OperationsService.Application.Features.Towers.Commands;
using UavPms.OperationsService.Domain.Entities;
using UavPms.OperationsService.Domain.Enums;
using UavPms.OperationsService.Domain.Interfaces.Services;
using UavPms.OperationsService.Infrastructure.Authorization;
using UavPms.OperationsService.Infrastructure.Persistence;
using UavPms.OperationsService.Infrastructure.Repositories;
using UavPms.OperationsService.Infrastructure.Services;
using UavPms.Shared.Contracts.Constants;
using Xunit;

namespace UavPms.OperationsService.Tests.Features.MasterData;

/// <summary>
/// Rà 03/12 + BE-REQ-208: không xóa mềm mà ngừng hoạt động Cột / Vùng / Drone; chặn khi còn nhiệm vụ chưa kết thúc
/// (khác Completed / Cancelled), trả RESOURCE_IN_ACTIVE_MISSION (409). Nhiệm vụ đã Completed / Cancelled không chặn.
/// </summary>
public class DeleteInUseGuardTests
{
    [Theory]
    [InlineData(MissionStatus.Draft)]
    [InlineData(MissionStatus.InProgress)]
    [InlineData(MissionStatus.Postponed)]
    public async Task Tower_TargetedByUnfinishedMission_IsNotDeleted(MissionStatus status)
    {
        var s = await SeedAsync(status);

        var act = () => new DeleteTowerCommandHandler(new TowerRepository(s.Db, new GeographicAccessFilter(s.Db, s.Admin)), new MissionRepository(s.Db), new UnitOfWork(s.Db))
            .Handle(new DeleteTowerCommand(s.TowerId), default);

        (await act.Should().ThrowAsync<BusinessRuleException>()).Which.Code.Should().Be(ConflictErrorCodes.ResourceInActiveMission);
        var stored = await s.Db.Towers.AsNoTracking().SingleAsync(t => t.Id == s.TowerId);
        stored.IsDeleted.Should().BeFalse();
        stored.IsActive.Should().BeTrue();
    }

    [Theory]
    [InlineData(MissionStatus.Completed)]
    [InlineData(MissionStatus.Cancelled)]
    public async Task Tower_OnlyInFinishedMissions_IsDeactivated(MissionStatus status)
    {
        var s = await SeedAsync(status);

        await new DeleteTowerCommandHandler(new TowerRepository(s.Db, new GeographicAccessFilter(s.Db, s.Admin)), new MissionRepository(s.Db), new UnitOfWork(s.Db))
            .Handle(new DeleteTowerCommand(s.TowerId), default);

        var stored = await s.Db.Towers.IgnoreQueryFilters().AsNoTracking().SingleAsync(t => t.Id == s.TowerId);
        stored.IsDeleted.Should().BeFalse();
        stored.IsActive.Should().BeFalse();
    }

    [Theory]
    [InlineData(MissionStatus.Confirmed, false)]
    [InlineData(MissionStatus.Completed, true)]
    public async Task Region_DeactivatedOnlyWhenNoUnfinishedMission(MissionStatus status, bool deactivated)
    {
        var s = await SeedAsync(status, deactivateAssets: deactivated);
        var repo = new RegionRepository(s.Db);
        var handler = new DeleteRegionCommandHandler(repo, new MissionRepository(s.Db), new UnitOfWork(s.Db));

        var act = () => handler.Handle(new DeleteRegionCommand(s.RegionId), default);

        if (deactivated)
            await act.Should().NotThrowAsync();
        else
            (await act.Should().ThrowAsync<BusinessRuleException>()).Which.Code.Should().Be(ConflictErrorCodes.ResourceInActiveMission);

        (await s.Db.Regions.IgnoreQueryFilters().AsNoTracking().SingleAsync(r => r.Id == s.RegionId)).IsDeleted.Should().BeFalse();
        var dto = await new GetRegionByIdQueryHandler(repo).Handle(new GetRegionByIdQuery(s.RegionId), default);
        dto.IsActive.Should().Be(!deactivated);
    }

    [Theory]
    [InlineData(MissionStatus.Ready, false)]
    [InlineData(MissionStatus.Cancelled, true)]
    public async Task Drone_DeactivatedOnlyWhenNoUnfinishedMission(MissionStatus status, bool deactivated)
    {
        var s = await SeedAsync(status);
        var service = new UavManagementService(s.Db, s.Admin, Mock.Of<IDroneTechnicalInspectionService>());

        var act = () => service.DeleteDroneAsync(s.DroneId);

        if (deactivated)
            await act.Should().NotThrowAsync();
        else
            (await act.Should().ThrowAsync<BusinessRuleException>()).Which.Code.Should().Be(ConflictErrorCodes.ResourceInActiveMission);

        var stored = await s.Db.Uavs.IgnoreQueryFilters().AsNoTracking().SingleAsync(u => u.Id == s.DroneId);
        stored.IsDeleted.Should().BeFalse();
        stored.OperationalStatus.Should().Be(deactivated ? DroneOperationalStatus.Unavailable : DroneOperationalStatus.Available);
    }

    [Fact]
    public void InUseCode_MapsToConflict()
    {
        ConflictErrorCodes.IsConflict(ConflictErrorCodes.ResourceInActiveMission).Should().BeTrue();
    }

    private sealed record Seeded(ApplicationDbContext Db, ICurrentUserServices Admin, Guid RegionId, Guid TowerId, Guid DroneId);

    private static async Task<Seeded> SeedAsync(MissionStatus missionStatus, bool deactivateAssets = false)
    {
        var admin = new Mock<ICurrentUserServices>();
        admin.SetupGet(u => u.UserId).Returns(Guid.NewGuid());
        admin.SetupGet(u => u.IsAuthenticated).Returns(true);
        admin.SetupGet(u => u.Roles).Returns(new[] { UserRoles.SystemAdmin });
        var db = new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options, admin.Object);

        var region = new Region { Id = Guid.NewGuid(), Name = "Vùng A" };
        var tower = new Tower { Id = Guid.NewGuid(), RegionId = region.Id, TowerCode = "T-DEL", IsActive = !deactivateAssets };
        var drone = new Uav
        {
            Id = Guid.NewGuid(), UavCode = "UAV-DEL", Name = "Drone", Model = "M300", AssignedRegionId = region.Id,
            OperationalStatus = deactivateAssets ? DroneOperationalStatus.Unavailable : DroneOperationalStatus.Available
        };
        var mission = new Mission
        {
            Id = Guid.NewGuid(), MissionCode = "MS-DEL", Title = "Xóa", ManagerId = Guid.NewGuid(),
            RegionId = region.Id, UavId = drone.Id, Status = missionStatus
        };
        mission.MissionTargets.Add(new MissionTarget { Id = Guid.NewGuid(), MissionId = mission.Id, TowerId = tower.Id, Sequence = 1 });
        db.AddRange(region, tower, drone, mission);
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        return new Seeded(db, admin.Object, region.Id, tower.Id, drone.Id);
    }
}
