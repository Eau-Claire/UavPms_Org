using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using UavPms.OperationsService.Domain.Entities;
using UavPms.OperationsService.Domain.Enums;
using UavPms.Shared.Contracts.Constants;

namespace UavPms.OperationsService.IntegrationTests;

/// <summary>
/// BE-REQ-226 Gate 5: dự án gắn 1 tuyến, MF01/nhiệm vụ chọn đoạn cột liền nhau trên tuyến đó, nhiệm vụ không còn span.
/// HTTP + JWT thật qua WebApplicationFactory (DB InMemory theo Be101World).
/// </summary>
[Trait("Spec", "BE-REQ-226")]
public sealed class Be226ProjectLineScopeGate5Tests : IDisposable
{
    private const string ProjectsUrl = "/api/v1/projects";
    private const string Mf01Url = "/api/v1/pre-mission-assessments";

    private readonly Be101World _world = new();

    public void Dispose() => _world.Dispose();

    // ---------------------------------------------------------------- FR-001

    [Fact]
    [Trait("Req", "FR-001")]
    public async Task FR001_CreateProject_RequiresOneActiveLineInSameRegion()
    {
        var regionW = await SeedRegionAsync("226W");
        var regionW2 = await SeedRegionAsync("226W2");
        var manager = await _world.SeedUserAsync([UserRoles.Manager], regionW);
        var admin = await _world.SeedUserAsync([UserRoles.SystemAdmin]);
        var client = _world.Client(manager, UserRoles.Manager);
        var adminClient = _world.Client(admin, UserRoles.SystemAdmin);

        var line = await CreateLineAsync(client, regionW, "LN-226-1");
        await CreateTowerAsync(client, regionW, line, "T1", 1);
        await CreateTowerAsync(client, regionW, line, "T2", 2);
        await CreateTowerAsync(client, regionW, line, "T3", 3);
        var lineOtherRegion = await CreateLineAsync(adminClient, regionW2, "LN-226-2");
        var lineInactive = await CreateLineAsync(client, regionW, "LN-226-OFF");
        await _world.WithDbAsync(async db =>
        {
            var off = await db.TransmissionLines.SingleAsync(l => l.Id == lineInactive);
            off.IsActive = false;
            await db.SaveChangesAsync();
        });

        var created = await CreateProjectAsync(client, regionW, "PRJ-226-01", line);
        created.StatusCode.Should().Be(HttpStatusCode.Created, await created.Content.ReadAsStringAsync());
        var data = (await Be101World.ReadJsonAsync(created)).GetProperty("data");
        data.GetProperty("transmissionLineId").GetGuid().Should().Be(line);
        data.GetProperty("transmissionLineCode").GetString().Should().Be("LN-226-1");
        data.GetProperty("transmissionLineName").GetString().Should().Be("Line LN-226-1");
        data.GetProperty("towerCount").GetInt32().Should().Be(3); // BE-REQ-228 FR-003 đổi tên

        await AssertErrorAsync(await CreateProjectAsync(client, regionW, "PRJ-226-02", lineOtherRegion),
            HttpStatusCode.BadRequest, "PROJECT_LINE_REGION_MISMATCH");
        await AssertErrorAsync(await CreateProjectAsync(client, regionW, "PRJ-226-03", null),
            HttpStatusCode.BadRequest, "VALIDATION_ERROR");
        await AssertErrorAsync(await CreateProjectAsync(client, regionW, "PRJ-226-04", Guid.NewGuid()),
            HttpStatusCode.NotFound, "NOT_FOUND");

        var inactiveResp = await CreateProjectAsync(client, regionW, "PRJ-226-05", lineInactive);
        inactiveResp.StatusCode.Should().Be(HttpStatusCode.BadRequest, await inactiveResp.Content.ReadAsStringAsync());

        // Hình dạng request cũ (nhiều tuyến / danh sách cột) không còn được chấp nhận.
        var legacyShape = await Be101World.PostJsonAsync(client, ProjectsUrl, new
        {
            projectCode = "PRJ-226-06",
            name = "Legacy shape",
            regionId = regionW,
            startDate = DateTime.UtcNow.AddDays(1),
            endDate = DateTime.UtcNow.AddDays(10),
            transmissionLineIds = new[] { line }
        });
        await AssertErrorAsync(legacyShape, HttpStatusCode.BadRequest, "VALIDATION_ERROR");
    }

