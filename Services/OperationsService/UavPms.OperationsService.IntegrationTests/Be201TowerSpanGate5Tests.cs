using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using NetTopologySuite.Geometries;
using UavPms.OperationsService.Domain.Entities;
using UavPms.OperationsService.Domain.Enums;
using UavPms.Shared.Contracts.Constants;

namespace UavPms.OperationsService.IntegrationTests;

/// <summary>
/// BE-REQ-201 Gate 5: chạy HTTP + JWT Bearer thật qua WebApplicationFactory của OperationsService
/// (DB InMemory qua Be101World theo quy ước Gate 5 in-process).
/// </summary>
[Trait("Spec", "BE-REQ-201")]
public sealed class Be201TowerSpanGate5Tests : IDisposable
{
    private readonly Be101World _world = new();

    public void Dispose() => _world.Dispose();

    // ---------------------------------------------------------------- FR-001

    [Fact]
    [Trait("Req", "FR-001")]
    public async Task FR001_Lines_Crud_DuplicateCode_InvalidVoltage_And_RegionChangeWithTowers()
    {
        var regionA = await SeedRegionOnlyAsync("A");
        var regionB = await SeedRegionOnlyAsync("B");
        var managerA = await _world.SeedUserAsync([UserRoles.Manager], regionA);
        var admin = await _world.SeedUserAsync([UserRoles.SystemAdmin]);
        var managerClient = _world.Client(managerA, UserRoles.Manager);
        var adminClient = _world.Client(admin, UserRoles.SystemAdmin);

        var createResp = await CreateLineAsync(managerClient, regionA, "LN-110-01", "Tuyến 110kV số 1");
        createResp.StatusCode.Should().Be(HttpStatusCode.Created, await createResp.Content.ReadAsStringAsync());
        var createJson = await Be101World.ReadJsonAsync(createResp);
        createJson.GetProperty("success").GetBoolean().Should().BeTrue();
        var lineData = createJson.GetProperty("data");
        var lineId = lineData.GetProperty("id").GetGuid();
        lineData.GetProperty("lineCode").GetString().Should().Be("LN-110-01");
        lineData.GetProperty("voltageKv").GetInt32().Should().Be(110);
        lineData.GetProperty("isActive").GetBoolean().Should().BeTrue();
        lineData.GetProperty("createdAt").GetString().Should().EndWith("Z");

        var dupResp = await CreateLineAsync(managerClient, regionA, "ln-110-01", "Tuyến trùng mã");
        await AssertErrorAsync(dupResp, HttpStatusCode.Conflict, "DUPLICATE_LINE_CODE");

        var badVoltResp = await CreateLineAsync(managerClient, regionA, "LN-220-01", "Tuyến sai cấp áp", voltageKv: 220);
        await AssertErrorAsync(badVoltResp, HttpStatusCode.BadRequest, "INVALID_VOLTAGE_LEVEL");

        var updateResp = await PutJsonAsync(managerClient, $"/api/v1/lines/{lineId}", new
        {
            regionId = regionA,
            lineCode = "LN-110-01",
            name = "Tuyến 110kV số 1 (cập nhật)",
            voltageKv = 110,
            description = "Mô tả mới",
            isActive = true
        });
        updateResp.StatusCode.Should().Be(HttpStatusCode.OK, await updateResp.Content.ReadAsStringAsync());

        var towerResp = await CreateTowerAsync(managerClient, regionA, lineId, "T-01", 1, 10.770, 106.700);
        towerResp.StatusCode.Should().Be(HttpStatusCode.Created, await towerResp.Content.ReadAsStringAsync());

        var moveRegionResp = await PutJsonAsync(adminClient, $"/api/v1/lines/{lineId}", new
        {
            regionId = regionB,
            lineCode = "LN-110-01",
            name = "Đổi vùng khi còn cột",
            voltageKv = 110,
            isActive = true
        });
        await AssertErrorAsync(moveRegionResp, HttpStatusCode.Conflict, "LINE_HAS_TOWERS");

        var emptyResp = await CreateLineAsync(managerClient, regionA, "LN-110-EMPTY", "Tuyến trống");
        emptyResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var emptyLineId = (await Be101World.ReadJsonAsync(emptyResp)).GetProperty("data").GetProperty("id").GetGuid();

        var deleteEmptyResp = await managerClient.DeleteAsync($"/api/v1/lines/{emptyLineId}");
        deleteEmptyResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var deletedEmptyDetail = await managerClient.GetAsync($"/api/v1/lines/{emptyLineId}");
        deletedEmptyDetail.StatusCode.Should().Be(HttpStatusCode.OK);
        (await Be101World.ReadJsonAsync(deletedEmptyDetail)).GetProperty("data").GetProperty("isActive").GetBoolean().Should().BeFalse();
    }

