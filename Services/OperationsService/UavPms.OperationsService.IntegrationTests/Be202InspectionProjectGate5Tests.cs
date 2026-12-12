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
/// BE-REQ-202 Gate 5: chạy HTTP + JWT Bearer thật qua WebApplicationFactory của OperationsService
/// (DB InMemory qua Be101World theo quy ước Gate 5 in-process).
/// </summary>
[Trait("Spec", "BE-REQ-202")]
public sealed class Be202InspectionProjectGate5Tests : IDisposable
{
    private const string ProjectsUrl = "/api/v1/projects";
    private const string Mf01Url = "/api/v1/pre-mission-assessments";

    private readonly Be101World _world = new();

    public void Dispose() => _world.Dispose();

    // ---------------------------------------------------------------- FR-001

    [Fact]
    [Trait("Req", "FR-001")]
    public async Task FR001_Crud_Project_ExtendEndDate_And_DateOrRegionGuards()
    {
        var regionA = await SeedRegionOnlyAsync("202A");
        var regionB = await SeedRegionOnlyAsync("202B");
        var managerA = await _world.SeedUserAsync([UserRoles.Manager], regionA);
        var admin = await _world.SeedUserAsync([UserRoles.SystemAdmin]);
        var managerClient = _world.Client(managerA, UserRoles.Manager);
        var adminClient = _world.Client(admin, UserRoles.SystemAdmin);

        var lineA = await CreateLineOrThrowAsync(managerClient, regionA, "LN-202-1");
        var t1 = await CreateTowerOrThrowAsync(managerClient, regionA, lineA, "T-01", 1, 10.770, 106.700);
        var t2 = await CreateTowerOrThrowAsync(managerClient, regionA, lineA, "T-02", 2, 10.772, 106.702);

        var start = DateTime.UtcNow.AddDays(1);
        var end = DateTime.UtcNow.AddDays(10);

        var createResp = await CreateProjectAsync(managerClient, regionA, "PRJ-202-01", "Dự án kiểm tra 110kV", start, end, [lineA], null);
        createResp.StatusCode.Should().Be(HttpStatusCode.Created, await createResp.Content.ReadAsStringAsync());
        var created = (await Be101World.ReadJsonAsync(createResp)).GetProperty("data");
        var projectId = created.GetProperty("id").GetGuid();
        created.GetProperty("projectCode").GetString().Should().Be("PRJ-202-01");
        created.GetProperty("status").GetString().Should().Be("Draft");
        created.GetProperty("totalScopeTowerCount").GetInt32().Should().Be(2);
        created.GetProperty("createdAt").GetString().Should().EndWith("Z");

        var dupResp = await CreateProjectAsync(managerClient, regionA, "prj-202-01", "Trùng mã", start, end, null, [t1]);
        await AssertErrorAsync(dupResp, HttpStatusCode.Conflict, "DUPLICATE_PROJECT_CODE");

        var badDatesResp = await CreateProjectAsync(managerClient, regionA, "PRJ-202-BAD", "Ngày sai", end, start, null, [t1]);
        await AssertErrorAsync(badDatesResp, HttpStatusCode.BadRequest, "INVALID_PROJECT_DATES");

        (await managerClient.PostAsync($"{ProjectsUrl}/{projectId}/activate", null)).StatusCode.Should().Be(HttpStatusCode.OK);

        // Gia hạn EndDate khi Active thành công
        var extendedEnd = end.AddDays(5);
        var extendResp = await PutJsonAsync(managerClient, $"{ProjectsUrl}/{projectId}", new
        {
            projectCode = "PRJ-202-01",
            name = "Dự án 110kV (gia hạn)",
            description = "Gia hạn đợt 1",
            regionId = regionA,
            startDate = start,
            endDate = extendedEnd
        });
        extendResp.StatusCode.Should().Be(HttpStatusCode.OK, await extendResp.Content.ReadAsStringAsync());

        // Cấm đổi RegionId khi đã Active / có cột
        var moveRegionResp = await PutJsonAsync(adminClient, $"{ProjectsUrl}/{projectId}", new
        {
            projectCode = "PRJ-202-01",
            name = "Đổi vùng",
            regionId = regionB,
            startDate = start,
            endDate = extendedEnd
        });
        await AssertErrorAsync(moveRegionResp, HttpStatusCode.Conflict, "PROJECT_REGION_LOCKED");

        // Tạo MF01 nằm trong khung [start, extendedEnd] rồi thử thu hẹp EndDate làm MF01 vượt khung -> 409
        await _world.SeedDroneAsync(regionA, TechnicalHealth.Healthy);
        var mf01Resp = await Be101World.PostJsonAsync(managerClient, Mf01Url, Mf01ProjectPayload(
            regionA, projectId, [t1, t2], start.AddHours(2), start.AddHours(6)));
        mf01Resp.StatusCode.Should().Be(HttpStatusCode.OK, await mf01Resp.Content.ReadAsStringAsync());

        var shrinkResp = await PutJsonAsync(managerClient, $"{ProjectsUrl}/{projectId}", new
        {
            projectCode = "PRJ-202-01",
            name = "Thu hẹp ngày",
            regionId = regionA,
            startDate = start,
            endDate = start.AddHours(3)
        });
        await AssertErrorAsync(shrinkResp, HttpStatusCode.Conflict, "PROJECT_DATE_RANGE_CONFLICT");
    }

    // ---------------------------------------------------------------- FR-002

