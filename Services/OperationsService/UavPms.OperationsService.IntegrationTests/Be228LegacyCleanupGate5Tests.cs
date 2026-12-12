using System.Net;
using System.Net.Http.Json;
using System.Reflection;
using System.Text.Json;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using NetTopologySuite.Geometries;
using UavPms.OperationsService.Application.Features.Gis.Infrastructure;
using UavPms.OperationsService.Application.Features.Missions.DTOs;
using UavPms.OperationsService.Domain.Entities;
using UavPms.OperationsService.Domain.Enums;
using UavPms.OperationsService.Infrastructure.Persistence;
using UavPms.Shared.Contracts.Constants;

namespace UavPms.OperationsService.IntegrationTests;

/// <summary>
/// BE-REQ-228 Gate 5 (InMemory + JWT thật): bỏ tiến độ theo cột, cutover, phần sót của EmergencyAlert,
/// cột/cấu hình không dùng. Nghiệp vụ: không bay bù, không kiểm tra từng cột, tiến độ chỉ theo nhiệm vụ.
/// </summary>
[Trait("Spec", "BE-REQ-228")]
public sealed class Be228LegacyCleanupGate5Tests : IDisposable
{
    private readonly Be101World _world = new();

    public void Dispose() => _world.Dispose();

    // ---------------------------------------------------------------- FR-001

    [Fact]
    [Trait("Req", "FR-001")]
    public async Task FR001_TargetInspectionRoute_IsRemoved()
    {
        var w = await SeedAsync();
        var missionId = await SeedMissionAsync(w, MissionStatus.InProgress, "F1");

        var resp = await _world.Client(w.AdminId, UserRoles.SystemAdmin).PutAsJsonAsync(
            $"/api/v1/missions/{missionId}/targets/{w.Region.TowerIds[0]}/inspection",
            new { status = "Inspected" }, Be101World.Json);

        resp.StatusCode.Should().BeOneOf(HttpStatusCode.NotFound, HttpStatusCode.MethodNotAllowed);
    }

    // ---------------------------------------------------------------- FR-002

    [Fact]
    [Trait("Req", "FR-002")]
    public void FR002_MissionTarget_HasNoPerTowerStatus()
    {
        typeof(MissionTarget).GetProperty("InspectionStatus").Should().BeNull();
        typeof(MissionTarget).GetProperty("Notes").Should().BeNull();
        typeof(MissionTarget).Assembly.GetTypes().Select(t => t.Name)
            .Should().NotContain("MissionTargetInspectionStatus");
    }

    // ---------------------------------------------------------------- FR-003

    [Fact]
    [Trait("Req", "FR-003")]
    public async Task FR003_ProjectListAndDetail_OnlyMissionProgress_AndLineTowerCount()
    {
        var w = await SeedAsync();
        await SeedProjectMissionsAsync(w, MissionStatus.Completed, MissionStatus.Completed, MissionStatus.Suspended,
            MissionStatus.Postponed, MissionStatus.Draft, MissionStatus.Cancelled);
        var manager = _world.Client(w.ManagerId, UserRoles.Manager);

        var detailResp = await manager.GetAsync($"/api/v1/projects/{w.Region.ProjectId}");
        detailResp.StatusCode.Should().Be(HttpStatusCode.OK, await detailResp.Content.ReadAsStringAsync());
        var detail = (await Be101World.ReadJsonAsync(detailResp)).GetProperty("data");
        AssertMissionProgressOnly(detail);
        foreach (var tower in detail.GetProperty("towers").EnumerateArray())
        {
            tower.TryGetProperty("isInspected", out _).Should().BeFalse();
            tower.TryGetProperty("lastConfirmedAt", out _).Should().BeFalse();
        }

        var listResp = await manager.GetAsync($"/api/v1/projects?regionId={w.Region.RegionId}");
        listResp.StatusCode.Should().Be(HttpStatusCode.OK, await listResp.Content.ReadAsStringAsync());
        var items = (await Be101World.ReadJsonAsync(listResp)).GetProperty("data").GetProperty("items");
        var item = items.EnumerateArray().Single(p => p.GetProperty("id").GetGuid() == w.Region.ProjectId);
        AssertMissionProgressOnly(item);
    }

    // ---------------------------------------------------------------- FR-004 / FR-010 (DTO)

