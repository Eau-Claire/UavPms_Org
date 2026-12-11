using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using NetTopologySuite.Geometries;
using UavPms.OperationsService.Application.Common.Exceptions;
using UavPms.OperationsService.Application.Features.Drones.DTOs;
using UavPms.OperationsService.Application.Features.Missions.DTOs;
using UavPms.OperationsService.Domain.Entities;
using UavPms.OperationsService.Domain.Enums;
using UavPms.OperationsService.Domain.Interfaces.Services;
using UavPms.OperationsService.Infrastructure.Authorization;
using UavPms.OperationsService.Infrastructure.Persistence;
using UavPms.OperationsService.Infrastructure.Repositories;
using UavPms.OperationsService.Infrastructure.Services;
using UavPms.Shared.Contracts.Constants;

namespace UavPms.OperationsService.IntegrationTests;

/// <summary>
/// BE-REQ-005 batch Operations/SignalR trên PostgreSQL thật: FR-001 (xem nhiệm vụ: vùng trực tiếp; role hiện trường cần
/// assignment khớp role + vùng), FR-002 (duyệt cần vùng), FR-009 (telemetry REST/Hub + thu hồi kết nối đang mở),
/// FR-010 (UAV master data chỉ Manager/Admin; mọi role trong vùng đọc MF01).
/// </summary>
[Collection(PostgresCollection.Name)]
public sealed class Be005OpsAccessTests
{
    private readonly PostgresFixture _pg;

    public Be005OpsAccessTests(PostgresFixture pg) => _pg = pg;

    private static ICurrentUserServices User(Guid userId, params string[] roles)
    {
        var current = new Mock<ICurrentUserServices>();
        current.SetupGet(u => u.UserId).Returns(userId);
        current.SetupGet(u => u.IsAuthenticated).Returns(true);
        current.SetupGet(u => u.Roles).Returns(roles);
        return current.Object;
    }

    /// <summary>
    /// Vùng A (site: Manager/Inspector/Analyst/Technician có vùng A), vùng cha P + vùng con C, nhiệm vụ A (người tạo không có vùng),
    /// nhiệm vụ C, nhiệm vụ không vùng; Drone vùng A gắn nhiệm vụ A đang bay.
    /// </summary>
    private sealed record World(
        Mf01Seed.Site Site, Guid MissionA, Guid MissionChild, Guid MissionNoRegion, Guid DroneA, string DroneCode,
        Guid Creator, Guid ManagerParentOnly, Guid AnalystAssignedNoRegion, Guid AnalystRegionOnly, Guid TechnicianAssignedAsAnalyst, Guid OtherRegionInspector);

    private async Task<World> SeedAsync()
    {
        await using var db = _pg.CreateContext();
        var site = await Mf01Seed.SeedSiteAsync(db);
        var parent = new Region { Id = Guid.NewGuid(), Code = $"P-{site.Tag}", Name = "Parent", Type = "Province" };
        var child = new Region { Id = Guid.NewGuid(), Code = $"C-{site.Tag}", Name = "Child", Type = "District", ParentId = parent.Id };
        var other = new Region { Id = Guid.NewGuid(), Code = $"O-{site.Tag}", Name = "Other", Type = "Province" };
        db.Regions.AddRange(parent, child, other);
        await db.SaveChangesAsync();

        var creator = await Mf01Seed.InsertUserAsync(db, site.Tag, UserRoles.Manager);
        var managerParent = await Mf01Seed.InsertUserAsync(db, site.Tag, UserRoles.Manager);
        var analystNoRegion = await Mf01Seed.InsertUserAsync(db, site.Tag, UserRoles.Analyst);
        var analystRegionOnly = await Mf01Seed.InsertUserAsync(db, site.Tag, UserRoles.Analyst);
        var techAsAnalyst = await Mf01Seed.InsertUserAsync(db, site.Tag, UserRoles.Technician);
        var otherInspector = await Mf01Seed.InsertUserAsync(db, site.Tag, UserRoles.Inspector);
        await Mf01Seed.AddScopeAsync(db, managerParent, parent.Id);
        await Mf01Seed.AddScopeAsync(db, analystRegionOnly, site.RegionId);
        await Mf01Seed.AddScopeAsync(db, techAsAnalyst, site.RegionId);
        await Mf01Seed.AddScopeAsync(db, otherInspector, other.Id);

        var droneId = await Mf01Seed.AddDroneAsync(db, site.Tag, "B005", regionId: site.RegionId);
        var droneCode = await db.Uavs.Where(u => u.Id == droneId).Select(u => u.UavCode).SingleAsync();

        Mission NewMission(string code, Guid? regionId) => new()
        {
            Id = Guid.NewGuid(), MissionCode = $"MS-{code}-{site.Tag}", Title = code, ManagerId = creator, RegionId = regionId, Status = MissionStatus.InProgress
        };
        var missionA = NewMission("A", site.RegionId);
        missionA.UavId = droneId;
        var missionChild = NewMission("C", child.Id);
        var missionNoRegion = NewMission("N", null);
        db.Missions.AddRange(missionA, missionChild, missionNoRegion);

        void Assign(Guid userId, string role) => db.MissionAssignments.Add(new MissionAssignment
        {
            MissionId = missionA.Id, UserId = userId, AssignmentRole = role, Status = MissionAssignmentStatus.Active, AssignedById = creator
        });
        Assign(site.InspectorId, MissionAssignment.InspectorRole);
        Assign(site.AnalystId, MissionAssignment.AnalystRole);
        Assign(site.TechnicianId, MissionAssignment.TechnicianRole);
        Assign(analystNoRegion, MissionAssignment.AnalystRole);
        Assign(techAsAnalyst, MissionAssignment.AnalystRole);
        Assign(otherInspector, MissionAssignment.InspectorRole);
        await db.SaveChangesAsync();

        return new World(site, missionA.Id, missionChild.Id, missionNoRegion.Id, droneId, droneCode,
            creator, managerParent, analystNoRegion, analystRegionOnly, techAsAnalyst, otherInspector);
    }