    [Fact]
    [Trait("Req", "FR-002")]
    public async Task FR002_UpdateProjectTowers_AllowsAdd_BlocksRemovingInspectedOrMediaOrActiveAssessmentTowers()
    {
        var regionA = await SeedRegionOnlyAsync("202F2");
        var regionB = await SeedRegionOnlyAsync("202F2B");
        var admin = await _world.SeedUserAsync([UserRoles.SystemAdmin]);
        var adminClient = _world.Client(admin, UserRoles.SystemAdmin);
        var manager = await _world.SeedUserAsync([UserRoles.Manager], regionA);
        var client = _world.Client(manager, UserRoles.Manager);

        var lineA = await CreateLineOrThrowAsync(client, regionA, "LN-F2-A");
        var lineB = await CreateLineOrThrowAsync(adminClient, regionB, "LN-F2-B");
        var t1 = await CreateTowerOrThrowAsync(client, regionA, lineA, "T1", 1, 10.770, 106.700);
        var t2 = await CreateTowerOrThrowAsync(client, regionA, lineA, "T2", 2, 10.771, 106.701);
        var t3 = await CreateTowerOrThrowAsync(client, regionA, lineA, "T3", 3, 10.772, 106.702);
        var t4 = await CreateTowerOrThrowAsync(client, regionA, lineA, "T4", 4, 10.773, 106.703);
        var tInactive = await CreateTowerOrThrowAsync(client, regionA, lineA, "T-OFF", 5, 10.774, 106.704, isActive: false);
        var tOtherRegion = await CreateTowerOrThrowAsync(adminClient, regionB, lineB, "T-B1", 1, 10.880, 106.880);

        var projectId = await CreateAndActivateProjectAsync(client, regionA, "PRJ-F2-01", [t1, t2, t3]);

        // Thêm cột hợp lệ khi Active (thêm T4)
        var addResp = await PutJsonAsync(client, $"{ProjectsUrl}/{projectId}/towers", new { towerIds = new[] { t1, t2, t3, t4 } });
        addResp.StatusCode.Should().Be(HttpStatusCode.OK, await addResp.Content.ReadAsStringAsync());

        // Cột khác vùng / cột inactive bị từ chối 400
        var crossRegion = await PutJsonAsync(client, $"{ProjectsUrl}/{projectId}/towers", new { towerIds = new[] { t1, t2, t3, t4, tOtherRegion } });
        await AssertErrorAsync(crossRegion, HttpStatusCode.BadRequest, "PROJECT_TOWER_REGION_MISMATCH");

        var inactiveResp = await PutJsonAsync(client, $"{ProjectsUrl}/{projectId}/towers", new { towerIds = new[] { t1, t2, t3, t4, tInactive } });
        await AssertErrorAsync(inactiveResp, HttpStatusCode.BadRequest, "PROJECT_TOWER_INACTIVE");

        // Bỏ cột T4 chưa có kết quả & chưa dính MF01/Mission -> OK
        var removeClean = await PutJsonAsync(client, $"{ProjectsUrl}/{projectId}/towers", new { towerIds = new[] { t1, t2, t3 } });
        removeClean.StatusCode.Should().Be(HttpStatusCode.OK, await removeClean.Content.ReadAsStringAsync());

        // Tạo MF01 dùng T2 -> thử bỏ T2 trả 409 TOWER_IN_ACTIVE_ASSESSMENT_OR_MISSION
        await _world.SeedDroneAsync(regionA, TechnicalHealth.Healthy);
        var mf01 = await Be101World.PostJsonAsync(client, Mf01Url, Mf01ProjectPayload(
            regionA, projectId, [t2], DateTime.UtcNow.AddDays(1), DateTime.UtcNow.AddDays(1).AddHours(3)));
        mf01.StatusCode.Should().Be(HttpStatusCode.OK);

        var removeInMf01 = await PutJsonAsync(client, $"{ProjectsUrl}/{projectId}/towers", new { towerIds = new[] { t1, t3 } });
        await AssertErrorAsync(removeInMf01, HttpStatusCode.Conflict, "TOWER_IN_ACTIVE_ASSESSMENT_OR_MISSION");

        // Cột T1 đã có kết quả kiểm tra (Completed + Inspected) và cột T3 có InspectionMedia gắn trong Project -> 409 TOWER_HAS_INSPECTION_RESULT
        await _world.WithDbAsync(async db =>
        {
            var mDone = new Mission
            {
                Id = Guid.NewGuid(),
                MissionCode = "MS-F2-DONE",
                Title = "Completed Mission",
                ManagerId = manager,
                RegionId = regionA,
                Status = MissionStatus.Completed,
                EndedAt = DateTime.UtcNow
            };
            var projectProp = typeof(Mission).GetProperty("ProjectId");
            projectProp.Should().NotBeNull("Mission phải có thuộc tính ProjectId");
            projectProp!.SetValue(mDone, projectId);
            mDone.MissionTargets.Add(new MissionTarget { MissionId = mDone.Id, TowerId = t1, Sequence = 1, InspectionStatus = MissionTargetInspectionStatus.Inspected });
            mDone.MissionTargets.Add(new MissionTarget { MissionId = mDone.Id, TowerId = t3, Sequence = 2, InspectionStatus = MissionTargetInspectionStatus.Skipped, Notes = "Chụp bù" });
            db.Missions.Add(mDone);
            db.InspectionMedia.Add(new InspectionMedia { Id = Guid.NewGuid(), MissionId = mDone.Id, TowerId = t3, MediaType = "Image", FileUrl = "b/k.jpg", ValidationStatus = "Pending" });
            await db.SaveChangesAsync();
        });

        var removeInspected = await PutJsonAsync(client, $"{ProjectsUrl}/{projectId}/towers", new { towerIds = new[] { t2, t3 } });
        await AssertErrorAsync(removeInspected, HttpStatusCode.Conflict, "TOWER_HAS_INSPECTION_RESULT");

        var removeWithMedia = await PutJsonAsync(client, $"{ProjectsUrl}/{projectId}/towers", new { towerIds = new[] { t1, t2 } });
        await AssertErrorAsync(removeWithMedia, HttpStatusCode.Conflict, "TOWER_HAS_INSPECTION_RESULT");
    }

    // ---------------------------------------------------------------- FR-003

    [Fact]
    [Trait("Req", "FR-003")]
    public async Task FR003_ActivateProject_RequiresNonEmptyTowers_And_OnlyFromDraft()
    {
        var regionA = await SeedRegionOnlyAsync("202F3");
        var manager = await _world.SeedUserAsync([UserRoles.Manager], regionA);
        var client = _world.Client(manager, UserRoles.Manager);

        var lineA = await CreateLineOrThrowAsync(client, regionA, "LN-F3");
        var t1 = await CreateTowerOrThrowAsync(client, regionA, lineA, "T1", 1, 10.77, 106.70);

        var emptyResp = await CreateProjectAsync(client, regionA, "PRJ-F3-EMPTY", "Trống cột",
            DateTime.UtcNow.AddDays(1), DateTime.UtcNow.AddDays(5), null, null);
        emptyResp.StatusCode.Should().Be(HttpStatusCode.Created, await emptyResp.Content.ReadAsStringAsync());
        var projectId = (await Be101World.ReadJsonAsync(emptyResp)).GetProperty("data").GetProperty("id").GetGuid();

        var activateEmpty = await client.PostAsync($"{ProjectsUrl}/{projectId}/activate", null);
        await AssertErrorAsync(activateEmpty, HttpStatusCode.BadRequest, "PROJECT_SCOPE_REQUIRED");

        (await PutJsonAsync(client, $"{ProjectsUrl}/{projectId}/towers", new { towerIds = new[] { t1 } }))
            .StatusCode.Should().Be(HttpStatusCode.OK);

        var activateOk = await client.PostAsync($"{ProjectsUrl}/{projectId}/activate", null);
        activateOk.StatusCode.Should().Be(HttpStatusCode.OK);
        (await Be101World.ReadJsonAsync(activateOk)).GetProperty("data").GetProperty("status").GetString().Should().Be("Active");

        var activateAgain = await client.PostAsync($"{ProjectsUrl}/{projectId}/activate", null);
        await AssertErrorAsync(activateAgain, HttpStatusCode.Conflict, "INVALID_PROJECT_STATE");
    }