    // ---------------------------------------------------------------- FR-002

    [Fact]
    [Trait("Req", "FR-002")]
    public async Task FR002_UpdateProjectLine_OnlyWhileDraftWithoutAssessment_AndLegacyProjectCanBeAssigned()
    {
        var regionW = await SeedRegionAsync("226F2");
        var manager = await _world.SeedUserAsync([UserRoles.Manager], regionW);
        var client = _world.Client(manager, UserRoles.Manager);
        await _world.SeedDroneAsync(regionW, TechnicalHealth.Healthy);

        var lineA = await CreateLineAsync(client, regionW, "LN-F2-A");
        await CreateTowerAsync(client, regionW, lineA, "A1", 1);
        var lineB = await CreateLineAsync(client, regionW, "LN-F2-B");
        var b1 = await CreateTowerAsync(client, regionW, lineB, "B1", 1);

        var start = DateTime.UtcNow.AddDays(1);
        var end = DateTime.UtcNow.AddDays(10);
        var projectId = await ReadIdAsync(await CreateProjectAsync(client, regionW, "PRJ-F2", lineA, start, end));

        var moveDraft = await UpdateProjectAsync(client, projectId, "PRJ-F2", regionW, start, end, lineB);
        moveDraft.StatusCode.Should().Be(HttpStatusCode.OK, await moveDraft.Content.ReadAsStringAsync());
        (await GetProjectAsync(client, projectId)).GetProperty("transmissionLineId").GetGuid().Should().Be(lineB);

        (await client.PostAsync($"{ProjectsUrl}/{projectId}/activate", null)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await Be101World.PostJsonAsync(client, Mf01Url, Mf01Payload(regionW, projectId, [b1], start.AddHours(1), start.AddHours(3))))
            .StatusCode.Should().Be(HttpStatusCode.OK);

        var moveLocked = await UpdateProjectAsync(client, projectId, "PRJ-F2", regionW, start, end, lineA);
        await AssertErrorAsync(moveLocked, HttpStatusCode.Conflict, "PROJECT_REGION_LOCKED");
        (await GetProjectAsync(client, projectId)).GetProperty("transmissionLineId").GetGuid().Should().Be(lineB);

        // Dự án legacy chưa có tuyến, chưa có MF01/nhiệm vụ mở -> được gán tuyến.
        var legacyId = await SeedLegacyProjectAsync(regionW, manager, "PRJ-F2-LEG", InspectionProjectStatus.Active);
        var assignLegacy = await UpdateProjectAsync(client, legacyId, "PRJ-F2-LEG", regionW, start, end, lineA);
        assignLegacy.StatusCode.Should().Be(HttpStatusCode.OK, await assignLegacy.Content.ReadAsStringAsync());
        (await GetProjectAsync(client, legacyId)).GetProperty("transmissionLineId").GetGuid().Should().Be(lineA);
    }

    // ---------------------------------------------------------------- FR-003