    [Fact]
    [Trait("Req", "FR-001")]
    public async Task FR001_Q4a_DeleteLine_WithNonDeletedTowers_Returns409_LineHasTowers()
    {
        var regionA = await SeedRegionOnlyAsync("Q4A");
        var managerA = await _world.SeedUserAsync([UserRoles.Manager], regionA);
        var client = _world.Client(managerA, UserRoles.Manager);

        var lineId = await CreateLineOrThrowAsync(client, regionA, "LN-Q4A-01");
        (await CreateTowerAsync(client, regionA, lineId, "T-Q4A-1", 1, 10.77, 106.70)).StatusCode
            .Should().Be(HttpStatusCode.Created);

        var deleteResp = await client.DeleteAsync($"/api/v1/lines/{lineId}");
        await AssertErrorAsync(deleteResp, HttpStatusCode.Conflict, "LINE_HAS_TOWERS");

        var stillThere = await client.GetAsync($"/api/v1/lines/{lineId}");
        stillThere.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    // ---------------------------------------------------------------- FR-002

    [Fact]
    [Trait("Req", "FR-002")]
    public async Task FR002_Towers_TowerType_UniquePerLine_And_RegionMismatch()
    {
        var regionA = await SeedRegionOnlyAsync("2A");
        var regionB = await SeedRegionOnlyAsync("2B");
        var admin = await _world.SeedUserAsync([UserRoles.SystemAdmin]);
        var adminClient = _world.Client(admin, UserRoles.SystemAdmin);

        var lineA = await CreateLineOrThrowAsync(adminClient, regionA, "LN-2A");
        var lineB = await CreateLineOrThrowAsync(adminClient, regionB, "LN-2B");

        var createA = await CreateTowerAsync(adminClient, regionA, lineA, "T-01", 1, 10.770, 106.700, "Suspension");
        createA.StatusCode.Should().Be(HttpStatusCode.Created, await createA.Content.ReadAsStringAsync());
        var towerAData = (await Be101World.ReadJsonAsync(createA)).GetProperty("data");
        towerAData.GetProperty("towerType").GetString().Should().Be("Suspension");
        towerAData.TryGetProperty("poleType", out _).Should().BeFalse("TowerDto không được giữ field poleType");

        var createB = await CreateTowerAsync(adminClient, regionB, lineB, "T-01", 1, 10.880, 106.880, "Tension");
        createB.StatusCode.Should().Be(HttpStatusCode.Created, "Hai tuyến khác nhau được phép dùng cùng TowerCode");

        var dupOnA = await CreateTowerAsync(adminClient, regionA, lineA, "T-01", 2, 10.771, 106.701, "Anchor");
        await AssertErrorAsync(dupOnA, HttpStatusCode.Conflict, "DUPLICATE_TOWER_CODE");

        var mismatch = await CreateTowerAsync(adminClient, regionB, lineA, "T-02", 2, 10.772, 106.702, "Suspension");
        await AssertErrorAsync(mismatch, HttpStatusCode.BadRequest, "TOWER_LINE_REGION_MISMATCH");

        var gisResp = await adminClient.GetAsync("/api/v1/gis/infrastructure");
        gisResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var gisTowers = (await Be101World.ReadJsonAsync(gisResp)).GetProperty("data").GetProperty("towers");
        gisTowers.GetArrayLength().Should().BeGreaterOrEqualTo(2);
        foreach (var tower in gisTowers.EnumerateArray())
        {
            tower.TryGetProperty("towerType", out _).Should().BeTrue();
            tower.TryGetProperty("poleType", out _).Should().BeFalse();
        }
    }

    [Fact]
    [Trait("Req", "FR-002")]
    public async Task FR002_Q1C_LegacyNullLineTowerPreserved_And_V3WriteRequiresLineId()
    {
        var regionA = await SeedRegionOnlyAsync("Q1C");
        var legacyTowerId = await _world.WithDbAsync(async db =>
        {
            var tower = new Tower
            {
                Id = Guid.NewGuid(),
                RegionId = regionA,
                TowerCode = "LEGACY-T-01",
                Address = "Legacy",
                Geom = new Point(106.70, 10.77) { SRID = 4326 }
            };
            db.Towers.Add(tower);
            await db.SaveChangesAsync();
            return tower.Id;
        });

        var admin = await _world.SeedUserAsync([UserRoles.SystemAdmin]);
        var client = _world.Client(admin, UserRoles.SystemAdmin);

        var legacyGet = await client.GetAsync($"/api/v1/towers/{legacyTowerId}");
        legacyGet.StatusCode.Should().Be(HttpStatusCode.OK);
        var legacyData = (await Be101World.ReadJsonAsync(legacyGet)).GetProperty("data");
        legacyData.TryGetProperty("transmissionLineId", out var lineProp).Should().BeTrue();
        lineProp.ValueKind.Should().Be(JsonValueKind.Null);

        var linesData = (await Be101World.ReadJsonAsync(await client.GetAsync("/api/v1/lines"))).GetProperty("data");
        linesData.GetProperty("items").GetArrayLength().Should().Be(0, "Q1=C: không tự tạo tuyến legacy");

        var spansData = (await Be101World.ReadJsonAsync(await client.GetAsync("/api/v1/spans"))).GetProperty("data");
        spansData.GetProperty("items").GetArrayLength().Should().Be(0, "Q1=C: không tự sinh Span cho cột cũ");

        var createNoLine = await Be101World.PostJsonAsync(client, "/api/v1/towers", new
        {
            regionId = regionA,
            towerCode = "V3-NO-LINE",
            towerType = "Suspension",
            latitude = 10.77,
            longitude = 106.70
        });
        await AssertErrorAsync(createNoLine, HttpStatusCode.BadRequest, "VALIDATION_ERROR");

        var updateNoLine = await PutJsonAsync(client, $"/api/v1/towers/{legacyTowerId}", new
        {
            regionId = regionA,
            towerCode = "LEGACY-T-01",
            towerType = "Suspension",
            latitude = 10.77,
            longitude = 106.70
        });
        await AssertErrorAsync(updateNoLine, HttpStatusCode.BadRequest, "VALIDATION_ERROR");
    }

    // ---------------------------------------------------------------- FR-003

    [Fact]
    [Trait("Req", "FR-003")]
    public async Task FR003_Q2a_Q5a_ImportTowersCsv_AutoSequencesAndGeneratesSpans()
    {
        var regionA = await SeedRegionOnlyAsync("IMP");
        var manager = await _world.SeedUserAsync([UserRoles.Manager], regionA);
        var client = _world.Client(manager, UserRoles.Manager);

        var lineId = await CreateLineOrThrowAsync(client, regionA, "LN-110-01");
        (await CreateTowerAsync(client, regionA, lineId, "T-01", 1, 10.7700, 106.7000, "Anchor")).StatusCode
            .Should().Be(HttpStatusCode.Created);

        var csv = """
            TransmissionLineCode,TowerCode,Latitude,Longitude,TowerType,Address,SequenceOrder
            LN-110-01,T-02,10.7720,106.7010,Suspension,Diem 2,
            LN-110-01,T-03,10.7740,106.7020,Tension,Diem 3,
            LN-110-01,T-04,10.7760,106.7030,Anchor,Diem 4,
            LN-110-01,T-BAD-LAT,95.0000,106.7030,Suspension,Loi toa do,
            LN-MISSING,T-BAD-LINE,10.7780,106.7040,Suspension,Thieu tuyen,
            """;

        var importResp = await UploadCsvAsync(client, "/api/v1/towers/import", csv);
        importResp.StatusCode.Should().Be(HttpStatusCode.OK, await importResp.Content.ReadAsStringAsync());
        var importData = (await Be101World.ReadJsonAsync(importResp)).GetProperty("data");
        importData.GetProperty("importedCount").GetInt32().Should().Be(3);
        importData.GetProperty("skippedCount").GetInt32().Should().Be(2);

        var detailResp = await client.GetAsync($"/api/v1/lines/{lineId}");
        detailResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var detailData = (await Be101World.ReadJsonAsync(detailResp)).GetProperty("data");

        var towers = detailData.GetProperty("towers").EnumerateArray().ToList();
        towers.Select(t => t.GetProperty("towerCode").GetString()).Should().Equal("T-01", "T-02", "T-03", "T-04");
        towers.Select(t => t.GetProperty("sequenceOrder").GetInt32()).Should().Equal(1, 2, 3, 4);
        towers[1].GetProperty("towerType").GetString().Should().Be("Suspension");

        var spans = detailData.GetProperty("spans").EnumerateArray().ToList();
        spans.Select(s => s.GetProperty("spanCode").GetString())
            .Should().Equal("LN-110-01:T-01-T-02", "LN-110-01:T-02-T-03", "LN-110-01:T-03-T-04");
        foreach (var span in spans)
        {
            span.GetProperty("isActive").GetBoolean().Should().BeTrue();
            span.GetProperty("lengthMeters").GetDouble().Should().BeGreaterThan(0);
            span.GetProperty("geometry").GetProperty("type").GetString().Should().Be("LineString");
        }
    }

    // ---------------------------------------------------------------- FR-004

    [Fact]
    [Trait("Req", "FR-004")]
    public async Task FR004_Q5a_Q5b_ReorderLineTowers_PreservesUnchangedAndDeactivatesOldSpans()
    {
        var regionA = await SeedRegionOnlyAsync("REO");
        var manager = await _world.SeedUserAsync([UserRoles.Manager], regionA);
        var client = _world.Client(manager, UserRoles.Manager);

        var lineId = await CreateLineOrThrowAsync(client, regionA, "LN-110-01");
        var t1 = await CreateTowerOrThrowAsync(client, regionA, lineId, "T1", 1, 10.770, 106.700);
        var t2 = await CreateTowerOrThrowAsync(client, regionA, lineId, "T2", 2, 10.772, 106.700);
        var t3 = await CreateTowerOrThrowAsync(client, regionA, lineId, "T3", 3, 10.774, 106.700);
        var t4 = await CreateTowerOrThrowAsync(client, regionA, lineId, "T4", 4, 10.776, 106.700);

        var beforeDetail = (await Be101World.ReadJsonAsync(await client.GetAsync($"/api/v1/lines/{lineId}"))).GetProperty("data");
        var initialSpans = beforeDetail.GetProperty("spans").EnumerateArray().ToList();
        initialSpans.Should().HaveCount(3);
        var s12Id = initialSpans[0].GetProperty("id").GetGuid();
        var s23Id = initialSpans[1].GetProperty("id").GetGuid();
        var s34Id = initialSpans[2].GetProperty("id").GetGuid();

        var reorderResp = await PutJsonAsync(client, $"/api/v1/lines/{lineId}/towers/reorder", new
        {
            orderedTowerIds = new[] { t1, t2, t4, t3 }
        });
        reorderResp.StatusCode.Should().Be(HttpStatusCode.OK, await reorderResp.Content.ReadAsStringAsync());
        var reorderData = (await Be101World.ReadJsonAsync(reorderResp)).GetProperty("data");
        reorderData.GetProperty("unchangedSpanCount").GetInt32().Should().Be(1);
        reorderData.GetProperty("deactivatedSpanCount").GetInt32().Should().Be(2);
        reorderData.GetProperty("createdSpanCount").GetInt32().Should().Be(2);

        var afterDetail = (await Be101World.ReadJsonAsync(await client.GetAsync($"/api/v1/lines/{lineId}"))).GetProperty("data");
        afterDetail.GetProperty("towers").EnumerateArray()
            .Select(t => t.GetProperty("towerCode").GetString())
            .Should().Equal("T1", "T2", "T4", "T3");

        var activeSpans = afterDetail.GetProperty("spans").EnumerateArray().ToList();
        activeSpans.Should().HaveCount(3);
        activeSpans[0].GetProperty("id").GetGuid().Should().Be(s12Id, "S12 không đổi phải giữ nguyên Id");
        activeSpans.Select(s => s.GetProperty("spanCode").GetString())
            .Should().Equal("LN-110-01:T1-T2", "LN-110-01:T2-T4", "LN-110-01:T4-T3");

        foreach (var oldSpanId in new[] { s23Id, s34Id })
        {
            var oldResp = await client.GetAsync($"/api/v1/spans/{oldSpanId}");
            oldResp.StatusCode.Should().Be(HttpStatusCode.OK, "Span ngắt kết nối phải còn row lịch sử, không xóa vật lý");
            var oldData = (await Be101World.ReadJsonAsync(oldResp)).GetProperty("data");
            oldData.GetProperty("isActive").GetBoolean().Should().BeFalse();
        }
    }

    // ---------------------------------------------------------------- FR-005

    [Theory]
    [Trait("Req", "FR-005")]
    [InlineData(MissionStatus.Draft)]
    [InlineData(MissionStatus.Confirmed)]
    [InlineData(MissionStatus.InProgress)]
    [InlineData(MissionStatus.Suspended)]
    public async Task FR005_UnfinishedMissionGuard_BlocksReorderDeactivateDelete_Returns409(MissionStatus status)
    {
        var regionA = await SeedRegionOnlyAsync("G409");
        var manager = await _world.SeedUserAsync([UserRoles.Manager], regionA);
        var client = _world.Client(manager, UserRoles.Manager);

        var lineId = await CreateLineOrThrowAsync(client, regionA, $"LN-G-{status}");
        var t1 = await CreateTowerOrThrowAsync(client, regionA, lineId, "T1", 1, 10.770, 106.700);
        var t2 = await CreateTowerOrThrowAsync(client, regionA, lineId, "T2", 2, 10.772, 106.700);
        var t3 = await CreateTowerOrThrowAsync(client, regionA, lineId, "T3", 3, 10.774, 106.700);

        await SeedMissionTargetingAsync(regionA, manager, status, t2);

        var reorderResp = await PutJsonAsync(client, $"/api/v1/lines/{lineId}/towers/reorder", new
        {
            orderedTowerIds = new[] { t1, t3, t2 }
        });
        await AssertErrorAsync(reorderResp, HttpStatusCode.Conflict, ConflictErrorCodes.ResourceInActiveMission);

        var deactivateTowerResp = await PutJsonAsync(client, $"/api/v1/towers/{t2}", new
        {
            regionId = regionA,
            transmissionLineId = lineId,
            towerCode = "T2",
            towerType = "Suspension",
            sequenceOrder = 2,
            latitude = 10.772,
            longitude = 106.700,
            isActive = false
        });
        await AssertErrorAsync(deactivateTowerResp, HttpStatusCode.Conflict, ConflictErrorCodes.ResourceInActiveMission);

        var deleteTowerResp = await client.DeleteAsync($"/api/v1/towers/{t2}");
        await AssertErrorAsync(deleteTowerResp, HttpStatusCode.Conflict, ConflictErrorCodes.ResourceInActiveMission);

        var deleteLineResp = await client.DeleteAsync($"/api/v1/lines/{lineId}");
        await AssertErrorAsync(deleteLineResp, HttpStatusCode.Conflict, ConflictErrorCodes.ResourceInActiveMission);

        var deactivateLineResp = await PutJsonAsync(client, $"/api/v1/lines/{lineId}", new
        {
            regionId = regionA,
            lineCode = $"LN-G-{status}",
            name = "Line",
            voltageKv = 110,
            isActive = false
        });
        await AssertErrorAsync(deactivateLineResp, HttpStatusCode.Conflict, ConflictErrorCodes.ResourceInActiveMission);
    }

    [Theory]
    [Trait("Req", "FR-005")]
    [InlineData(MissionStatus.Completed)]
    [InlineData(MissionStatus.Cancelled)]
    public async Task FR005_FinishedMission_DoesNotBlockDeactivateOrDelete(MissionStatus status)
    {
        var regionA = await SeedRegionOnlyAsync("GFIN");
        var manager = await _world.SeedUserAsync([UserRoles.Manager], regionA);
        var client = _world.Client(manager, UserRoles.Manager);

        var lineId = await CreateLineOrThrowAsync(client, regionA, $"LN-FIN-{status}");
        var t1 = await CreateTowerOrThrowAsync(client, regionA, lineId, "T1", 1, 10.770, 106.700);
        var t2 = await CreateTowerOrThrowAsync(client, regionA, lineId, "T2", 2, 10.772, 106.700);
        await SeedMissionTargetingAsync(regionA, manager, status, t2);

        var reorderResp = await PutJsonAsync(client, $"/api/v1/lines/{lineId}/towers/reorder", new
        {
            orderedTowerIds = new[] { t2, t1 }
        });
        reorderResp.StatusCode.Should().Be(HttpStatusCode.OK, await reorderResp.Content.ReadAsStringAsync());

        var deleteResp = await client.DeleteAsync($"/api/v1/towers/{t2}");
        deleteResp.StatusCode.Should().Be(HttpStatusCode.OK, await deleteResp.Content.ReadAsStringAsync());
    }

    // ---------------------------------------------------------------- FR-006

    [Fact]
    [Trait("Req", "FR-006")]
    public async Task FR006_Q4b_DeactivateAndReactivateTower_NeverAutoBridgesSpans()
    {
        var regionA = await SeedRegionOnlyAsync("Q4B");
        var manager = await _world.SeedUserAsync([UserRoles.Manager], regionA);
        var client = _world.Client(manager, UserRoles.Manager);

        var lineId = await CreateLineOrThrowAsync(client, regionA, "LN-Q4B");
        var t1 = await CreateTowerOrThrowAsync(client, regionA, lineId, "T1", 1, 10.770, 106.700);
        var t2 = await CreateTowerOrThrowAsync(client, regionA, lineId, "T2", 2, 10.772, 106.700);
        var t3 = await CreateTowerOrThrowAsync(client, regionA, lineId, "T3", 3, 10.774, 106.700);

        var deactivateResp = await PutJsonAsync(client, $"/api/v1/towers/{t2}", new
        {
            regionId = regionA,
            transmissionLineId = lineId,
            towerCode = "T2",
            towerType = "Suspension",
            sequenceOrder = 2,
            latitude = 10.772,
            longitude = 106.700,
            isActive = false
        });
        deactivateResp.StatusCode.Should().Be(HttpStatusCode.OK, await deactivateResp.Content.ReadAsStringAsync());
        (await Be101World.ReadJsonAsync(deactivateResp)).GetProperty("data").GetProperty("isActive").GetBoolean().Should().BeFalse();

        var activeSpansAfterDeactivate = (await Be101World.ReadJsonAsync(
            await client.GetAsync($"/api/v1/spans?transmissionLineId={lineId}")))
            .GetProperty("data").GetProperty("items");
        activeSpansAfterDeactivate.GetArrayLength().Should().Be(0, "Tắt cột giữa không được tự nối T1->T3");

        var allSpansAfterDeactivate = (await Be101World.ReadJsonAsync(
            await client.GetAsync($"/api/v1/spans?transmissionLineId={lineId}&includeInactive=true")))
            .GetProperty("data").GetProperty("items");
        allSpansAfterDeactivate.GetArrayLength().Should().Be(2);
        allSpansAfterDeactivate.EnumerateArray().All(s => !s.GetProperty("isActive").GetBoolean()).Should().BeTrue();
        var oldSpanIds = allSpansAfterDeactivate.EnumerateArray().Select(s => s.GetProperty("id").GetGuid()).OrderBy(x => x).ToList();

        var reactivateResp = await PutJsonAsync(client, $"/api/v1/towers/{t2}", new
        {
            regionId = regionA,
            transmissionLineId = lineId,
            towerCode = "T2",
            towerType = "Suspension",
            sequenceOrder = 2,
            latitude = 10.772,
            longitude = 106.700,
            isActive = true
        });
        reactivateResp.StatusCode.Should().Be(HttpStatusCode.OK);
        (await Be101World.ReadJsonAsync(reactivateResp)).GetProperty("data").GetProperty("isActive").GetBoolean().Should().BeTrue();

        var activeSpansAfterReactivate = (await Be101World.ReadJsonAsync(
            await client.GetAsync($"/api/v1/spans?transmissionLineId={lineId}")))
            .GetProperty("data").GetProperty("items");
        activeSpansAfterReactivate.GetArrayLength().Should().Be(2, "BE-REQ-208 supersede Q4b: bật lại cột khôi phục 2 Span kề");
        var restoredSpanIds = activeSpansAfterReactivate.EnumerateArray().Select(s => s.GetProperty("id").GetGuid()).OrderBy(x => x).ToList();
        restoredSpanIds.Should().BeEquivalentTo(oldSpanIds, "B2: ưu tiên kích hoạt lại Span cũ cùng cặp cột để giữ nguyên Id");

        var reorderResp = await PutJsonAsync(client, $"/api/v1/lines/{lineId}/towers/reorder", new
        {
            orderedTowerIds = new[] { t1, t2, t3 }
        });
        reorderResp.StatusCode.Should().Be(HttpStatusCode.OK);

        var restoredSpans = (await Be101World.ReadJsonAsync(
            await client.GetAsync($"/api/v1/spans?transmissionLineId={lineId}")))
            .GetProperty("data").GetProperty("items");
        restoredSpans.GetArrayLength().Should().Be(2);
    }

    // ---------------------------------------------------------------- FR-007

    [Fact]
    [Trait("Req", "FR-007")]
    public async Task FR007_UpdateTowerCoordinates_CascadesOnlyToActiveAdjacentSpans()
    {
        var regionA = await SeedRegionOnlyAsync("CRD");
        var manager = await _world.SeedUserAsync([UserRoles.Manager], regionA);
        var client = _world.Client(manager, UserRoles.Manager);

        var lineId = await CreateLineOrThrowAsync(client, regionA, "LN-CRD");
        var t1 = await CreateTowerOrThrowAsync(client, regionA, lineId, "T1", 1, 10.770, 106.700);
        var t2 = await CreateTowerOrThrowAsync(client, regionA, lineId, "T2", 2, 10.772, 106.700);
        var t3 = await CreateTowerOrThrowAsync(client, regionA, lineId, "T3", 3, 10.774, 106.700);
        var t4 = await CreateTowerOrThrowAsync(client, regionA, lineId, "T4", 4, 10.776, 106.700);

        // Tạo 1 Span lịch sử gắn T2 (T4-T2) rồi chuyển sang IsActive=false bằng reorder về [T1, T2, T3, T4].
        (await PutJsonAsync(client, $"/api/v1/lines/{lineId}/towers/reorder", new
        {
            orderedTowerIds = new[] { t1, t4, t2, t3 }
        })).StatusCode.Should().Be(HttpStatusCode.OK);

        (await PutJsonAsync(client, $"/api/v1/lines/{lineId}/towers/reorder", new
        {
            orderedTowerIds = new[] { t1, t2, t3, t4 }
        })).StatusCode.Should().Be(HttpStatusCode.OK);

        var allSpans = (await Be101World.ReadJsonAsync(
            await client.GetAsync($"/api/v1/spans?transmissionLineId={lineId}&includeInactive=true&pageSize=20")))
            .GetProperty("data").GetProperty("items").EnumerateArray().ToList();

        var oldSpan = allSpans.First(s => !s.GetProperty("isActive").GetBoolean()
            && (s.GetProperty("fromTowerId").GetGuid() == t2 || s.GetProperty("toTowerId").GetGuid() == t2));
        var oldSpanId = oldSpan.GetProperty("id").GetGuid();
        var oldSpanLengthBefore = oldSpan.GetProperty("lengthMeters").GetDouble();
        var oldSpanCoordsBefore = oldSpan.GetProperty("geometry").GetProperty("coordinates").GetRawText();

        var activeS12Before = allSpans.Single(s => s.GetProperty("isActive").GetBoolean() && s.GetProperty("spanCode").GetString() == "LN-CRD:T1-T2");
        var s12Id = activeS12Before.GetProperty("id").GetGuid();
        var s12LengthBefore = activeS12Before.GetProperty("lengthMeters").GetDouble();

        var moveResp = await PutJsonAsync(client, $"/api/v1/towers/{t2}", new
        {
            regionId = regionA,
            transmissionLineId = lineId,
            towerCode = "T2",
            towerType = "Suspension",
            sequenceOrder = 2,
            latitude = 10.7900,
            longitude = 106.7200,
            isActive = true
        });
        moveResp.StatusCode.Should().Be(HttpStatusCode.OK, await moveResp.Content.ReadAsStringAsync());

        var s12After = (await Be101World.ReadJsonAsync(await client.GetAsync($"/api/v1/spans/{s12Id}"))).GetProperty("data");
        s12After.GetProperty("lengthMeters").GetDouble().Should().NotBe(s12LengthBefore);
        s12After.GetProperty("toLatitude").GetDouble().Should().BeApproximately(10.7900, 0.0001);
        s12After.GetProperty("toLongitude").GetDouble().Should().BeApproximately(106.7200, 0.0001);

        var oldAfter = (await Be101World.ReadJsonAsync(await client.GetAsync($"/api/v1/spans/{oldSpanId}"))).GetProperty("data");
        oldAfter.GetProperty("isActive").GetBoolean().Should().BeFalse();
        oldAfter.GetProperty("lengthMeters").GetDouble().Should().Be(oldSpanLengthBefore);
        oldAfter.GetProperty("geometry").GetProperty("coordinates").GetRawText().Should().Be(oldSpanCoordsBefore);
    }

    // ---------------------------------------------------------------- FR-008

    [Fact]
    [Trait("Req", "FR-008")]
    public async Task FR008_Q6_ReadScopeFiveRoles_DirectRegionOnly_OrderingAndEmptyForUnscoped()
    {
        var parentId = await SeedRegionOnlyAsync("P");
        var childId = await SeedRegionOnlyAsync("C", parentId);
        var otherId = await SeedRegionOnlyAsync("O");

        var admin = await _world.SeedUserAsync([UserRoles.SystemAdmin]);
        var adminClient = _world.Client(admin, UserRoles.SystemAdmin);

        var lineP1 = await CreateLineOrThrowAsync(adminClient, parentId, "LN-P1");
        var t1 = await CreateTowerOrThrowAsync(adminClient, parentId, lineP1, "TP-1", 1, 10.770, 106.700);
        var t2 = await CreateTowerOrThrowAsync(adminClient, parentId, lineP1, "TP-2", 2, 10.772, 106.700);
        await Task.Delay(25);
        var lineP2 = await CreateLineOrThrowAsync(adminClient, parentId, "LN-P2");

        var lineC = await CreateLineOrThrowAsync(adminClient, childId, "LN-C1");
        await CreateTowerOrThrowAsync(adminClient, childId, lineC, "TC-1", 1, 10.780, 106.710);
        await CreateTowerOrThrowAsync(adminClient, childId, lineC, "TC-2", 2, 10.782, 106.710);

        var lineO = await CreateLineOrThrowAsync(adminClient, otherId, "LN-O1");
        await CreateTowerOrThrowAsync(adminClient, otherId, lineO, "TO-1", 1, 10.790, 106.720);
        await CreateTowerOrThrowAsync(adminClient, otherId, lineO, "TO-2", 2, 10.792, 106.720);

        var adminLines = (await Be101World.ReadJsonAsync(await adminClient.GetAsync("/api/v1/lines?pageSize=20")))
            .GetProperty("data").GetProperty("items").EnumerateArray().Select(l => l.GetProperty("id").GetGuid()).ToList();
        adminLines.Should().Contain([lineP1, lineP2, lineC, lineO]);

        foreach (var role in new[] { UserRoles.Manager, UserRoles.Inspector, UserRoles.Analyst, UserRoles.Technician })
        {
            var userId = await _world.SeedUserAsync([role], parentId);
            var client = _world.Client(userId, role);

            var linesJson = await Be101World.ReadJsonAsync(await client.GetAsync("/api/v1/lines"));
            var visibleLineIds = linesJson.GetProperty("data").GetProperty("items").EnumerateArray()
                .Select(l => l.GetProperty("id").GetGuid()).ToList();
            visibleLineIds.Should().Equal(lineP2, lineP1);

            var spansJson = await Be101World.ReadJsonAsync(await client.GetAsync("/api/v1/spans"));
            var visibleSpans = spansJson.GetProperty("data").GetProperty("items").EnumerateArray().ToList();
            visibleSpans.Should().HaveCount(1);
            visibleSpans[0].GetProperty("regionId").GetGuid().Should().Be(parentId);

            var towersJson = await Be101World.ReadJsonAsync(await client.GetAsync("/api/v1/towers"));
            towersJson.GetProperty("data").GetProperty("items").EnumerateArray()
                .Select(t => t.GetProperty("regionId").GetGuid())
                .Should().OnlyContain(r => r == parentId);

            var gisJson = await Be101World.ReadJsonAsync(await client.GetAsync("/api/v1/gis/infrastructure"));
            gisJson.GetProperty("data").GetProperty("lines").EnumerateArray()
                .Select(l => l.GetProperty("id").GetGuid())
                .Should().BeEquivalentTo([lineP1, lineP2]);
        }

        var unscopedInspector = await _world.SeedUserAsync([UserRoles.Inspector]);
        var unscopedResp = await _world.Client(unscopedInspector, UserRoles.Inspector).GetAsync("/api/v1/lines");
        unscopedResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var unscopedData = (await Be101World.ReadJsonAsync(unscopedResp)).GetProperty("data");
        unscopedData.GetProperty("items").GetArrayLength().Should().Be(0);
        unscopedData.GetProperty("pagination").GetProperty("totalItems").GetInt32().Should().Be(0);

        var sortedTowers = (await Be101World.ReadJsonAsync(
            await adminClient.GetAsync($"/api/v1/towers?transmissionLineId={lineP1}&sortBy=sequenceOrder&sortOrder=asc")))
            .GetProperty("data").GetProperty("items").EnumerateArray()
            .Select(t => t.GetProperty("id").GetGuid()).ToList();
        sortedTowers.Should().Equal(t1, t2);
    }

    // ---------------------------------------------------------------- FR-009

    [Fact]
    [Trait("Req", "FR-009")]
    public async Task FR009_HistoricalQueries_IncludeInactiveSpans_DefaultMapExcludesInactive()
    {
        var regionA = await SeedRegionOnlyAsync("HIS");
        var manager = await _world.SeedUserAsync([UserRoles.Manager], regionA);
        var client = _world.Client(manager, UserRoles.Manager);

        var lineId = await CreateLineOrThrowAsync(client, regionA, "LN-HIS");
        var t1 = await CreateTowerOrThrowAsync(client, regionA, lineId, "T1", 1, 10.770, 106.700);
        var t2 = await CreateTowerOrThrowAsync(client, regionA, lineId, "T2", 2, 10.772, 106.700);
        var t3 = await CreateTowerOrThrowAsync(client, regionA, lineId, "T3", 3, 10.774, 106.700);

        var initialDetail = (await Be101World.ReadJsonAsync(await client.GetAsync($"/api/v1/lines/{lineId}"))).GetProperty("data");
        var s12Id = initialDetail.GetProperty("spans")[0].GetProperty("id").GetGuid();

        (await PutJsonAsync(client, $"/api/v1/lines/{lineId}/towers/reorder", new
        {
            orderedTowerIds = new[] { t1, t3, t2 }
        })).StatusCode.Should().Be(HttpStatusCode.OK);

        var defaultSpans = (await Be101World.ReadJsonAsync(await client.GetAsync($"/api/v1/spans?transmissionLineId={lineId}")))
            .GetProperty("data").GetProperty("items").EnumerateArray().ToList();
        defaultSpans.Select(s => s.GetProperty("id").GetGuid()).Should().NotContain(s12Id);
        defaultSpans.Should().OnlyContain(s => s.GetProperty("isActive").GetBoolean());

        var gisSpans = (await Be101World.ReadJsonAsync(await client.GetAsync("/api/v1/gis/infrastructure")))
            .GetProperty("data").GetProperty("spans").EnumerateArray().Select(s => s.GetProperty("id").GetGuid()).ToList();
        gisSpans.Should().NotContain(s12Id);

        var historySpans = (await Be101World.ReadJsonAsync(
            await client.GetAsync($"/api/v1/spans?transmissionLineId={lineId}&includeInactive=true")))
            .GetProperty("data").GetProperty("items").EnumerateArray().ToList();
        historySpans.Should().Contain(s => s.GetProperty("id").GetGuid() == s12Id && !s.GetProperty("isActive").GetBoolean());

        var singleHistResp = await client.GetAsync($"/api/v1/spans/{s12Id}");
        singleHistResp.StatusCode.Should().Be(HttpStatusCode.OK);
        (await Be101World.ReadJsonAsync(singleHistResp)).GetProperty("data").GetProperty("isActive").GetBoolean().Should().BeFalse();

        var lineWithHistory = (await Be101World.ReadJsonAsync(await client.GetAsync($"/api/v1/lines/{lineId}?includeInactive=true")))
            .GetProperty("data").GetProperty("spans").EnumerateArray().ToList();
        lineWithHistory.Should().Contain(s => s.GetProperty("id").GetGuid() == s12Id && !s.GetProperty("isActive").GetBoolean());
    }

    // ---------------------------------------------------------------- FR-010

    [Fact]
    [Trait("Req", "FR-010")]
    public async Task FR010_AuthN_RbacWrites_CrossRegion_Q3_404_And_Validation400()
    {
        var parentId = await SeedRegionOnlyAsync("10P");
        var childId = await SeedRegionOnlyAsync("10C", parentId);
        var otherId = await SeedRegionOnlyAsync("10O");

        var admin = await _world.SeedUserAsync([UserRoles.SystemAdmin]);
        var adminClient = _world.Client(admin, UserRoles.SystemAdmin);
        var lineP = await CreateLineOrThrowAsync(adminClient, parentId, "LN-10P");
        var towerP1 = await CreateTowerOrThrowAsync(adminClient, parentId, lineP, "TP1", 1, 10.770, 106.700);
        var towerP2 = await CreateTowerOrThrowAsync(adminClient, parentId, lineP, "TP2", 2, 10.772, 106.700);

        var lineC = await CreateLineOrThrowAsync(adminClient, childId, "LN-10C");
        var towerC1 = await CreateTowerOrThrowAsync(adminClient, childId, lineC, "TC1", 1, 10.780, 106.710);
        await CreateTowerOrThrowAsync(adminClient, childId, lineC, "TC2", 2, 10.782, 106.710);
        var spanCId = (await Be101World.ReadJsonAsync(await adminClient.GetAsync($"/api/v1/lines/{lineC}")))
            .GetProperty("data").GetProperty("spans")[0].GetProperty("id").GetGuid();

        var anonClient = _world.Factory.CreateClient();
        (await anonClient.GetAsync("/api/v1/lines")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await anonClient.GetAsync("/api/v1/spans")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        var badJwtClient = _world.Factory.CreateClient();
        badJwtClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", "invalid.jwt.token");
        (await badJwtClient.GetAsync("/api/v1/lines")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        foreach (var role in new[] { UserRoles.Inspector, UserRoles.Analyst, UserRoles.Technician })
        {
            var uid = await _world.SeedUserAsync([role], parentId);
            var c = _world.Client(uid, role);
            (await CreateLineAsync(c, parentId, $"LN-FORBID-{role}", "No")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
            (await PutJsonAsync(c, $"/api/v1/lines/{lineP}/towers/reorder", new { orderedTowerIds = new[] { towerP2, towerP1 } }))
                .StatusCode.Should().Be(HttpStatusCode.Forbidden);
            (await CreateTowerAsync(c, parentId, lineP, $"T-NO-{role}", 3, 10.775, 106.700)).StatusCode
                .Should().Be(HttpStatusCode.Forbidden);
        }

        var managerP = await _world.SeedUserAsync([UserRoles.Manager], parentId);
        var managerClient = _world.Client(managerP, UserRoles.Manager);

        await AssertErrorAsync(
            await CreateLineAsync(managerClient, childId, "LN-CHILD-WRITE", "Deny child"),
            HttpStatusCode.Forbidden, "FORBIDDEN", "REGION_OUTSIDE_MANAGER_SCOPE");
        await AssertErrorAsync(
            await CreateLineAsync(managerClient, otherId, "LN-OTHER-WRITE", "Deny other"),
            HttpStatusCode.Forbidden, "FORBIDDEN", "REGION_OUTSIDE_MANAGER_SCOPE");
        await AssertErrorAsync(
            await PutJsonAsync(managerClient, $"/api/v1/lines/{lineC}/towers/reorder", new { orderedTowerIds = new[] { towerC1 } }),
            HttpStatusCode.Forbidden, "FORBIDDEN", "REGION_OUTSIDE_MANAGER_SCOPE");
        await AssertErrorAsync(
            await CreateTowerAsync(managerClient, childId, lineC, "TC-NO", 3, 10.784, 106.710),
            HttpStatusCode.Forbidden, "FORBIDDEN", "REGION_OUTSIDE_MANAGER_SCOPE");
        await AssertErrorAsync(
            await managerClient.DeleteAsync($"/api/v1/towers/{towerC1}"),
            HttpStatusCode.Forbidden, "FORBIDDEN", "REGION_OUTSIDE_MANAGER_SCOPE");

        // Q3: Đọc theo ID ngoài scope (kể cả vùng con C) trả 404 NOT_FOUND.
        await AssertErrorAsync(await managerClient.GetAsync($"/api/v1/lines/{lineC}"), HttpStatusCode.NotFound, "NOT_FOUND");
        await AssertErrorAsync(await managerClient.GetAsync($"/api/v1/spans/{spanCId}"), HttpStatusCode.NotFound, "NOT_FOUND");
        await AssertErrorAsync(await managerClient.GetAsync($"/api/v1/towers/{towerC1}"), HttpStatusCode.NotFound, "NOT_FOUND");
        await AssertErrorAsync(await managerClient.GetAsync($"/api/v1/towers/{towerC1}/history"), HttpStatusCode.NotFound, "NOT_FOUND");

        var inspectorP = await _world.SeedUserAsync([UserRoles.Inspector], parentId);
        var inspectorClient = _world.Client(inspectorP, UserRoles.Inspector);
        await AssertErrorAsync(await inspectorClient.GetAsync($"/api/v1/lines/{lineC}"), HttpStatusCode.NotFound, "NOT_FOUND");
        await AssertErrorAsync(await inspectorClient.GetAsync($"/api/v1/spans/{spanCId}"), HttpStatusCode.NotFound, "NOT_FOUND");

        await AssertErrorAsync(
            await PutJsonAsync(managerClient, $"/api/v1/lines/{lineP}/towers/reorder", new { orderedTowerIds = new[] { towerP1, towerP1 } }),
            HttpStatusCode.BadRequest, "INVALID_TOWER_REORDER_LIST");
        await AssertErrorAsync(
            await PutJsonAsync(managerClient, $"/api/v1/lines/{lineP}/towers/reorder", new { orderedTowerIds = new[] { towerP1 } }),
            HttpStatusCode.BadRequest, "INVALID_TOWER_REORDER_LIST");

        await AssertErrorAsync(await managerClient.GetAsync("/api/v1/lines?page=0"), HttpStatusCode.BadRequest, "VALIDATION_ERROR");
        await AssertErrorAsync(await managerClient.GetAsync("/api/v1/spans?pageSize=101"), HttpStatusCode.BadRequest, "VALIDATION_ERROR");
    }

    // ---------------------------------------------------------------- HC-01, HC-02, HC-04

    [Fact]
    [Trait("Req", "HC-01")]
    public async Task HC01_LocalOnlyGis_GeometryUsesSrid4326_And_NoExternalMapClients()
    {
        var regionA = await SeedRegionOnlyAsync("HC1");
        var admin = await _world.SeedUserAsync([UserRoles.SystemAdmin]);
        var client = _world.Client(admin, UserRoles.SystemAdmin);

        var lineId = await CreateLineOrThrowAsync(client, regionA, "LN-HC1");
        var t1 = await CreateTowerOrThrowAsync(client, regionA, lineId, "T1", 1, 10.770, 106.700);
        var t2 = await CreateTowerOrThrowAsync(client, regionA, lineId, "T2", 2, 10.775, 106.705);

        await _world.WithDbAsync(async db =>
        {
            var towers = await db.Towers.Where(t => t.Id == t1 || t.Id == t2).ToListAsync();
            towers.Should().HaveCount(2);
            towers.Should().OnlyContain(t => t.Geom != null && t.Geom.SRID == 4326);
        });

        var opsDir = FindOperationsServiceRoot();
        var forbiddenHosts = new[] { "maps.googleapis.com", "tile.openstreetmap.org", "api.mapbox.com", "arcgis.com", "cartocdn.com" };
        var prodFiles = Directory.EnumerateFiles(opsDir, "*.cs", SearchOption.AllDirectories)
            .Where(file =>
            {
                var rel = Path.GetRelativePath(opsDir, file);
                var segments = rel.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                return !segments.Any(s =>
                    s.Contains("Tests", StringComparison.OrdinalIgnoreCase)
                    || s.Equals("bin", StringComparison.OrdinalIgnoreCase)
                    || s.Equals("obj", StringComparison.OrdinalIgnoreCase));
            });
        foreach (var file in prodFiles)
        {
            var text = await File.ReadAllTextAsync(file);
            foreach (var host in forbiddenHosts)
            {
                text.Should().NotContain(host, $"C-01 Local-Only GIS cấm gọi {host} từ {file}");
            }
        }
    }

    [Fact]
    [Trait("Req", "HC-02")]
    public async Task HC02_MultiRoleUnion_And_SystemAdminSuperuserWithoutScopes()
    {
        var regionA = await SeedRegionOnlyAsync("HC2A");
        var regionB = await SeedRegionOnlyAsync("HC2B");

        var multiRoleUser = await _world.SeedUserAsync([UserRoles.Inspector, UserRoles.Manager], regionA);
        var multiClient = _world.Client(multiRoleUser, UserRoles.Inspector, UserRoles.Manager);

        var createOwn = await CreateLineAsync(multiClient, regionA, "LN-MULTI-A", "Hợp quyền ghi vùng A");
        createOwn.StatusCode.Should().Be(HttpStatusCode.Created, await createOwn.Content.ReadAsStringAsync());

        var writeOther = await CreateLineAsync(multiClient, regionB, "LN-MULTI-B", "Cấm ghi vùng B");
        await AssertErrorAsync(writeOther, HttpStatusCode.Forbidden, "FORBIDDEN", "REGION_OUTSIDE_MANAGER_SCOPE");

        var admin = await _world.SeedUserAsync([UserRoles.SystemAdmin]);
        var adminClient = _world.Client(admin, UserRoles.SystemAdmin);
        (await CreateLineAsync(adminClient, regionB, "LN-ADMIN-B", "Superuser không cần scope")).StatusCode
            .Should().Be(HttpStatusCode.Created);
    }

    [Fact]
    [Trait("Req", "HC-04")]
    public async Task HC04_ApiResponseEnvelope_CamelCase_NoNA_UtcZ_And_Pagination()
    {
        var regionA = await SeedRegionOnlyAsync("HC4");
        var admin = await _world.SeedUserAsync([UserRoles.SystemAdmin]);
        var client = _world.Client(admin, UserRoles.SystemAdmin);

        var lineId = await CreateLineOrThrowAsync(client, regionA, "LN-HC4");
        await CreateTowerOrThrowAsync(client, regionA, lineId, "T1", 1, 10.770, 106.700);
        await CreateTowerOrThrowAsync(client, regionA, lineId, "T2", 2, 10.772, 106.702);

        foreach (var path in new[]
        {
            "/api/v1/lines?page=1&pageSize=10",
            $"/api/v1/lines/{lineId}",
            "/api/v1/spans?page=1&pageSize=10",
            "/api/v1/towers?page=1&pageSize=10",
            "/api/v1/gis/infrastructure"
        })
        {
            var resp = await client.GetAsync(path);
            resp.StatusCode.Should().Be(HttpStatusCode.OK, $"{path} phải trả 200 OK");
            var raw = await resp.Content.ReadAsStringAsync();
            raw.Should().NotContain("\"N/A\"", $"{path} không được chứa \"N/A\"");

            using var doc = JsonDocument.Parse(raw);
            var root = doc.RootElement;
            root.TryGetProperty("success", out _).Should().BeTrue();
            root.TryGetProperty("message", out _).Should().BeTrue();
            root.TryGetProperty("data", out var data).Should().BeTrue();

            if (data.TryGetProperty("pagination", out var pageObj))
            {
                pageObj.TryGetProperty("page", out _).Should().BeTrue();
                pageObj.TryGetProperty("pageSize", out _).Should().BeTrue();
                pageObj.TryGetProperty("pageIndex", out _).Should().BeFalse("C-05 dùng 1-based page/pageSize");
            }
        }
    }

    // ---------------------------------------------------------------- Helpers

    private Task<Guid> SeedRegionOnlyAsync(string suffix, Guid? parentId = null) =>
        _world.WithDbAsync(async db =>
        {
            var tag = Guid.NewGuid().ToString("N")[..8];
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

    private Task SeedMissionTargetingAsync(Guid regionId, Guid managerId, MissionStatus status, params Guid[] towerIds) =>
        _world.WithDbAsync(async db =>
        {
            var mission = new Mission
            {
                Id = Guid.NewGuid(),
                MissionCode = $"MS-{Guid.NewGuid():N}"[..16],
                Title = "Mission guard test",
                ManagerId = managerId,
                RegionId = regionId,
                Status = status
            };
            for (var i = 0; i < towerIds.Length; i++)
            {
                mission.MissionTargets.Add(new MissionTarget
                {
                    Id = Guid.NewGuid(),
                    MissionId = mission.Id,
                    TowerId = towerIds[i],
                    Sequence = i + 1
                });
            }
            db.Missions.Add(mission);
            await db.SaveChangesAsync();
        });

    private static Task<HttpResponseMessage> CreateLineAsync(
        HttpClient client, Guid regionId, string lineCode, string name = "Line 110kV", int voltageKv = 110) =>
        Be101World.PostJsonAsync(client, "/api/v1/lines", new
        {
            regionId,
            lineCode,
            name,
            voltageKv,
            description = "BE-REQ-201 test line"
        });

    private static async Task<Guid> CreateLineOrThrowAsync(HttpClient client, Guid regionId, string lineCode)
    {
        var resp = await CreateLineAsync(client, regionId, lineCode);
        resp.StatusCode.Should().Be(HttpStatusCode.Created, await resp.Content.ReadAsStringAsync());
        return (await Be101World.ReadJsonAsync(resp)).GetProperty("data").GetProperty("id").GetGuid();
    }

    private static Task<HttpResponseMessage> CreateTowerAsync(
        HttpClient client,
        Guid regionId,
        Guid lineId,
        string towerCode,
        int sequenceOrder,
        double latitude,
        double longitude,
        string towerType = "Suspension",
        bool isActive = true) =>
        Be101World.PostJsonAsync(client, "/api/v1/towers", new
        {
            regionId,
            transmissionLineId = lineId,
            towerCode,
            towerType,
            sequenceOrder,
            latitude,
            longitude,
            isActive,
            address = $"Addr {towerCode}"
        });

    private static async Task<Guid> CreateTowerOrThrowAsync(
        HttpClient client,
        Guid regionId,
        Guid lineId,
        string towerCode,
        int sequenceOrder,
        double latitude,
        double longitude)
    {
        var resp = await CreateTowerAsync(client, regionId, lineId, towerCode, sequenceOrder, latitude, longitude);
        resp.StatusCode.Should().Be(HttpStatusCode.Created, await resp.Content.ReadAsStringAsync());
        return (await Be101World.ReadJsonAsync(resp)).GetProperty("data").GetProperty("id").GetGuid();
    }

    private static Task<HttpResponseMessage> PutJsonAsync(HttpClient client, string url, object body) =>
        client.PutAsJsonAsync(url, body, Be101World.Json);

    private static async Task<HttpResponseMessage> UploadCsvAsync(HttpClient client, string url, string csv)
    {
        using var form = new MultipartFormDataContent();
        var content = new ByteArrayContent(Encoding.UTF8.GetBytes(csv));
        content.Headers.ContentType = MediaTypeHeaderValue.Parse("text/csv");
        form.Add(content, "file", "towers.csv");
        return await client.PostAsync(url, form);
    }

    private static async Task AssertErrorAsync(
        HttpResponseMessage response,
        HttpStatusCode expectedStatus,
        string expectedErrorCode,
        string? expectedMessage = null)
    {
        var raw = await response.Content.ReadAsStringAsync();
        response.StatusCode.Should().Be(expectedStatus, raw);
        using var doc = JsonDocument.Parse(raw);
        var root = doc.RootElement;
        root.GetProperty("success").GetBoolean().Should().BeFalse(raw);
        root.GetProperty("errorCode").GetString().Should().Be(expectedErrorCode, raw);
        if (expectedMessage is not null)
        {
            root.GetProperty("message").GetString().Should().Be(expectedMessage, raw);
        }
    }

    private static string FindOperationsServiceRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "UavPms.sln")))
            {
                return Path.Combine(dir.FullName, "Services", "OperationsService");
            }
            dir = dir.Parent;
        }
        throw new DirectoryNotFoundException("Không tìm thấy thư mục gốc UavPms.sln.");
    }
}