    [Fact]
    [Trait("Req", "FR-004")]
    public async Task FR004_MissionDetail_HasNoTowerProgress_RouteData_Schedule_EmergencyAlert()
    {
        var w = await SeedAsync();
        var missionId = await SeedMissionAsync(w, MissionStatus.InProgress, "F4");

        var resp = await _world.Client(w.ManagerId, UserRoles.Manager).GetAsync($"/api/v1/missions/{missionId}");
        resp.StatusCode.Should().Be(HttpStatusCode.OK, await resp.Content.ReadAsStringAsync());
        var data = (await Be101World.ReadJsonAsync(resp)).GetProperty("data");

        foreach (var removed in new[] { "showsTowerProgress", "routeData", "scheduleId", "scheduleName" })
            data.TryGetProperty(removed, out _).Should().BeFalse($"BE-REQ-228 bỏ {removed}");
        var targets = data.GetProperty("targets").EnumerateArray().ToList();
        targets.Should().NotBeEmpty();
        foreach (var target in targets)
        {
            target.TryGetProperty("inspectionStatus", out _).Should().BeFalse();
            target.TryGetProperty("notes", out _).Should().BeFalse();
            target.TryGetProperty("towerId", out _).Should().BeTrue();
            target.TryGetProperty("sequence", out _).Should().BeTrue();
        }
    }

    // ---------------------------------------------------------------- FR-005

    [Fact]
    [Trait("Req", "FR-005")]
    public async Task FR005_CutoverConfig_IsIgnored_OldClosedProjectUsesMissionProgress()
    {
        var configuration = _world.Factory.Services.GetRequiredService<IConfiguration>();
        configuration["InspectionProjects:MissionProgressCutoverUtc"] = DateTimeOffset.UtcNow.AddHours(-1).ToString("O");
        var w = await SeedAsync();
        await SeedProjectMissionsAsync(w, MissionStatus.Completed, MissionStatus.Completed);
        await _world.WithDbAsync(async db =>
        {
            var project = await db.InspectionProjects.SingleAsync(p => p.Id == w.Region.ProjectId);
            project.Status = InspectionProjectStatus.Completed;
            project.ClosedAt = DateTime.UtcNow.AddDays(-2); // đóng trước mốc cutover cũ
            await db.SaveChangesAsync();
        });

        var detail = (await Be101World.ReadJsonAsync(
            await _world.Client(w.ManagerId, UserRoles.Manager).GetAsync($"/api/v1/projects/{w.Region.ProjectId}"))).GetProperty("data");

        detail.GetProperty("missionProgressPercent").GetDouble().Should().Be(100.0);
        detail.GetProperty("completedMissionCount").GetInt32().Should().Be(2);
        typeof(ApplicationDbContext).Assembly.GetTypes().Select(t => t.Name)
            .Should().NotContain("ProjectMissionProgressCutover");
    }

    // ---------------------------------------------------------------- FR-008 (Ops/Shared)

    [Fact]
    [Trait("Req", "FR-008")]
    public void FR008_NoEmergencyAlertLeftovers_InOpsAndShared()
    {
        var opsTypes = typeof(MissionDto).Assembly.GetTypes();
        opsTypes.SelectMany(t => t.GetProperties(BindingFlags.Public | BindingFlags.Instance))
            .Select(p => p.Name).Should().NotContain("EmergencyAlertId");
        opsTypes.Select(t => t.Name).Should().NotContain("GisAlertDto");
        typeof(GisInfrastructureResponse).GetProperty("Alerts").Should().BeNull("bỏ lớp cảnh báo khẩn trên GIS");
        typeof(UserRoles).Assembly.GetTypes().Select(t => t.Name)
            .Should().NotContain("EmergencyAlertStatus");
    }

    // ---------------------------------------------------------------- FR-011

    [Fact]
    [Trait("Req", "FR-011")]
    public void FR011_Repo_HasNoMockAiConfig()
    {
        var root = FindRepoRoot();
        foreach (var compose in Directory.GetFiles(root, "docker-compose*.yml"))
            File.ReadAllText(compose).Should().NotContain("MockAI__Enabled", compose);
        File.ReadAllText(Path.Combine(root, "docs", "service-architecture.md"))
            .Should().NotContainEquivalentOf("Mock AI");
    }

    // ---------------------------------------------------------------- FR-012

    [Fact]
    [Trait("Req", "FR-012")]
    public async Task FR012_UpdateMission_WithRemovedFields_IsNot500()
    {
        var w = await SeedAsync();
        var missionId = await SeedMissionAsync(w, MissionStatus.Draft, "F12");

        var resp = await _world.Client(w.ManagerId, UserRoles.Manager).PutAsJsonAsync($"/api/v1/missions/{missionId}", new
        {
            title = "Đổi tên",
            description = "Mô tả",
            routeData = "{}",
            scheduleId = Guid.NewGuid(),
            inspectionStatus = "Inspected"
        }, Be101World.Json);

        resp.StatusCode.Should().NotBe(HttpStatusCode.InternalServerError, await resp.Content.ReadAsStringAsync());
    }

    // ---------------------------------------------------------------- HC-01