    [Fact]
    [Trait("Req", "FR-003")]
    public async Task FR003_Activate_RequiresLineWithActiveTower()
    {
        var regionW = await SeedRegionAsync("226F3");
        var manager = await _world.SeedUserAsync([UserRoles.Manager], regionW);
        var client = _world.Client(manager, UserRoles.Manager);

        var legacyDraft = await SeedLegacyProjectAsync(regionW, manager, "PRJ-F3-LEG", InspectionProjectStatus.Draft);
        await AssertErrorAsync(await client.PostAsync($"{ProjectsUrl}/{legacyDraft}/activate", null),
            HttpStatusCode.BadRequest, "PROJECT_SCOPE_REQUIRED");

        var line = await CreateLineAsync(client, regionW, "LN-F3");
        var t1 = await CreateTowerAsync(client, regionW, line, "T1", 1);
        await _world.WithDbAsync(async db =>
        {
            var tower = await db.Towers.SingleAsync(t => t.Id == t1);
            tower.IsActive = false;
            await db.SaveChangesAsync();
        });
        var projectId = await ReadIdAsync(await CreateProjectAsync(client, regionW, "PRJ-F3", line));
        await AssertErrorAsync(await client.PostAsync($"{ProjectsUrl}/{projectId}/activate", null),
            HttpStatusCode.BadRequest, "PROJECT_SCOPE_REQUIRED");

        await CreateTowerAsync(client, regionW, line, "T2", 2);
        (await client.PostAsync($"{ProjectsUrl}/{projectId}/activate", null)).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    // ---------------------------------------------------------------- FR-004

    [Fact]
    [Trait("Req", "FR-004")]
    public async Task FR004_Mf01Towers_MustBeOnProjectLine_Contiguous_AndStoredInLineOrder()
    {
        var regionW = await SeedRegionAsync("226F4");
        var manager = await _world.SeedUserAsync([UserRoles.Manager], regionW);
        var client = _world.Client(manager, UserRoles.Manager);
        await _world.SeedDroneAsync(regionW, TechnicalHealth.Healthy);

        var line = await CreateLineAsync(client, regionW, "LN-F4");
        var t = new List<Guid>();
        for (var i = 1; i <= 5; i++)
            t.Add(await CreateTowerAsync(client, regionW, line, $"T{i}", i));
        var otherLine = await CreateLineAsync(client, regionW, "LN-F4-O");
        var tOtherLine = await CreateTowerAsync(client, regionW, otherLine, "O1", 1);

        var start = DateTime.UtcNow.AddDays(1);
        var projectId = await CreateAndActivateProjectAsync(client, regionW, "PRJ-F4", line);

        // Client gửi lộn thứ tự -> BE lưu theo SequenceOrder của tuyến.
        var ok = await Be101World.PostJsonAsync(client, Mf01Url, Mf01Payload(regionW, projectId, [t[3], t[1], t[2]], start.AddHours(1), start.AddHours(3)));
        ok.StatusCode.Should().Be(HttpStatusCode.OK, await ok.Content.ReadAsStringAsync());
        var towers = (await Be101World.ReadJsonAsync(ok)).GetProperty("towers").EnumerateArray()
            .OrderBy(x => x.GetProperty("sequence").GetInt32())
            .Select(x => x.GetProperty("towerId").GetGuid())
            .ToList();
        towers.Should().Equal(t[1], t[2], t[3]);

        await AssertErrorAsync(await Be101World.PostJsonAsync(client, Mf01Url, Mf01Payload(regionW, projectId, [t[0], t[2]], start.AddHours(4), start.AddHours(6))),
            HttpStatusCode.BadRequest, "TOWERS_NOT_CONTIGUOUS");
        await AssertErrorAsync(await Be101World.PostJsonAsync(client, Mf01Url, Mf01Payload(regionW, projectId, [tOtherLine], start.AddHours(4), start.AddHours(6))),
            HttpStatusCode.BadRequest, "TOWER_OUTSIDE_PROJECT_LINE");

        // Cột ngừng hoạt động ở giữa không làm đứt đoạn liền nhau.
        await _world.WithDbAsync(async db =>
        {
            var middle = await db.Towers.SingleAsync(x => x.Id == t[2]);
            middle.IsActive = false;
            await db.SaveChangesAsync();
        });
        var skipInactive = await Be101World.PostJsonAsync(client, Mf01Url, Mf01Payload(regionW, projectId, [t[1], t[3]], start.AddHours(7), start.AddHours(9)));
        skipInactive.StatusCode.Should().Be(HttpStatusCode.OK, await skipInactive.Content.ReadAsStringAsync());

        // Cột thuộc vùng con của vùng dự án (dù nằm trên tuyến) và cột legacy không tuyến đều bị từ chối.
        var (childTower, legacyTower) = await _world.WithDbAsync(async db =>
        {
            var child = new Region { Code = $"C-{Guid.NewGuid():N}"[..16], Name = "Child", Type = "Ward", ParentId = regionW };
            var childT = new Tower { RegionId = child.Id, TransmissionLineId = line, SequenceOrder = 6, TowerCode = "T6-CHILD" };
            var legacyT = new Tower { RegionId = regionW, TowerCode = "LEGACY-NO-LINE" };
            db.Regions.Add(child);
            db.Towers.AddRange(childT, legacyT);
            await db.SaveChangesAsync();
            return (childT.Id, legacyT.Id);
        });
        await AssertErrorAsync(await Be101World.PostJsonAsync(client, Mf01Url, Mf01Payload(regionW, projectId, [t[4], childTower], start.AddHours(10), start.AddHours(12))),
            HttpStatusCode.BadRequest, "TOWER_OUTSIDE_PROJECT_LINE");
        await AssertErrorAsync(await Be101World.PostJsonAsync(client, Mf01Url, Mf01Payload(regionW, projectId, [legacyTower], start.AddHours(10), start.AddHours(12))),
            HttpStatusCode.BadRequest, "TOWER_OUTSIDE_PROJECT_LINE");

        // Dự án legacy chưa có tuyến -> 409.
        var legacyProject = await SeedLegacyProjectAsync(regionW, manager, "PRJ-F4-LEG", InspectionProjectStatus.Active);
        await AssertErrorAsync(await Be101World.PostJsonAsync(client, Mf01Url, Mf01Payload(regionW, legacyProject, [t[0]], start.AddHours(10), start.AddHours(12))),
            HttpStatusCode.Conflict, "PROJECT_LINE_REQUIRED");
    }

    // ---------------------------------------------------------------- FR-005

    [Fact]
    [Trait("Req", "FR-005")]
    public async Task FR005_MissionTargets_CopiedInLineOrder_AndPutTowersKeepsLineAndContiguity()
    {
        var w = await SeedMissionWorldAsync("226F5", towerCount: 4);
        var assessment = await CreateReadyAssessmentAsync(w.Manager, w.RegionId, w.ProjectId, [w.Towers[1], w.Towers[2], w.Towers[3]]);
        var missionId = await CreateMissionAsync(w, assessment, saveAsDraft: true);

        var targets = (await Be101World.ReadJsonAsync(await w.Manager.GetAsync($"/api/v1/missions/{missionId}")))
            .GetProperty("data").GetProperty("targets").EnumerateArray()
            .OrderBy(x => x.GetProperty("sequence").GetInt32())
            .Select(x => x.GetProperty("towerId").GetGuid())
            .ToList();
        targets.Should().Equal(w.Towers[1], w.Towers[2], w.Towers[3]);

        var shrink = await PutJsonAsync(w.Manager, $"/api/v1/missions/{missionId}/towers", new { boundaryWkt = "", towerIds = new[] { w.Towers[1], w.Towers[2] } });
        shrink.StatusCode.Should().Be(HttpStatusCode.OK, await shrink.Content.ReadAsStringAsync());

        await AssertErrorAsync(await PutJsonAsync(w.Manager, $"/api/v1/missions/{missionId}/towers", new { boundaryWkt = "", towerIds = new[] { w.Towers[1], w.Towers[3] } }),
            HttpStatusCode.BadRequest, "TOWERS_NOT_CONTIGUOUS");
        await AssertErrorAsync(await PutJsonAsync(w.Manager, $"/api/v1/missions/{missionId}/towers", new { boundaryWkt = "", towerIds = new[] { w.Towers[0], w.Towers[1] } }),
            HttpStatusCode.BadRequest, "SCOPE_REASSESSMENT_REQUIRED");
    }

    // ---------------------------------------------------------------- FR-006

    [Fact]
    [Trait("Req", "FR-006")]
    public async Task FR006_Dispatch_CreatesNoMissionSpans_AndAssignedReaderSeesOnlySpansBetweenTargets()
    {
        var w = await SeedMissionWorldAsync("226F6", towerCount: 5);
        var assessment = await CreateReadyAssessmentAsync(w.Manager, w.RegionId, w.ProjectId, [w.Towers[1], w.Towers[2]]);
        var missionId = await CreateMissionAsync(w, assessment, saveAsDraft: false);
        (await Be101World.PostJsonAsync(w.Manager, $"/api/v1/missions/{missionId}/dispatch", null)).EnsureSuccessStatusCode();

        var missionData = (await Be101World.ReadJsonAsync(await w.Manager.GetAsync($"/api/v1/missions/{missionId}"))).GetProperty("data");
        missionData.TryGetProperty("spans", out _).Should().BeFalse("BE-REQ-226 bỏ span khỏi nhiệm vụ");

        // Inspector được giao nhưng không còn vùng gán: chỉ đọc span có cả hai đầu là cột mục tiêu (T2-T3).
        await _world.WithDbAsync(async db =>
        {
            db.UserGeographicScopes.RemoveRange(db.UserGeographicScopes.Where(s => s.UserId == w.InspectorId));
            await db.SaveChangesAsync();
        });
        var spanIds = await _world.WithDbAsync(db => db.Spans.Where(s => s.TransmissionLineId == w.LineId)
            .ToDictionaryAsync(s => (s.FromTowerId, s.ToTowerId), s => s.Id));
        var inspector = _world.Client(w.InspectorId, UserRoles.Inspector);

        (await inspector.GetAsync($"/api/v1/spans/{spanIds[(w.Towers[1], w.Towers[2])]}")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await inspector.GetAsync($"/api/v1/spans/{spanIds[(w.Towers[0], w.Towers[1])]}")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await inspector.GetAsync($"/api/v1/spans/{spanIds[(w.Towers[3], w.Towers[4])]}")).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    // ---------------------------------------------------------------- FR-007

    [Fact]
    [Trait("Req", "FR-007")]
    public async Task FR007_ProjectProgress_ComesFromMissionsOnly_TowersListLineTowers()
    {
        // BE-REQ-228 (OWNER-APPROVAL-228-1212) supersede FR-007: không còn tiến độ từng cột, chỉ tiến độ theo nhiệm vụ.
        var regionW = await SeedRegionAsync("226F7");
        var manager = await _world.SeedUserAsync([UserRoles.Manager], regionW);
        var client = _world.Client(manager, UserRoles.Manager);

        var line = await CreateLineAsync(client, regionW, "LN-F7");
        var t = new List<Guid>();
        for (var i = 1; i <= 4; i++)
            t.Add(await CreateTowerAsync(client, regionW, line, $"T{i}", i));
        var projectId = await CreateAndActivateProjectAsync(client, regionW, "PRJ-F7", line);

        var endedAt = DateTime.UtcNow.AddHours(-1);
        await _world.WithDbAsync(async db =>
        {
            var done = new Mission { MissionCode = "MS-F7-DONE", Title = "Done", ManagerId = manager, RegionId = regionW, ProjectId = projectId, Status = MissionStatus.Completed, EndedAt = endedAt };
            done.MissionTargets.Add(new MissionTarget { MissionId = done.Id, TowerId = t[0], Sequence = 1 });
            done.MissionTargets.Add(new MissionTarget { MissionId = done.Id, TowerId = t[1], Sequence = 2 });
            var cancelled = new Mission { MissionCode = "MS-F7-CXL", Title = "Cancelled", ManagerId = manager, RegionId = regionW, ProjectId = projectId, Status = MissionStatus.Cancelled };
            cancelled.MissionTargets.Add(new MissionTarget { MissionId = cancelled.Id, TowerId = t[2], Sequence = 1 });
            db.Missions.AddRange(done, cancelled);
            await db.SaveChangesAsync();
        });

        var detail = await GetProjectAsync(client, projectId);
        detail.GetProperty("towerCount").GetInt32().Should().Be(4);
        detail.GetProperty("completedMissionCount").GetInt32().Should().Be(1);
        detail.GetProperty("missionProgressPercent").GetDouble().Should().Be(100.0);
        detail.TryGetProperty("inspectedTowerCount", out _).Should().BeFalse();
        var towers = detail.GetProperty("towers").EnumerateArray().ToDictionary(x => x.GetProperty("towerId").GetGuid());
        towers.Keys.Should().BeEquivalentTo(t);
        foreach (var tower in towers.Values)
            tower.TryGetProperty("isInspected", out _).Should().BeFalse();
    }

    // ---------------------------------------------------------------- FR-008

    [Fact]
    [Trait("Req", "FR-008")]
    public async Task FR008_LegacyProjectScopeRoutes_AreRemoved()
    {
        var regionW = await SeedRegionAsync("226F8");
        var manager = await _world.SeedUserAsync([UserRoles.Manager], regionW);
        var client = _world.Client(manager, UserRoles.Manager);
        var line = await CreateLineAsync(client, regionW, "LN-F8");
        var t1 = await CreateTowerAsync(client, regionW, line, "T1", 1);
        var projectId = await CreateAndActivateProjectAsync(client, regionW, "PRJ-F8", line);

        var put = await PutJsonAsync(client, $"{ProjectsUrl}/{projectId}/towers", new { towerIds = new[] { t1 } });
        put.StatusCode.Should().BeOneOf(HttpStatusCode.NotFound, HttpStatusCode.MethodNotAllowed);
        var makeup = await client.GetAsync($"{ProjectsUrl}/{projectId}/makeup-towers");
        makeup.StatusCode.Should().BeOneOf(HttpStatusCode.NotFound, HttpStatusCode.MethodNotAllowed);
    }

    // ---------------------------------------------------------------- HC-01

    [Fact]
    [Trait("Req", "HC-01")]
    public async Task HC01_ProjectWrites_401_403WrongRoleOrRegion_404ReadOtherRegion_AdminGlobal()
    {
        var regionW = await SeedRegionAsync("226H1");
        var regionX = await SeedRegionAsync("226H1X");
        var managerX = await _world.SeedUserAsync([UserRoles.Manager], regionX);
        var inspector = await _world.SeedUserAsync([UserRoles.Inspector], regionW);
        var admin = await _world.SeedUserAsync([UserRoles.SystemAdmin]);
        var adminClient = _world.Client(admin, UserRoles.SystemAdmin);
        var line = await CreateLineAsync(adminClient, regionW, "LN-H1");
        await CreateTowerAsync(adminClient, regionW, line, "T1", 1);

        var anonymous = _world.Factory.CreateClient();
        (await CreateProjectAsync(anonymous, regionW, "PRJ-H1-ANON", line)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        (await CreateProjectAsync(_world.Client(inspector, UserRoles.Inspector), regionW, "PRJ-H1-INS", line))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await CreateProjectAsync(_world.Client(managerX, UserRoles.Manager), regionW, "PRJ-H1-MX", line))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);

        var adminCreate = await CreateProjectAsync(adminClient, regionW, "PRJ-H1-ADM", line);
        adminCreate.StatusCode.Should().Be(HttpStatusCode.Created, await adminCreate.Content.ReadAsStringAsync());
        var projectId = await ReadIdAsync(adminCreate);

        await AssertErrorAsync(await _world.Client(managerX, UserRoles.Manager).GetAsync($"{ProjectsUrl}/{projectId}"),
            HttpStatusCode.NotFound, "NOT_FOUND");
    }

    // ---------------------------------------------------------------- Helpers

    private sealed record MissionWorld(
        Guid RegionId, Guid LineId, List<Guid> Towers, Guid ProjectId, HttpClient Manager,
        Guid InspectorId, Guid AnalystId, Guid TechnicianId, Guid DroneId);

    private async Task<MissionWorld> SeedMissionWorldAsync(string suffix, int towerCount)
    {
        var regionW = await SeedRegionAsync(suffix);
        var manager = await _world.SeedUserAsync([UserRoles.Manager], regionW);
        var inspector = await _world.SeedUserAsync([UserRoles.Inspector], regionW);
        var analyst = await _world.SeedUserAsync([UserRoles.Analyst], regionW);
        var technician = await _world.SeedUserAsync([UserRoles.Technician], regionW);
        var drone = await _world.SeedDroneAsync(regionW, TechnicalHealth.Healthy);
        var client = _world.Client(manager, UserRoles.Manager);

        var line = await CreateLineAsync(client, regionW, $"LN-{suffix}");
        var towers = new List<Guid>();
        for (var i = 1; i <= towerCount; i++)
            towers.Add(await CreateTowerAsync(client, regionW, line, $"T{i}", i));
        var projectId = await CreateAndActivateProjectAsync(client, regionW, $"PRJ-{suffix}", line);
        return new MissionWorld(regionW, line, towers, projectId, client, inspector, analyst, technician, drone);
    }

    private Task<Guid> SeedRegionAsync(string suffix) =>
        _world.WithDbAsync(async db =>
        {
            var tag = Guid.NewGuid().ToString("N");
            var parent = new Region { Code = $"P-{suffix}-{tag}"[..16], Name = $"Province {suffix}", Type = "Province" };
            var region = new Region { Code = $"R-{suffix}-{tag}"[..16], Name = $"Region {suffix}", Type = "Ward", ParentId = parent.Id };
            db.Regions.AddRange(parent, region);
            await db.SaveChangesAsync();
            return region.Id;
        });

    private Task<Guid> SeedLegacyProjectAsync(Guid regionId, Guid managerId, string code, InspectionProjectStatus status) =>
        _world.WithDbAsync(async db =>
        {
            var project = new InspectionProject
            {
                ProjectCode = code,
                Name = $"Legacy {code}",
                RegionId = regionId,
                ManagerId = managerId,
                Status = status,
                StartDate = DateTime.UtcNow.AddHours(-1),
                EndDate = DateTime.UtcNow.AddDays(10)
            };
            db.InspectionProjects.Add(project);
            await db.SaveChangesAsync();
            return project.Id;
        });

    private static async Task<Guid> CreateLineAsync(HttpClient client, Guid regionId, string lineCode)
    {
        var resp = await Be101World.PostJsonAsync(client, "/api/v1/lines", new { regionId, lineCode, name = $"Line {lineCode}", voltageKv = 110 });
        resp.StatusCode.Should().Be(HttpStatusCode.Created, await resp.Content.ReadAsStringAsync());
        return await ReadIdAsync(resp);
    }

    private static async Task<Guid> CreateTowerAsync(HttpClient client, Guid regionId, Guid lineId, string towerCode, int sequenceOrder)
    {
        var resp = await Be101World.PostJsonAsync(client, "/api/v1/towers", new
        {
            regionId,
            transmissionLineId = lineId,
            towerCode,
            towerType = "Suspension",
            sequenceOrder,
            latitude = 10.770 + sequenceOrder * 0.001,
            longitude = 106.700 + sequenceOrder * 0.001,
            address = $"Addr {towerCode}"
        });
        resp.StatusCode.Should().Be(HttpStatusCode.Created, await resp.Content.ReadAsStringAsync());
        return await ReadIdAsync(resp);
    }

    private static Task<HttpResponseMessage> CreateProjectAsync(
        HttpClient client, Guid regionId, string projectCode, Guid? transmissionLineId, DateTime? start = null, DateTime? end = null) =>
        Be101World.PostJsonAsync(client, ProjectsUrl, new
        {
            projectCode,
            name = $"Project {projectCode}",
            description = "BE-REQ-226 Gate 5",
            regionId,
            startDate = start ?? DateTime.UtcNow.AddDays(1),
            endDate = end ?? DateTime.UtcNow.AddDays(10),
            transmissionLineId
        });

    private static Task<HttpResponseMessage> UpdateProjectAsync(
        HttpClient client, Guid projectId, string projectCode, Guid regionId, DateTime start, DateTime end, Guid transmissionLineId) =>
        PutJsonAsync(client, $"{ProjectsUrl}/{projectId}", new
        {
            projectCode,
            name = $"Project {projectCode}",
            regionId,
            startDate = start,
            endDate = end,
            transmissionLineId
        });

    private static async Task<Guid> CreateAndActivateProjectAsync(HttpClient client, Guid regionId, string projectCode, Guid lineId)
    {
        var created = await CreateProjectAsync(client, regionId, projectCode, lineId, DateTime.UtcNow.AddHours(-1), DateTime.UtcNow.AddDays(10));
        created.StatusCode.Should().Be(HttpStatusCode.Created, await created.Content.ReadAsStringAsync());
        var id = await ReadIdAsync(created);
        var activate = await client.PostAsync($"{ProjectsUrl}/{id}/activate", null);
        activate.StatusCode.Should().Be(HttpStatusCode.OK, await activate.Content.ReadAsStringAsync());
        return id;
    }

    private static async Task<JsonElement> GetProjectAsync(HttpClient client, Guid projectId)
    {
        var resp = await client.GetAsync($"{ProjectsUrl}/{projectId}");
        resp.StatusCode.Should().Be(HttpStatusCode.OK, await resp.Content.ReadAsStringAsync());
        return (await Be101World.ReadJsonAsync(resp)).GetProperty("data");
    }

    private static object Mf01Payload(Guid regionId, Guid projectId, IReadOnlyCollection<Guid> towerIds, DateTime plannedStart, DateTime plannedEnd) => new
    {
        regionId,
        projectId,
        plannedStart,
        plannedEnd,
        towerIds,
        inspectorCount = 1,
        analystCount = 1,
        technicianCount = 1,
        maxDronesLimit = 1
    };

    private static async Task<Guid> CreateReadyAssessmentAsync(HttpClient client, Guid regionId, Guid projectId, IReadOnlyCollection<Guid> towerIds)
    {
        var start = DateTime.UtcNow.AddDays(1);
        var resp = await Be101World.PostJsonAsync(client, Mf01Url, Mf01Payload(regionId, projectId, towerIds, start, start.AddHours(3)));
        resp.StatusCode.Should().Be(HttpStatusCode.OK, await resp.Content.ReadAsStringAsync());
        var json = await Be101World.ReadJsonAsync(resp);
        json.GetProperty("status").GetString().Should().Be("Ready", json.GetRawText());
        return json.GetProperty("id").GetGuid();
    }

    private static async Task<Guid> CreateMissionAsync(MissionWorld w, Guid assessmentId, bool saveAsDraft)
    {
        var resp = await Be101World.PostJsonAsync(w.Manager, $"{Mf01Url}/{assessmentId}/create-mission", new
        {
            assessmentId,
            title = "BE-REQ-226 mission",
            description = "Gate 5 mission",
            personnel = new[]
            {
                new { userId = w.InspectorId, role = "INSPECTOR", isRequired = true },
                new { userId = w.AnalystId, role = "ANALYST", isRequired = true },
                new { userId = w.TechnicianId, role = "TECHNICIAN", isRequired = true }
            },
            droneIds = new[] { w.DroneId },
            saveAsDraft
        });
        resp.StatusCode.Should().Be(HttpStatusCode.OK, await resp.Content.ReadAsStringAsync());
        return (await Be101World.ReadJsonAsync(resp)).GetProperty("id").GetGuid();
    }

    private static async Task<Guid> ReadIdAsync(HttpResponseMessage resp) =>
        (await Be101World.ReadJsonAsync(resp)).GetProperty("data").GetProperty("id").GetGuid();

    private static Task<HttpResponseMessage> PutJsonAsync(HttpClient client, string url, object body) =>
        client.PutAsJsonAsync(url, body, Be101World.Json);

    private static async Task AssertErrorAsync(HttpResponseMessage response, HttpStatusCode expectedStatus, string expectedErrorCode)
    {
        var raw = await response.Content.ReadAsStringAsync();
        response.StatusCode.Should().Be(expectedStatus, raw);
        using var doc = JsonDocument.Parse(raw);
        doc.RootElement.GetProperty("success").GetBoolean().Should().BeFalse(raw);
        doc.RootElement.GetProperty("errorCode").GetString().Should().Be(expectedErrorCode, raw);
    }
}