    // ---------------------------------------------------------------- FR-004

    [Fact]
    [Trait("Req", "FR-004")]
    public async Task FR004_Q2A_Mf01AndCreateMission_RequireActiveProject_Region_DateWindow_And_ProjectTowers()
    {
        var regionA = await SeedRegionOnlyAsync("202F4A");
        var regionB = await SeedRegionOnlyAsync("202F4B");
        var manager = await _world.SeedUserAsync([UserRoles.Manager], regionA, regionB);
        var client = _world.Client(manager, UserRoles.Manager);

        var lineA = await CreateLineOrThrowAsync(client, regionA, "LN-F4-A");
        var t1 = await CreateTowerOrThrowAsync(client, regionA, lineA, "T1", 1, 10.770, 106.700);
        var tOutside = await CreateTowerOrThrowAsync(client, regionA, lineA, "T2", 2, 10.772, 106.702);

        await _world.SeedDroneAsync(regionA, TechnicalHealth.Healthy);
        var start = DateTime.UtcNow.AddDays(1);
        var end = DateTime.UtcNow.AddDays(5);

        // 1. Thiếu projectId -> 400 PROJECT_REQUIRED
        var noProject = await Be101World.PostJsonAsync(client, Mf01Url, Mf01ProjectPayload(
            regionA, null, [t1], start.AddHours(1), start.AddHours(3)));
        await AssertErrorAsync(noProject, HttpStatusCode.BadRequest, "PROJECT_REQUIRED");

        // 2. Project Draft -> 409 PROJECT_NOT_ACTIVE
        var draftCreate = await CreateProjectAsync(client, regionA, "PRJ-F4-DRAFT", "Draft", start, end, null, [t1]);
        var draftProjectId = (await Be101World.ReadJsonAsync(draftCreate)).GetProperty("data").GetProperty("id").GetGuid();

        var draftMf01 = await Be101World.PostJsonAsync(client, Mf01Url, Mf01ProjectPayload(
            regionA, draftProjectId, [t1], start.AddHours(1), start.AddHours(3)));
        await AssertErrorAsync(draftMf01, HttpStatusCode.Conflict, "PROJECT_NOT_ACTIVE");

        (await client.PostAsync($"{ProjectsUrl}/{draftProjectId}/activate", null)).StatusCode.Should().Be(HttpStatusCode.OK);

        // 3. Lệch vùng Project vs MF01 -> 400 ASSESSMENT_PROJECT_REGION_MISMATCH
        var mismatchRegion = await Be101World.PostJsonAsync(client, Mf01Url, Mf01ProjectPayload(
            regionB, draftProjectId, [t1], start.AddHours(1), start.AddHours(3)));
        await AssertErrorAsync(mismatchRegion, HttpStatusCode.BadRequest, "ASSESSMENT_PROJECT_REGION_MISMATCH");

        // 4. Ngoài khung ngày Project -> 400 ASSESSMENT_OUTSIDE_PROJECT_DATES
        var outsideDates = await Be101World.PostJsonAsync(client, Mf01Url, Mf01ProjectPayload(
            regionA, draftProjectId, [t1], end.AddHours(-1), end.AddHours(2)));
        await AssertErrorAsync(outsideDates, HttpStatusCode.BadRequest, "ASSESSMENT_OUTSIDE_PROJECT_DATES");

        // 5. Cột ngoài phạm vi Project -> 400 TOWER_OUTSIDE_PROJECT_SCOPE
        var outsideTower = await Be101World.PostJsonAsync(client, Mf01Url, Mf01ProjectPayload(
            regionA, draftProjectId, [tOutside], start.AddHours(1), start.AddHours(3)));
        await AssertErrorAsync(outsideTower, HttpStatusCode.BadRequest, "TOWER_OUTSIDE_PROJECT_SCOPE");
    }

    // ---------------------------------------------------------------- FR-005 & Q3