    private async Task<bool> CanViewMissionAsync(Guid missionId, ICurrentUserServices user)
    {
        await using var db = _pg.CreateContext(user);
        return await new MissionRepository(db).CurrentUserCanViewAsync(missionId, CancellationToken.None);
    }

    [Fact]
    public async Task FR002_MissionVisibility_DirectRegionOrMatchingAssignmentForFieldRoles()
    {
        if (!_pg.Available) return;
        var w = await SeedAsync();
        var s = w.Site;

        // Manager: theo vùng trực tiếp, không cần là người tạo; không kế thừa vùng con; nhiệm vụ không vùng bị chặn.
        (await CanViewMissionAsync(w.MissionA, User(s.ManagerId, UserRoles.Manager))).Should().BeTrue();
        (await CanViewMissionAsync(w.MissionNoRegion, User(s.ManagerId, UserRoles.Manager))).Should().BeFalse();
        (await CanViewMissionAsync(w.MissionA, User(w.Creator, UserRoles.Manager))).Should().BeFalse("người tạo không có vùng");
        (await CanViewMissionAsync(w.MissionChild, User(w.ManagerParentOnly, UserRoles.Manager))).Should().BeFalse("vùng cha không kéo theo vùng con");

        // Vai trò thực thi được đọc theo một trong hai căn cứ độc lập.
        (await CanViewMissionAsync(w.MissionA, User(s.InspectorId, UserRoles.Inspector))).Should().BeTrue();
        (await CanViewMissionAsync(w.MissionA, User(s.AnalystId, UserRoles.Analyst))).Should().BeTrue();
        (await CanViewMissionAsync(w.MissionA, User(s.TechnicianId, UserRoles.Technician))).Should().BeTrue();
        (await CanViewMissionAsync(w.MissionA, User(w.AnalystAssignedNoRegion, UserRoles.Analyst))).Should().BeTrue("đọc qua phân công");
        (await CanViewMissionAsync(w.MissionA, User(w.AnalystRegionOnly, UserRoles.Analyst))).Should().BeTrue("đọc qua vùng");
        (await CanViewMissionAsync(w.MissionA, User(w.TechnicianAssignedAsAnalyst, UserRoles.Technician))).Should().BeTrue("đọc qua vùng dù phân công lệch role");
        (await CanViewMissionAsync(w.MissionA, User(w.AnalystAssignedNoRegion, UserRoles.Technician))).Should().BeFalse("thiếu vùng và phân công đúng role");

        (await CanViewMissionAsync(w.MissionNoRegion, User(Guid.NewGuid(), UserRoles.SystemAdmin))).Should().BeTrue();

        // Danh sách dùng cùng luật.
        await using var listDb = _pg.CreateContext(User(w.AnalystAssignedNoRegion, UserRoles.Analyst));
        var (items, _) = await new MissionRepository(listDb).GetMissionsPagedAsync(1, 100, null, null);
        items.Select(m => m.Id).Should().Contain(w.MissionA).And.NotContain(w.MissionChild);
    }