    [Fact]
    [Trait("Req", "HC-01")]
    public async Task HC01_ProjectAndMissionReads_Keep401_404OtherRegion()
    {
        var w = await SeedAsync();
        var other = await _world.SeedRegionAsync();
        var outsider = await _world.SeedUserAsync([UserRoles.Manager], other.RegionId);
        var missionId = await SeedMissionAsync(w, MissionStatus.InProgress, "H1");

        (await _world.Factory.CreateClient().GetAsync($"/api/v1/projects/{w.Region.ProjectId}"))
            .StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await _world.Client(outsider, UserRoles.Manager).GetAsync($"/api/v1/projects/{w.Region.ProjectId}"))
            .StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await _world.Factory.CreateClient().GetAsync($"/api/v1/missions/{missionId}"))
            .StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await _world.Client(outsider, UserRoles.Manager).GetAsync($"/api/v1/missions/{missionId}"))
            .StatusCode.Should().BeOneOf(HttpStatusCode.Forbidden, HttpStatusCode.NotFound);
    }

    // ---------------------------------------------------------------- Helpers

    private sealed record World(Be101World.RegionSeed Region, Guid ManagerId, Guid AdminId);

    private async Task<World> SeedAsync()
    {
        var region = await _world.SeedRegionAsync();
        var manager = await _world.SeedUserAsync([UserRoles.Manager], region.RegionId);
        var admin = await _world.SeedUserAsync([UserRoles.SystemAdmin]);
        // Thêm 1 cột ngừng hoạt động trên cùng tuyến: towerCount chỉ đếm cột hoạt động.
        await _world.WithDbAsync(async db =>
        {
            var lineId = await db.Towers.Where(t => t.Id == region.TowerIds[0]).Select(t => t.TransmissionLineId).SingleAsync();
            db.Towers.Add(new Tower
            {
                RegionId = region.RegionId,
                TransmissionLineId = lineId,
                SequenceOrder = 3,
                TowerCode = $"T-OFF-{Guid.NewGuid():N}"[..14],
                IsActive = false,
                Geom = new Point(105.85, 21.05) { SRID = 4326 }
            });
            var project = await db.InspectionProjects.SingleAsync(p => p.Id == region.ProjectId);
            project.ManagerId = manager;
            await db.SaveChangesAsync();
        });
        return new World(region, manager, admin);
    }

    private Task<Guid> SeedMissionAsync(World w, MissionStatus status, string tag) =>
        _world.WithDbAsync(async db =>
        {
            var mission = new Mission
            {
                MissionCode = $"MS-228-{tag}-{Guid.NewGuid():N}"[..20],
                Title = $"BE-REQ-228 {tag}",
                ManagerId = w.ManagerId,
                RegionId = w.Region.RegionId,
                ProjectId = w.Region.ProjectId,
                Status = status,
                PlannedStart = DateTime.UtcNow.AddDays(1),
                PlannedEnd = DateTime.UtcNow.AddDays(1).AddHours(3)
            };
            for (var i = 0; i < w.Region.TowerIds.Count; i++)
                mission.MissionTargets.Add(new MissionTarget { MissionId = mission.Id, TowerId = w.Region.TowerIds[i], Sequence = i + 1 });
            db.Missions.Add(mission);
            await db.SaveChangesAsync();
            return mission.Id;
        });

    private Task SeedProjectMissionsAsync(World w, params MissionStatus[] statuses) =>
        _world.WithDbAsync(async db =>
        {
            foreach (var status in statuses)
            {
                db.Missions.Add(new Mission
                {
                    MissionCode = $"MS-228-{Guid.NewGuid():N}"[..20],
                    Title = "Nhiệm vụ dự án",
                    ManagerId = w.ManagerId,
                    RegionId = w.Region.RegionId,
                    ProjectId = w.Region.ProjectId,
                    Status = status,
                    EndedAt = status == MissionStatus.Completed ? DateTime.UtcNow.AddHours(-1) : null
                });
            }
            await db.SaveChangesAsync();
        });

    private static void AssertMissionProgressOnly(JsonElement project)
    {
        foreach (var removed in new[] { "progressBasis", "totalScopeTowerCount", "inspectedTowerCount", "progressPercent" })
            project.TryGetProperty(removed, out _).Should().BeFalse($"BE-REQ-228 bỏ {removed}");
        project.GetProperty("towerCount").GetInt32().Should().Be(2);
        project.GetProperty("completedMissionCount").GetInt32().Should().Be(2);
        project.GetProperty("eligibleMissionCount").GetInt32().Should().Be(4);
        project.GetProperty("missionProgressPercent").GetDouble().Should().Be(50.0);
    }

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "UavPms.sln")))
            dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("Không tìm thấy UavPms.sln");
    }
}