    [Fact]
    [Trait("Req", "FR-005")]
    public async Task FR005_Q3_DraftNoLock_SameProjectDispatchConflict_CrossProjectAllowed_ReleaseAndPutTowersLock()
    {
        var regionA = await SeedRegionOnlyAsync("202F5");
        var manager = await _world.SeedUserAsync([UserRoles.Manager], regionA);
        var inspector = await _world.SeedUserAsync([UserRoles.Inspector], regionA);
        var analyst = await _world.SeedUserAsync([UserRoles.Analyst], regionA);
        var technician = await _world.SeedUserAsync([UserRoles.Technician], regionA);
        var drone = await _world.SeedDroneAsync(regionA, TechnicalHealth.Healthy);
        var client = _world.Client(manager, UserRoles.Manager);

        var line = await CreateLineOrThrowAsync(client, regionA, "LN-F5");
        var t1 = await CreateTowerOrThrowAsync(client, regionA, line, "T1", 1, 10.770, 106.700);
        var t2 = await CreateTowerOrThrowAsync(client, regionA, line, "T2", 2, 10.771, 106.701);

        var pStart = DateTime.UtcNow.AddDays(1);
        var pEnd = DateTime.UtcNow.AddDays(15);
        var p1 = await CreateAndActivateProjectAsync(client, regionA, "PRJ-F5-1", [t1, t2], pStart, pEnd);
        var p2 = await CreateAndActivateProjectAsync(client, regionA, "PRJ-F5-2", [t1, t2], pStart, pEnd);

        // Tạo 2 MF01 và 2 Mission Draft trong P1 cùng chọn T1 -> không khóa lẫn nhau
        var a1 = await CreateReadyAssessmentAsync(client, regionA, p1, [t1], pStart.AddDays(1), pStart.AddDays(1).AddHours(3));
        var a2 = await CreateReadyAssessmentAsync(client, regionA, p1, [t1], pStart.AddDays(2), pStart.AddDays(2).AddHours(3));
        var a3 = await CreateReadyAssessmentAsync(client, regionA, p2, [t1], pStart.AddDays(3), pStart.AddDays(3).AddHours(3));

        var m1Draft = await CreateMissionFromAssessmentAsync(client, a1, "M1 Draft", inspector, analyst, technician, drone, saveAsDraft: true);
        var m2Draft = await CreateMissionFromAssessmentAsync(client, a2, "M2 Draft", inspector, analyst, technician, drone, saveAsDraft: true);

        // PUT /missions/{id}/towers vẫn được phép khi Draft (Q3 = A)
        var putDraftTowers = await PutJsonAsync(client, $"/api/v1/missions/{m1Draft}/towers", new { boundaryWkt = "", towerIds = new[] { t1 } });
        putDraftTowers.StatusCode.Should().Be(HttpStatusCode.OK, await putDraftTowers.Content.ReadAsStringAsync());

        // Dispatch M1 -> giữ T1 trong P1
        var dispatchM1 = await Be101World.PostJsonAsync(client, $"/api/v1/missions/{m1Draft}/dispatch", null);
        dispatchM1.StatusCode.Should().Be(HttpStatusCode.OK, await dispatchM1.Content.ReadAsStringAsync());

        // Q3 = A: PUT /missions/{m1Draft}/towers sau Dispatch phải trả 409 MISSION_LOCKED_AFTER_DISPATCH
        var putDispatchedTowers = await PutJsonAsync(client, $"/api/v1/missions/{m1Draft}/towers", new { boundaryWkt = "", towerIds = new[] { t1 } });
        await AssertErrorAsync(putDispatchedTowers, HttpStatusCode.Conflict, "MISSION_LOCKED_AFTER_DISPATCH");

        // Dispatch M2 cùng P1 có chứa T1 -> 409 TOWER_LOCKED_IN_PROJECT
        var dispatchM2Conflict = await Be101World.PostJsonAsync(client, $"/api/v1/missions/{m2Draft}/dispatch", null);
        await AssertErrorAsync(dispatchM2Conflict, HttpStatusCode.Conflict, "TOWER_LOCKED_IN_PROJECT");

        // Tạo & dispatch thẳng M3 thuộc P2 (khác Project) cùng chứa T1 -> cho phép trùng (200 OK)
        var m3OtherProject = await CreateMissionFromAssessmentAsync(client, a3, "M3 P2", inspector, analyst, technician, drone, saveAsDraft: false);
        m3OtherProject.Should().NotBeEmpty();

        // Hủy M1 -> nhả T1; lúc này M2 cùng P1 dispatch thành công
        var cancelM1 = await Be101World.PostJsonAsync(client, $"/api/v1/missions/{m1Draft}/cancel", new { reason = "Hoãn bay thử nghiệm" });
        cancelM1.StatusCode.Should().Be(HttpStatusCode.OK, await cancelM1.Content.ReadAsStringAsync());

        var dispatchM2AfterRelease = await Be101World.PostJsonAsync(client, $"/api/v1/missions/{m2Draft}/dispatch", null);
        dispatchM2AfterRelease.StatusCode.Should().Be(HttpStatusCode.OK, await dispatchM2AfterRelease.Content.ReadAsStringAsync());
    }

    // ---------------------------------------------------------------- FR-006

    [Fact]
    [Trait("Req", "FR-006")]
    public async Task FR006_DispatchSnapshotsAdjacentActiveSpans_ImmutableAfterOriginalSpanChanges()
    {
        var region = await SeedRegionOnlyAsync("202F6");
        var manager = await _world.SeedUserAsync([UserRoles.Manager], region);
        var inspector = await _world.SeedUserAsync([UserRoles.Inspector], region);
        var analyst = await _world.SeedUserAsync([UserRoles.Analyst], region);
        var technician = await _world.SeedUserAsync([UserRoles.Technician], region);
        var drone = await _world.SeedDroneAsync(region, TechnicalHealth.Healthy);
        var client = _world.Client(manager, UserRoles.Manager);

        var line = await CreateLineOrThrowAsync(client, region, "LN-F6");
        var t1 = await CreateTowerOrThrowAsync(client, region, line, "T1", 1, 10.770, 106.700);
        var t2 = await CreateTowerOrThrowAsync(client, region, line, "T2", 2, 10.772, 106.702);
        var t3 = await CreateTowerOrThrowAsync(client, region, line, "T3", 3, 10.774, 106.704);
        var t4 = await CreateTowerOrThrowAsync(client, region, line, "T4", 4, 10.776, 106.706);

        var projectId = await CreateAndActivateProjectAsync(client, region, "PRJ-F6", [t2]);
        var assessmentId = await CreateReadyAssessmentAsync(client, region, projectId, [t2],
            DateTime.UtcNow.AddDays(1), DateTime.UtcNow.AddDays(1).AddHours(3));

        var missionId = await CreateMissionFromAssessmentAsync(client, assessmentId, "M Snapshot", inspector, analyst, technician, drone, saveAsDraft: false);
        (await Be101World.PostJsonAsync(client, $"/api/v1/missions/{missionId}/dispatch", null)).EnsureSuccessStatusCode();

        // T2 kề S12 (T1-T2) và S23 (T2-T3); không gồm S34 (T3-T4)
        var missionJson = await Be101World.ReadJsonAsync(await client.GetAsync($"/api/v1/missions/{missionId}"));
        var spans = missionJson.GetProperty("data").GetProperty("spans");
        spans.GetArrayLength().Should().Be(2);
        var codes = spans.EnumerateArray().Select(s => s.GetProperty("spanCode").GetString()).ToList();
        codes.Should().BeEquivalentTo(["LN-F6:T1-T2", "LN-F6:T2-T3"]);

        // Thay đổi tọa độ & tắt Span gốc sau khi Dispatch
        await _world.WithDbAsync(async db =>
        {
            var rawSpans = await db.Spans.Where(s => s.TransmissionLineId == line).ToListAsync();
            foreach (var sp in rawSpans)
            {
                sp.IsActive = false;
                sp.SpanCode = sp.SpanCode + "-MUTATED";
            }
            await db.SaveChangesAsync();
        });

        var missionAfterJson = await Be101World.ReadJsonAsync(await client.GetAsync($"/api/v1/missions/{missionId}"));
        var spansAfter = missionAfterJson.GetProperty("data").GetProperty("spans");
        spansAfter.GetArrayLength().Should().Be(2);
        spansAfter.EnumerateArray().Select(s => s.GetProperty("spanCode").GetString()).Should()
            .BeEquivalentTo(["LN-F6:T1-T2", "LN-F6:T2-T3"], "MissionSpans snapshot phải bất biến sau khi Span gốc đổi hoặc bị tắt");
    }