    [Fact]
    public async Task FR003_ReviewDefects_AssignedAnalystWithoutRegion_IsDenied()
    {
        if (!_pg.Available) return;
        var w = await SeedAsync();

        await using var db = _pg.CreateContext();
        var service = new MissionLifecycleService(db, User(w.AnalystAssignedNoRegion, UserRoles.Analyst));
        var act = () => service.ReviewDetectionAsync(w.MissionA, Guid.NewGuid(), new ReviewDetectionRequest("Confirmed"), CancellationToken.None);

        await act.Should().ThrowAsync<ForbiddenException>();
    }

    [Fact]
    public async Task FR001_TowerAssignment_DoesNotGrantManagerOrMismatchedRoleAccess()
    {
        if (!_pg.Available) return;
        var w = await SeedAsync();
        var towerId = w.Site.TowerIds[0];
        await using var db = _pg.CreateContext();
        db.MissionTargets.Add(new MissionTarget { MissionId = w.MissionA, TowerId = towerId, Sequence = 1 });
        await db.SaveChangesAsync();

        Task<bool> CanRead(string role) => new GeographicAccessFilter(db, User(w.OtherRegionInspector, role))
            .ApplyToTowers(db.Towers).AnyAsync(t => t.Id == towerId);

        (await CanRead(UserRoles.Manager)).Should().BeFalse();
        (await CanRead(UserRoles.Technician)).Should().BeFalse();
        (await CanRead(UserRoles.Inspector)).Should().BeTrue();
    }

    [Fact]
    public async Task FR003_ManagementRoleDoesNotPermitMismatchedInspectorAssignment()
    {
        if (!_pg.Available) return;
        var w = await SeedAsync();
        await using var db = _pg.CreateContext();
        var service = new MissionLifecycleService(db, User(w.TechnicianAssignedAsAnalyst, UserRoles.Manager, UserRoles.Inspector));

        // /confirm represents the caller's own assignment. Its role must be Inspector even for a regional Manager.
        var act = () => service.ConfirmMissionAsync(w.MissionA, null, CancellationToken.None);
        await act.Should().ThrowAsync<ForbiddenException>();
    }

    [Fact]
    public async Task DroneMasterData_ManagerOnly_AndPreMissionIsReadableByRegionalRoles()
    {
        if (!_pg.Available) return;
        var w = await SeedAsync();
        var s = w.Site;

        await using (var db = _pg.CreateContext())
        {
            var technician = User(s.TechnicianId, UserRoles.Technician);
            var service = new UavManagementService(db, technician, new DroneTechnicalInspectionService(db, technician));
            var create = () => service.CreateDroneAsync(new CreateUavRequest { Code = $"X-{s.Tag}", Name = "X", AssignedRegionId = s.RegionId });
            await create.Should().ThrowAsync<ForbiddenException>("BD-06: Technician không CRUD dữ liệu gốc UAV");
        }

        Guid assessmentId;
        await using (var db = _pg.CreateContext())
        {
            var start = DateTime.UtcNow.AddHours(1);
            var assessment = new PreMissionAssessment
            {
                Id = Guid.NewGuid(), ManagerId = w.Creator, RegionId = s.RegionId, PlannedStart = start, PlannedEnd = start.AddHours(3),
                ProposedBoundary = new Polygon(new LinearRing(new[]
                {
                    new Coordinate(105.8, 21.0), new Coordinate(105.9, 21.0), new Coordinate(105.9, 21.1), new Coordinate(105.8, 21.0)
                })) { SRID = 4326 },
                Status = PreMissionAssessmentStatus.Ready, ValidUntil = DateTime.UtcNow.AddHours(3)
            };
            db.PreMissionAssessments.Add(assessment);
            await db.SaveChangesAsync();
            assessmentId = assessment.Id;
        }

        async Task<PreMissionAssessment> ReadAsync(Guid userId, string role)
        {
            await using var db = _pg.CreateContext();
            return await new PreMissionAssessmentService(db, User(userId, role)).GetAsync(assessmentId, CancellationToken.None);
        }

        // BD-07: Inspector/Analyst/Technician có vùng đọc được; người ngoài vùng và người tạo đã mất vùng thì không.
        (await ReadAsync(s.InspectorId, UserRoles.Inspector)).Id.Should().Be(assessmentId);
        (await ReadAsync(s.TechnicianId, UserRoles.Technician)).Id.Should().Be(assessmentId);
        await FluentActions.Awaiting(() => ReadAsync(w.OtherRegionInspector, UserRoles.Inspector)).Should().ThrowAsync<ForbiddenException>();
        await FluentActions.Awaiting(() => ReadAsync(w.Creator, UserRoles.Manager)).Should().ThrowAsync<ForbiddenException>();
    }
}
