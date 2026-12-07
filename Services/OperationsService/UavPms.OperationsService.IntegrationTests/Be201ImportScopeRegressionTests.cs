using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using UavPms.OperationsService.Domain.Entities;
using UavPms.OperationsService.Domain.Enums;
using UavPms.Shared.Contracts.Constants;

namespace UavPms.OperationsService.IntegrationTests;

/// <summary>
/// Regression tests cho BE-REQ-201 FIX 1 (B-01, NB-01):
/// - Runtime import qua API luôn qua luồng V3 (không rẽ nhánh legacy theo header "RegionCode", không tạo Tower.TransmissionLineId = null).
/// - Chèn cột vào giữa tuyến khi cột đầu tuyến đang thuộc mission mở không bị 409 giả.
/// </summary>
[Trait("Spec", "BE-REQ-201")]
public sealed class Be201ImportScopeRegressionTests : IDisposable
{
    private readonly Be101World _world = new();

    public void Dispose() => _world.Dispose();

    [Fact]
    [Trait("Req", "FR-003")]
    [Trait("Req", "FR-010")]
    [Trait("Req", "HC-02")]
    public async Task Manager_ImportLegacyRegionCodeHeaderCsv_WithOtherRegionRow_RejectsWithoutWritingToDb()
    {
        var regionA = await SeedRegionOnlyAsync("A");
        var regionB = await SeedRegionOnlyAsync("B");
        var regionBCode = await _world.WithDbAsync(async db =>
            (await db.Regions.SingleAsync(r => r.Id == regionB)).Code);

        var managerA = await _world.SeedUserAsync([UserRoles.Manager], regionA);
        var admin = await _world.SeedUserAsync([UserRoles.SystemAdmin]);
        var managerClient = _world.Client(managerA, UserRoles.Manager);
        var adminClient = _world.Client(admin, UserRoles.SystemAdmin);

        await CreateLineOrThrowAsync(adminClient, regionB, "LN-B-01");

        var csv = $"""
            RegionCode,TowerCode,Latitude,Longitude,TowerType,Address
            {regionBCode},T-LEAK-B1,10.7700,106.7000,Steel,Addr B1
            LN-B-01,T-LEAK-B2,10.7800,106.7100,Steel,Addr B2
            """;

        var response = await UploadCsvAsync(managerClient, "/api/v1/towers/import", csv);
        var raw = await response.Content.ReadAsStringAsync();

        response.StatusCode.Should().BeOneOf([HttpStatusCode.Forbidden, HttpStatusCode.BadRequest], raw);
        if (response.StatusCode == HttpStatusCode.Forbidden)
        {
            using var doc = JsonDocument.Parse(raw);
            doc.RootElement.GetProperty("success").GetBoolean().Should().BeFalse(raw);
            doc.RootElement.GetProperty("errorCode").GetString().Should().Be("FORBIDDEN", raw);
            doc.RootElement.GetProperty("message").GetString().Should().Be("REGION_OUTSIDE_MANAGER_SCOPE", raw);
        }

        await _world.WithDbAsync(async db =>
        {
            (await db.Towers.CountAsync(t => t.RegionId == regionB)).Should().Be(0);
            (await db.Towers.CountAsync()).Should().Be(0);
        });
    }

    [Fact]
    [Trait("Req", "FR-003")]
    [Trait("Req", "HC-02")]
    public async Task RuntimeApiImport_NeverCreatesTowerWithNullTransmissionLineId()
    {
        var regionA = await SeedRegionOnlyAsync("IMP-V3");
        var regionACode = await _world.WithDbAsync(async db =>
            (await db.Regions.SingleAsync(r => r.Id == regionA)).Code);

        var managerA = await _world.SeedUserAsync([UserRoles.Manager], regionA);
        var client = _world.Client(managerA, UserRoles.Manager);

        var lineId = await CreateLineOrThrowAsync(client, regionA, "LN-A-01");

        var legacyHeaderCsv = $"""
            RegionCode,TowerCode,Latitude,Longitude,TowerType,Address
            {regionACode},T-NULL-01,10.7700,106.7000,Steel,Addr Legacy
            """;

        var legacyResp = await UploadCsvAsync(client, "/api/v1/towers/import", legacyHeaderCsv);
        legacyResp.StatusCode.Should().Be(HttpStatusCode.OK, await legacyResp.Content.ReadAsStringAsync());
        var legacyData = (await Be101World.ReadJsonAsync(legacyResp)).GetProperty("data");
        legacyData.GetProperty("importedCount").GetInt32().Should().Be(0);
        legacyData.GetProperty("skippedCount").GetInt32().Should().Be(1);

        await _world.WithDbAsync(async db =>
        {
            (await db.Towers.CountAsync(t => t.TransmissionLineId == null)).Should().Be(0);
        });

        var v3Csv = """
            TransmissionLineCode,TowerCode,Latitude,Longitude,TowerType,Address,SequenceOrder
            LN-A-01,T-V3-01,10.7710,106.7010,Suspension,Diem 1,1
            LN-A-01,T-V3-02,10.7720,106.7020,Tension,Diem 2,2
            """;

        var v3Resp = await UploadCsvAsync(client, "/api/v1/towers/import", v3Csv);
        v3Resp.StatusCode.Should().Be(HttpStatusCode.OK, await v3Resp.Content.ReadAsStringAsync());
        var v3Data = (await Be101World.ReadJsonAsync(v3Resp)).GetProperty("data");
        v3Data.GetProperty("importedCount").GetInt32().Should().Be(2);
        v3Data.GetProperty("skippedCount").GetInt32().Should().Be(0);

        await _world.WithDbAsync(async db =>
        {
            (await db.Towers.CountAsync(t => t.TransmissionLineId == lineId)).Should().Be(2);
            (await db.Towers.CountAsync(t => t.TransmissionLineId == null)).Should().Be(0);
        });
    }