    // ---------------------------------------------------------------- FR-007

    [Fact]
    [Trait("Req", "FR-007")]
    public async Task FR007_Q1A_CompleteRecordsPendingTowerAndPreservesLegacySkippedForMakeup()
    {
        var configuration = Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions
            .GetRequiredService<Microsoft.Extensions.Configuration.IConfiguration>(_world.Factory.Services);
        configuration["InspectionProjects:MissionProgressCutoverUtc"] = DateTimeOffset.UtcNow.AddHours(-1).ToString("O");
        var region = await SeedRegionOnlyAsync("202F7");
        var manager = await _world.SeedUserAsync([UserRoles.Manager], region);
        var inspector = await _world.SeedUserAsync([UserRoles.Inspector], region);
        var analyst = await _world.SeedUserAsync([UserRoles.Analyst], region);
        var technician = await _world.SeedUserAsync([UserRoles.Technician], region);
        var drone = await _world.SeedDroneAsync(region, TechnicalHealth.Healthy);
        var managerClient = _world.Client(manager, UserRoles.Manager);
        var inspectorClient = _world.Client(inspector, UserRoles.Inspector);
        var analystClient = _world.Client(analyst, UserRoles.Analyst);
        var techClient = _world.Client(technician, UserRoles.Technician);

        var line = await CreateLineOrThrowAsync(client: managerClient, region, "LN-F7");
        var t1 = await CreateTowerOrThrowAsync(managerClient, region, line, "T1", 1, 10.770, 106.700);
        var t2 = await CreateTowerOrThrowAsync(managerClient, region, line, "T2", 2, 10.771, 106.701);
        var t3 = await CreateTowerOrThrowAsync(managerClient, region, line, "T3", 3, 10.772, 106.702);
        var t4 = await CreateTowerOrThrowAsync(managerClient, region, line, "T4", 4, 10.773, 106.703);

        var projectId = await CreateAndActivateProjectAsync(managerClient, region, "PRJ-F7", [t1, t2, t3, t4],
            startDate: DateTime.UtcNow.AddHours(-1));

        // M1 bay [T1, T2]: T1 Pending; T2 là lịch sử Skipped từ trước BE-REQ-216.
        var a1 = await CreateReadyAssessmentAsync(managerClient, region, projectId, [t1, t2],
            DateTime.UtcNow.AddMinutes(5), DateTime.UtcNow.AddHours(3));
        var m1 = await CreateMissionFromAssessmentAsync(managerClient, a1, "M1 Complete", inspector, analyst, technician, drone, saveAsDraft: false);
        (await Be101World.PostJsonAsync(managerClient, $"/api/v1/missions/{m1}/dispatch", null)).EnsureSuccessStatusCode();

        (await Be101World.PostJsonAsync(inspectorClient, $"/api/v1/missions/{m1}/assignments/accept", null)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await Be101World.PostJsonAsync(analystClient, $"/api/v1/missions/{m1}/assignments/accept", null)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await Be101World.PostJsonAsync(techClient, $"/api/v1/missions/{m1}/assignments/accept", null)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await Be101World.PostJsonAsync(inspectorClient, $"/api/v1/missions/{m1}/check-in", new { latitude = 10.770, longitude = 106.700 })).StatusCode.Should().Be(HttpStatusCode.OK);
        (await Be101World.PostJsonAsync(inspectorClient, $"/api/v1/missions/{m1}/start", null)).StatusCode.Should().Be(HttpStatusCode.OK);

        // Setup FR-008 (BE-REQ-205): Complete yêu cầu >= 1 media hoàn tất AI hoặc đã thẩm định.
        await _world.WithDbAsync(async db =>
        {
            var legacy = await db.MissionTargets.SingleAsync(t => t.MissionId == m1 && t.TowerId == t2);
            legacy.InspectionStatus = MissionTargetInspectionStatus.Skipped;
            legacy.Notes = "Khuất tán cây cao";
            db.InspectionMedia.Add(new InspectionMedia
            {
                Id = Guid.NewGuid(),
                MissionId = m1,
                TowerId = t1,
                MediaType = "Image",
                Source = InspectionMedia.SourceUavFlight,
                FileUrl = "uav-media/be202-f7.jpg",
                AiProcessingStatus = "Completed",
                ReviewStatus = "Pending",
                ValidationStatus = "Completed",
                CapturedAt = DateTime.UtcNow
            });
            await db.SaveChangesAsync();
        });
        (await Be101World.PostJsonAsync(inspectorClient, $"/api/v1/missions/{m1}/complete", null)).StatusCode.Should().Be(HttpStatusCode.OK);

        // M2 đang giữ T3 (PendingAcceptance)
        var a2 = await CreateReadyAssessmentAsync(managerClient, region, projectId, [t3],
            DateTime.UtcNow.AddDays(2), DateTime.UtcNow.AddDays(2).AddHours(3));
        var m2 = await CreateMissionFromAssessmentAsync(managerClient, a2, "M2 Holding T3", inspector, analyst, technician, drone, saveAsDraft: false);
        (await Be101World.PostJsonAsync(managerClient, $"/api/v1/missions/{m2}/dispatch", null)).EnsureSuccessStatusCode();

        // Một nhiệm vụ hoàn thành và một nhiệm vụ đã điều phối.
        var detailJson = await Be101World.ReadJsonAsync(await managerClient.GetAsync($"{ProjectsUrl}/{projectId}"));
        var detailData = detailJson.GetProperty("data");
        detailData.GetProperty("completedMissionCount").GetInt32().Should().Be(1);
        detailData.GetProperty("eligibleMissionCount").GetInt32().Should().Be(2);
        detailData.GetProperty("missionProgressPercent").GetDouble().Should().Be(50.0);

        await _world.WithDbAsync(async db =>
        {
            var skipped = await db.MissionTargets.SingleAsync(t => t.MissionId == m1 && t.TowerId == t2);
            skipped.InspectionStatus.Should().Be(MissionTargetInspectionStatus.Skipped);
            skipped.Notes.Should().Be("Khuất tán cây cao");
            (await db.MissionTargets.AnyAsync(t => t.MissionId == m2 && t.TowerId == t3)).Should().BeTrue();
        });
    }

    // ---------------------------------------------------------------- FR-008

    [Fact]
    [Trait("Req", "FR-008")]
    public async Task FR008_CompleteAndCancel_BlockWhenDispatchedMissionsOpen_And_RequireEarlyCloseReasonBelow100Percent()
    {
        var configuration = Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions
            .GetRequiredService<Microsoft.Extensions.Configuration.IConfiguration>(_world.Factory.Services);
        configuration["InspectionProjects:MissionProgressCutoverUtc"] = DateTimeOffset.UtcNow.AddHours(-1).ToString("O");
        var region = await SeedRegionOnlyAsync("202F8");
        var manager = await _world.SeedUserAsync([UserRoles.Manager], region);
        var inspector = await _world.SeedUserAsync([UserRoles.Inspector], region);
        var analyst = await _world.SeedUserAsync([UserRoles.Analyst], region);
        var technician = await _world.SeedUserAsync([UserRoles.Technician], region);
        var drone = await _world.SeedDroneAsync(region, TechnicalHealth.Healthy);
        var client = _world.Client(manager, UserRoles.Manager);

        var line = await CreateLineOrThrowAsync(client, region, "LN-F8");
        var t1 = await CreateTowerOrThrowAsync(client, region, line, "T1", 1, 10.770, 106.700);
        var projectId = await CreateAndActivateProjectAsync(client, region, "PRJ-F8", [t1]);

        var a1 = await CreateReadyAssessmentAsync(client, region, projectId, [t1],
            DateTime.UtcNow.AddDays(1), DateTime.UtcNow.AddDays(1).AddHours(3));
        var m1 = await CreateMissionFromAssessmentAsync(client, a1, "M Active", inspector, analyst, technician, drone, saveAsDraft: false);
        (await Be101World.PostJsonAsync(client, $"/api/v1/missions/{m1}/dispatch", null)).EnsureSuccessStatusCode();

        // Còn mission đã dispatch chưa kết thúc -> complete & cancel trả 409 PROJECT_HAS_ACTIVE_MISSIONS, không hủy dây chuyền
        var blockComplete = await Be101World.PostJsonAsync(client, $"{ProjectsUrl}/{projectId}/complete", new { earlyCloseReason = "Lý do đủ mười ký tự" });
        await AssertErrorAsync(blockComplete, HttpStatusCode.Conflict, "PROJECT_HAS_ACTIVE_MISSIONS");

        var blockCancel = await Be101World.PostJsonAsync(client, $"{ProjectsUrl}/{projectId}/cancel", new { reason = "Hủy dự án" });
        await AssertErrorAsync(blockCancel, HttpStatusCode.Conflict, "PROJECT_HAS_ACTIVE_MISSIONS");

        var m1Status = await _world.WithDbAsync(db => db.Missions.Where(m => m.Id == m1).Select(m => m.Status).SingleAsync());
        m1Status.Should().Be(MissionStatus.PendingAcceptance, "tuyệt đối không tự động hủy dây chuyền Mission con");

        // M1 đã Dispatch rồi hủy, nên đợt vẫn cần lý do ngay cả khi chỉ số nhiệm vụ là 100%.
        (await Be101World.PostJsonAsync(client, $"/api/v1/missions/{m1}/cancel", new { reason = "Hủy để đóng dự án" })).StatusCode.Should().Be(HttpStatusCode.OK);
        await _world.WithDbAsync(async db =>
        {
            db.Missions.Add(new Mission
            {
                MissionCode = "MS-202-CLOSED",
                Title = "Nhiệm vụ đã hoàn thành",
                Status = MissionStatus.Completed,
                ProjectId = projectId,
                ManagerId = manager,
                AssignedToUserId = inspector,
                RegionId = region
            });
            await db.SaveChangesAsync();
        });

        var missingReason = await Be101World.PostJsonAsync(client, $"{ProjectsUrl}/{projectId}/complete", new { earlyCloseReason = "ngắn" });
        await AssertErrorAsync(missingReason, HttpStatusCode.BadRequest, "EARLY_CLOSE_REASON_REQUIRED");

        var closeOk = await Be101World.PostJsonAsync(client, $"{ProjectsUrl}/{projectId}/complete", new { earlyCloseReason = "Khách hàng tạm dừng nghiệm thu đợt 1" });
        closeOk.StatusCode.Should().Be(HttpStatusCode.OK, await closeOk.Content.ReadAsStringAsync());
        var closedData = (await Be101World.ReadJsonAsync(closeOk)).GetProperty("data");
        closedData.GetProperty("status").GetString().Should().Be("Completed");
        closedData.GetProperty("earlyCloseReason").GetString().Should().Be("Khách hàng tạm dừng nghiệm thu đợt 1");
        closedData.GetProperty("closedAt").GetString().Should().EndWith("Z");
    }

    // ---------------------------------------------------------------- FR-009