    [Fact]
    [Trait("Req", "FR-002")]
    [Trait("Req", "FR-005")]
    [Trait("Req", "FR-010")]
    public async Task InsertTowerInMiddleOfLine_WhenFirstTowerInOpenMission_SucceedsWithout409()
    {
        var regionA = await SeedRegionOnlyAsync("NB01");
        var managerA = await _world.SeedUserAsync([UserRoles.Manager], regionA);
        var client = _world.Client(managerA, UserRoles.Manager);

        var lineId = await CreateLineOrThrowAsync(client, regionA, "LN-NB01");
        var t1 = await CreateTowerOrThrowAsync(client, regionA, lineId, "T-01", 1, 10.7700, 106.7000);
        await CreateTowerOrThrowAsync(client, regionA, lineId, "T-02", 2, 10.7710, 106.7010);
        await CreateTowerOrThrowAsync(client, regionA, lineId, "T-03", 3, 10.7720, 106.7020);

        await SeedMissionTargetingAsync(regionA, managerA, MissionStatus.Confirmed, t1);

        var insertResp = await CreateTowerAsync(client, regionA, lineId, "T-MID", 3, 10.7715, 106.7015);
        insertResp.StatusCode.Should().Be(HttpStatusCode.Created, await insertResp.Content.ReadAsStringAsync());

        await _world.WithDbAsync(async db =>
        {
            var towers = await db.Towers
                .Where(t => t.TransmissionLineId == lineId && t.IsActive && !t.IsDeleted)
                .OrderBy(t => t.SequenceOrder)
                .ToListAsync();

            towers.Select(t => t.TowerCode).Should().Equal("T-01", "T-02", "T-MID", "T-03");
            towers.Select(t => t.SequenceOrder).Should().Equal(1, 2, 3, 4);

            var activeSpans = await db.Spans
                .Where(s => s.TransmissionLineId == lineId && s.IsActive && !s.IsDeleted)
                .OrderBy(s => s.SequenceOrder)
                .ToListAsync();

            activeSpans.Select(s => s.SpanCode)
                .Should().Equal("LN-NB01:T-01-T-02", "LN-NB01:T-02-T-MID", "LN-NB01:T-MID-T-03");

            var oldSpan = await db.Spans
                .SingleAsync(s => s.TransmissionLineId == lineId && s.SpanCode == "LN-NB01:T-02-T-03");
            oldSpan.IsActive.Should().BeFalse();
        });
    }

    private Task<Guid> SeedRegionOnlyAsync(string suffix) =>
        _world.WithDbAsync(async db =>
        {
            var tag = Guid.NewGuid().ToString("N")[..8];
            var parent = new Region
            {
                Id = Guid.NewGuid(),
                Code = $"P-{suffix}-{tag}"[..16],
                Name = $"Province {suffix}",
                Type = "Province"
            };
            var region = new Region
            {
                Id = Guid.NewGuid(),
                Code = $"R-{suffix}-{tag}"[..16],
                Name = $"Region {suffix}",
                Type = "Ward",
                ParentId = parent.Id
            };
            db.Regions.AddRange(parent, region);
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
            description = "BE-REQ-201 regression test line"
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

    private static async Task<HttpResponseMessage> UploadCsvAsync(HttpClient client, string url, string csv)
    {
        using var form = new MultipartFormDataContent();
        var content = new ByteArrayContent(Encoding.UTF8.GetBytes(csv));
        content.Headers.ContentType = MediaTypeHeaderValue.Parse("text/csv");
        form.Add(content, "file", "towers.csv");
        return await client.PostAsync(url, form);
    }
}