    [Fact]
    [Trait("Req", "FR-009")]
    public async Task FR009_ExecutionRoles_ForbiddenOnProjectsEndpoints_ReceiveReadOnlyProjectInfoOnMf01AndMission()
    {
        var region = await SeedRegionOnlyAsync("202F9");
        var manager = await _world.SeedUserAsync([UserRoles.Manager], region);
        var inspector = await _world.SeedUserAsync([UserRoles.Inspector], region);
        var analyst = await _world.SeedUserAsync([UserRoles.Analyst], region);
        var technician = await _world.SeedUserAsync([UserRoles.Technician], region);
        var drone = await _world.SeedDroneAsync(region, TechnicalHealth.Healthy);
        var managerClient = _world.Client(manager, UserRoles.Manager);

        var line = await CreateLineOrThrowAsync(managerClient, region, "LN-F9");
        var t1 = await CreateTowerOrThrowAsync(managerClient, region, line, "T1", 1, 10.770, 106.700);
        var projectId = await CreateAndActivateProjectAsync(managerClient, region, "PRJ-F9", [t1], name: "Dự án Nam Sài Gòn");

        var assessmentId = await CreateReadyAssessmentAsync(managerClient, region, projectId, [t1],
            DateTime.UtcNow.AddDays(1), DateTime.UtcNow.AddDays(1).AddHours(3));
        var missionId = await CreateMissionFromAssessmentAsync(managerClient, assessmentId, "M ReadOnly", inspector, analyst, technician, drone, saveAsDraft: false);
        (await Be101World.PostJsonAsync(managerClient, $"/api/v1/missions/{missionId}/dispatch", null)).EnsureSuccessStatusCode();

        foreach (var (role, userId) in new[]
        {
            (UserRoles.Inspector, inspector),
            (UserRoles.Analyst, analyst),
            (UserRoles.Technician, technician)
        })
        {
            var roleClient = _world.Client(userId, role);

            // 403 trên mọi endpoint /projects*
            (await roleClient.GetAsync(ProjectsUrl)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
            (await roleClient.GetAsync($"{ProjectsUrl}/{projectId}")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
            (await roleClient.GetAsync($"{ProjectsUrl}/{projectId}/makeup-towers")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
            (await CreateProjectAsync(roleClient, region, "PRJ-NO", "No", DateTime.UtcNow.AddDays(1), DateTime.UtcNow.AddDays(2), null, [t1]))
                .StatusCode.Should().Be(HttpStatusCode.Forbidden);

            // Nhận projectId/projectCode/projectName read-only trên MF01 & Mission
            var mf01Json = await Be101World.ReadJsonAsync(await roleClient.GetAsync($"{Mf01Url}/{assessmentId}"));
            mf01Json.GetProperty("projectId").GetGuid().Should().Be(projectId);
            mf01Json.GetProperty("projectCode").GetString().Should().Be("PRJ-F9");
            mf01Json.GetProperty("projectName").GetString().Should().Be("Dự án Nam Sài Gòn");

            var missionJson = await Be101World.ReadJsonAsync(await roleClient.GetAsync($"/api/v1/missions/{missionId}"));
            var missionData = missionJson.GetProperty("data");
            missionData.GetProperty("projectId").GetGuid().Should().Be(projectId);
            missionData.GetProperty("projectCode").GetString().Should().Be("PRJ-F9");
            missionData.GetProperty("projectName").GetString().Should().Be("Dự án Nam Sài Gòn");

            var myMissionsJson = await Be101World.ReadJsonAsync(await roleClient.GetAsync("/api/v1/missions/my"));
            var firstMy = myMissionsJson.GetProperty("data")[0];
            firstMy.GetProperty("projectCode").GetString().Should().Be("PRJ-F9");
        }
    }

    // ---------------------------------------------------------------- FR-010 & HC

    [Fact]
    [Trait("Req", "FR-010")]
    public async Task FR010_Auth401_ManagerDirectRegionScope_403Write_404Read_And_AdminGlobal()
    {
        var regionP = await SeedRegionOnlyAsync("202P");
        var regionC = await SeedRegionOnlyAsync("202C", parentId: regionP);
        var managerP = await _world.SeedUserAsync([UserRoles.Manager], regionP);
        var admin = await _world.SeedUserAsync([UserRoles.SystemAdmin]);

        var anonClient = _world.Factory.CreateClient();
        (await anonClient.GetAsync(ProjectsUrl)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        var adminClient = _world.Client(admin, UserRoles.SystemAdmin);
        var managerClient = _world.Client(managerP, UserRoles.Manager);

        var lineC = await CreateLineOrThrowAsync(adminClient, regionC, "LN-202C");
        var tC = await CreateTowerOrThrowAsync(adminClient, regionC, lineC, "T-C1", 1, 10.77, 106.70);
        var projectC = await CreateAndActivateProjectAsync(adminClient, regionC, "PRJ-CHILD", [tC]);

        // Manager vùng cha P không được ghi ở vùng con C -> 403 REGION_OUTSIDE_MANAGER_SCOPE
        var crossWrite = await CreateProjectAsync(managerClient, regionC, "PRJ-C-BAD", "Sai vùng",
            DateTime.UtcNow.AddDays(1), DateTime.UtcNow.AddDays(3), null, [tC]);
        await AssertErrorAsync(crossWrite, HttpStatusCode.Forbidden, "FORBIDDEN", "REGION_OUTSIDE_MANAGER_SCOPE");

        // Manager vùng cha P đọc chi tiết / makeup-towers ở vùng con C -> 404 NOT_FOUND
        await AssertErrorAsync(await managerClient.GetAsync($"{ProjectsUrl}/{projectC}"), HttpStatusCode.NotFound, "NOT_FOUND");
        await AssertErrorAsync(await managerClient.GetAsync($"{ProjectsUrl}/{projectC}/makeup-towers"), HttpStatusCode.NotFound, "NOT_FOUND");

        // Manager xem danh sách không thấy project vùng C
        var listJson = await Be101World.ReadJsonAsync(await managerClient.GetAsync($"{ProjectsUrl}?page=1&pageSize=10"));
        listJson.GetProperty("data").GetProperty("items").GetArrayLength().Should().Be(0);

        // SystemAdmin xem được toàn hệ thống
        var adminList = await Be101World.ReadJsonAsync(await adminClient.GetAsync($"{ProjectsUrl}?page=1&pageSize=10"));
        adminList.GetProperty("data").GetProperty("items").GetArrayLength().Should().BeGreaterOrEqualTo(1);
    }

    [Fact]
    [Trait("Req", "HC-04")]
    public async Task HC04_ProjectsList_Pagination_OrderingDesc_CamelCase_UtcZ_NoNA()
    {
        var region = await SeedRegionOnlyAsync("202HC4");
        var admin = await _world.SeedUserAsync([UserRoles.SystemAdmin]);
        var client = _world.Client(admin, UserRoles.SystemAdmin);

        await CreateProjectAsync(client, region, "PRJ-ORDER-1", "First", DateTime.UtcNow.AddDays(1), DateTime.UtcNow.AddDays(3), null, null);
        await Task.Delay(15);
        await CreateProjectAsync(client, region, "PRJ-ORDER-2", "Second", DateTime.UtcNow.AddDays(1), DateTime.UtcNow.AddDays(3), null, null);

        var resp = await client.GetAsync($"{ProjectsUrl}?page=1&pageSize=10");
        resp.StatusCode.Should().Be(HttpStatusCode.OK);
        var raw = await resp.Content.ReadAsStringAsync();
        raw.Should().NotContain("\"N/A\"");

        using var doc = JsonDocument.Parse(raw);
        var root = doc.RootElement;
        root.GetProperty("success").GetBoolean().Should().BeTrue();
        var data = root.GetProperty("data");
        var pagination = data.GetProperty("pagination");
        pagination.GetProperty("page").GetInt32().Should().Be(1);
        pagination.GetProperty("pageSize").GetInt32().Should().Be(10);
        pagination.TryGetProperty("pageIndex", out _).Should().BeFalse();

        var items = data.GetProperty("items");
        items.GetArrayLength().Should().Be(2);
        items[0].GetProperty("projectCode").GetString().Should().Be("PRJ-ORDER-2", "mặc định CreatedAt DESC");
        items[0].GetProperty("createdAt").GetString().Should().EndWith("Z");

        var invalidPage = await client.GetAsync($"{ProjectsUrl}?page=0&pageSize=10");
        invalidPage.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    // ---------------------------------------------------------------- Helpers

    private Task<Guid> SeedRegionOnlyAsync(string suffix, Guid? parentId = null) =>
        _world.WithDbAsync(async db =>
        {
            var tag = Guid.NewGuid().ToString("N");
            var resolvedParentId = parentId;
            if (!resolvedParentId.HasValue)
            {
                var parent = new Region
                {
                    Id = Guid.NewGuid(),
                    Code = $"P-{suffix}-{tag}"[..16],
                    Name = $"Province {suffix}",
                    Type = "Province"
                };
                db.Regions.Add(parent);
                resolvedParentId = parent.Id;
            }

            var region = new Region
            {
                Id = Guid.NewGuid(),
                Code = $"R-{suffix}-{tag}"[..16],
                Name = $"Region {suffix}",
                Type = "Ward",
                ParentId = resolvedParentId
            };
            db.Regions.Add(region);
            await db.SaveChangesAsync();
            return region.Id;
        });

    private static async Task<Guid> CreateLineOrThrowAsync(HttpClient client, Guid regionId, string lineCode)
    {
        var resp = await Be101World.PostJsonAsync(client, "/api/v1/lines", new
        {
            regionId,
            lineCode,
            name = $"Line {lineCode}",
            voltageKv = 110
        });
        resp.StatusCode.Should().Be(HttpStatusCode.Created, await resp.Content.ReadAsStringAsync());
        return (await Be101World.ReadJsonAsync(resp)).GetProperty("data").GetProperty("id").GetGuid();
    }

    private static async Task<Guid> CreateTowerOrThrowAsync(
        HttpClient client, Guid regionId, Guid lineId, string towerCode, int sequenceOrder, double lat, double lng, bool isActive = true)
    {
        var resp = await Be101World.PostJsonAsync(client, "/api/v1/towers", new
        {
            regionId,
            transmissionLineId = lineId,
            towerCode,
            towerType = "Suspension",
            sequenceOrder,
            latitude = lat,
            longitude = lng,
            isActive,
            address = $"Addr {towerCode}"
        });
        resp.StatusCode.Should().Be(HttpStatusCode.Created, await resp.Content.ReadAsStringAsync());
        return (await Be101World.ReadJsonAsync(resp)).GetProperty("data").GetProperty("id").GetGuid();
    }

    private static Task<HttpResponseMessage> CreateProjectAsync(
        HttpClient client, Guid regionId, string projectCode, string name, DateTime startDate, DateTime endDate,
        IReadOnlyCollection<Guid>? transmissionLineIds, IReadOnlyCollection<Guid>? towerIds) =>
        Be101World.PostJsonAsync(client, ProjectsUrl, new
        {
            projectCode,
            name,
            description = "BE-REQ-202 Gate 5",
            regionId,
            startDate,
            endDate,
            transmissionLineIds,
            towerIds
        });

    private static async Task<Guid> CreateAndActivateProjectAsync(
        HttpClient client, Guid regionId, string projectCode, IReadOnlyCollection<Guid> towerIds,
        DateTime? startDate = null, DateTime? endDate = null, string name = "Test Project")
    {
        var start = startDate ?? DateTime.UtcNow.AddDays(1);
        var end = endDate ?? DateTime.UtcNow.AddDays(10);
        var createResp = await CreateProjectAsync(client, regionId, projectCode, name, start, end, null, towerIds);
        createResp.StatusCode.Should().Be(HttpStatusCode.Created, await createResp.Content.ReadAsStringAsync());
        var id = (await Be101World.ReadJsonAsync(createResp)).GetProperty("data").GetProperty("id").GetGuid();
        var actResp = await client.PostAsync($"{ProjectsUrl}/{id}/activate", null);
        actResp.StatusCode.Should().Be(HttpStatusCode.OK, await actResp.Content.ReadAsStringAsync());
        return id;
    }

    private static object Mf01ProjectPayload(
        Guid regionId, Guid? projectId, IReadOnlyCollection<Guid> towerIds, DateTime plannedStart, DateTime plannedEnd) => new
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

    private static async Task<Guid> CreateReadyAssessmentAsync(
        HttpClient client, Guid regionId, Guid projectId, IReadOnlyCollection<Guid> towerIds, DateTime start, DateTime end)
    {
        var resp = await Be101World.PostJsonAsync(client, Mf01Url, Mf01ProjectPayload(regionId, projectId, towerIds, start, end));
        resp.StatusCode.Should().Be(HttpStatusCode.OK, await resp.Content.ReadAsStringAsync());
        var json = await Be101World.ReadJsonAsync(resp);
        json.GetProperty("status").GetString().Should().Be("Ready", json.GetRawText());
        return json.GetProperty("id").GetGuid();
    }

    private static async Task<Guid> CreateMissionFromAssessmentAsync(
        HttpClient client, Guid assessmentId, string title,
        Guid inspectorId, Guid analystId, Guid technicianId, Guid droneId, bool saveAsDraft)
    {
        var resp = await Be101World.PostJsonAsync(client, $"{Mf01Url}/{assessmentId}/create-mission", new
        {
            assessmentId,
            title,
            description = "Gate 5 mission",
            personnel = new[]
            {
                new { userId = inspectorId, role = "INSPECTOR", isRequired = true },
                new { userId = analystId, role = "ANALYST", isRequired = true },
                new { userId = technicianId, role = "TECHNICIAN", isRequired = true }
            },
            droneIds = new[] { droneId },
            saveAsDraft
        });
        resp.StatusCode.Should().Be(HttpStatusCode.OK, await resp.Content.ReadAsStringAsync());
        return (await Be101World.ReadJsonAsync(resp)).GetProperty("id").GetGuid();
    }

    private static Task<HttpResponseMessage> PutJsonAsync(HttpClient client, string url, object body) =>
        client.PutAsJsonAsync(url, body, Be101World.Json);

    private static async Task AssertErrorAsync(
        HttpResponseMessage response, HttpStatusCode expectedStatus, string expectedErrorCode, string? expectedMessage = null)
    {
        var raw = await response.Content.ReadAsStringAsync();
        response.StatusCode.Should().Be(expectedStatus, raw);
        using var doc = JsonDocument.Parse(raw);
        var root = doc.RootElement;
        root.GetProperty("success").GetBoolean().Should().BeFalse(raw);
        root.GetProperty("errorCode").GetString().Should().Be(expectedErrorCode, raw);
        if (expectedMessage is not null)
            root.GetProperty("message").GetString().Should().Be(expectedMessage, raw);
    }
}
