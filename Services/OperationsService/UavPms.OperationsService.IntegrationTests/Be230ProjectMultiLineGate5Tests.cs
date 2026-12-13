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
/// BE-REQ-230 Gate 5: dự án gồm 1..n tuyến của 1 vùng; MF01/nhiệm vụ chọn cột liền nhau trên đúng 1 tuyến của dự án.
/// HTTP + JWT thật qua WebApplicationFactory (DB theo Be101World).
/// </summary>
[Trait("Spec", "BE-REQ-230")]
public sealed class Be230ProjectMultiLineGate5Tests : IDisposable
{
    private const string ProjectsUrl = "/api/v1/projects";
    private const string Mf01Url = "/api/v1/pre-mission-assessments";

    private readonly Be101World _world = new();

    public void Dispose() => _world.Dispose();

    [Fact]
    [Trait("Req", "FR-001")]
    public async Task FR001_CreateProject_TakesActiveLinesOfProjectRegion()
    {
        var w = await SeedWorldAsync("230F1");
        var lineX = await CreateLineAsync(w.Admin, w.OtherRegionId, "LN-230-X");
        var lineOff = await CreateLineAsync(w.Manager, w.RegionId, "LN-230-OFF");
        await _world.WithDbAsync(async db =>
        {
            (await db.TransmissionLines.SingleAsync(l => l.Id == lineOff)).IsActive = false;
            await db.SaveChangesAsync();
        });

        var created = await CreateProjectAsync(w.Manager, w.RegionId, "PRJ-230-01", [w.LineB, w.LineA, w.LineA]);
        created.StatusCode.Should().Be(HttpStatusCode.Created, await created.Content.ReadAsStringAsync());
        var data = (await Be101World.ReadJsonAsync(created)).GetProperty("data");
        data.GetProperty("transmissionLines").EnumerateArray().Select(l => l.GetProperty("lineCode").GetString())
            .Should().Equal("LN-230F1-A", "LN-230F1-B");
        data.GetProperty("towerCount").GetInt32().Should().Be(4);
        data.TryGetProperty("transmissionLineId", out _).Should().BeFalse();

        await AssertErrorAsync(await CreateProjectAsync(w.Manager, w.RegionId, "PRJ-230-02", [w.LineA, lineX]),
            HttpStatusCode.BadRequest, "PROJECT_LINE_REGION_MISMATCH");
        await AssertErrorAsync(await CreateProjectAsync(w.Manager, w.RegionId, "PRJ-230-03", []),
            HttpStatusCode.BadRequest, "VALIDATION_ERROR");
        await AssertErrorAsync(await CreateProjectAsync(w.Manager, w.RegionId, "PRJ-230-04", null),
            HttpStatusCode.BadRequest, "VALIDATION_ERROR");
        await AssertErrorAsync(await CreateProjectAsync(w.Manager, w.RegionId, "PRJ-230-05", [Guid.NewGuid()]),
            HttpStatusCode.NotFound, "NOT_FOUND");
        await AssertErrorAsync(await CreateProjectAsync(w.Manager, w.RegionId, "PRJ-230-06", [lineOff]),
            HttpStatusCode.BadRequest, "PROJECT_LINE_INACTIVE");
    }

    [Fact]
    [Trait("Req", "FR-002")]
    public async Task FR002_UpdateLines_DraftReplaces_ActiveOnlyAdds()
    {
        var w = await SeedWorldAsync("230F2");
        var projectId = await ReadIdAsync(await CreateProjectAsync(w.Manager, w.RegionId, "PRJ-230-F2", [w.LineA, w.LineB]));

        (await UpdateProjectAsync(w, projectId, "PRJ-230-F2", [w.LineB])).StatusCode.Should().Be(HttpStatusCode.OK);
        (await LineIdsAsync(w.Manager, projectId)).Should().Equal(w.LineB);

        (await w.Manager.PostAsync($"{ProjectsUrl}/{projectId}/activate", null)).StatusCode.Should().Be(HttpStatusCode.OK);
        var addLine = await UpdateProjectAsync(w, projectId, "PRJ-230-F2", [w.LineA, w.LineB]);
        addLine.StatusCode.Should().Be(HttpStatusCode.OK, await addLine.Content.ReadAsStringAsync());
        (await LineIdsAsync(w.Manager, projectId)).Should().BeEquivalentTo([w.LineA, w.LineB]);

        await AssertErrorAsync(await UpdateProjectAsync(w, projectId, "PRJ-230-F2", [w.LineA]),
            HttpStatusCode.Conflict, "PROJECT_LINE_LOCKED");
        (await UpdateProjectAsync(w, projectId, "PRJ-230-F2", null)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await LineIdsAsync(w.Manager, projectId)).Should().BeEquivalentTo([w.LineA, w.LineB]);

        // Dự án cũ chưa có tuyến (Active) được thêm tuyến.
        var legacyId = await SeedProjectWithoutLinesAsync(w, "PRJ-230-LEG", InspectionProjectStatus.Active);
        (await UpdateProjectAsync(w, legacyId, "PRJ-230-LEG", [w.LineA])).StatusCode.Should().Be(HttpStatusCode.OK);
        (await LineIdsAsync(w.Manager, legacyId)).Should().Equal(w.LineA);
    }

    [Fact]
    [Trait("Req", "FR-003")]
    public async Task FR003_Activate_NeedsActiveTowerOnAnyProjectLine()
    {
        var w = await SeedWorldAsync("230F3");
        var emptyLine = await CreateLineAsync(w.Manager, w.RegionId, "LN-230F3-EMPTY");
        var projectId = await ReadIdAsync(await CreateProjectAsync(w.Manager, w.RegionId, "PRJ-230-F3", [emptyLine]));
        await AssertErrorAsync(await w.Manager.PostAsync($"{ProjectsUrl}/{projectId}/activate", null),
            HttpStatusCode.BadRequest, "PROJECT_SCOPE_REQUIRED");

        (await UpdateProjectAsync(w, projectId, "PRJ-230-F3", [emptyLine, w.LineB])).StatusCode.Should().Be(HttpStatusCode.OK);
        (await w.Manager.PostAsync($"{ProjectsUrl}/{projectId}/activate", null)).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    [Trait("Req", "FR-004")]
    public async Task FR004_FR005_TowersMustBeContiguousOnOneProjectLine()
    {
        var w = await SeedWorldAsync("230F4");
        var lineD = await CreateLineAsync(w.Manager, w.RegionId, "LN-230F4-D");
        var d1 = await CreateTowerAsync(w.Manager, w.RegionId, lineD, "D1", 1);
        var projectId = await CreateAndActivateProjectAsync(w, "PRJ-230-F4", [w.LineA, w.LineB]);
        var (a1, a2, a3) = (w.ATowers[0], w.ATowers[1], w.ATowers[2]);

        var start = DateTime.UtcNow.AddDays(1);
        var ok = await Be101World.PostJsonAsync(w.Manager, Mf01Url, Mf01Payload(w.RegionId, projectId, [a3, a1, a2], start));
        ok.StatusCode.Should().Be(HttpStatusCode.OK, await ok.Content.ReadAsStringAsync());
        var okJson = await Be101World.ReadJsonAsync(ok);
        okJson.GetProperty("towers").EnumerateArray()
            .OrderBy(t => t.GetProperty("sequence").GetInt32())
            .Select(t => t.GetProperty("towerId").GetGuid())
            .Should().Equal(a1, a2, a3);

        await AssertErrorAsync(await Be101World.PostJsonAsync(w.Manager, Mf01Url, Mf01Payload(w.RegionId, projectId, [a3, w.BTower], start)),
            HttpStatusCode.BadRequest, "TOWERS_NOT_CONTIGUOUS");
        await AssertErrorAsync(await Be101World.PostJsonAsync(w.Manager, Mf01Url, Mf01Payload(w.RegionId, projectId, [a1, a3], start)),
            HttpStatusCode.BadRequest, "TOWERS_NOT_CONTIGUOUS");
        await AssertErrorAsync(await Be101World.PostJsonAsync(w.Manager, Mf01Url, Mf01Payload(w.RegionId, projectId, [d1], start)),
            HttpStatusCode.BadRequest, "TOWER_OUTSIDE_PROJECT_LINE");

        var noLines = await SeedProjectWithoutLinesAsync(w, "PRJ-230-F4-LEG", InspectionProjectStatus.Active);
        await AssertErrorAsync(await Be101World.PostJsonAsync(w.Manager, Mf01Url, Mf01Payload(w.RegionId, noLines, [a1], start)),
            HttpStatusCode.Conflict, "PROJECT_LINE_REQUIRED");

        // FR-005: nhiệm vụ Draft dùng cùng luật khi đổi cột.
        var missionId = await CreateDraftMissionAsync(w, okJson.GetProperty("id").GetGuid());
        var shrink = await PutJsonAsync(w.Manager, $"/api/v1/missions/{missionId}/towers", new { boundaryWkt = "", towerIds = new[] { a1, a2 } });
        shrink.StatusCode.Should().Be(HttpStatusCode.OK, await shrink.Content.ReadAsStringAsync());
        await AssertErrorAsync(await PutJsonAsync(w.Manager, $"/api/v1/missions/{missionId}/towers", new { boundaryWkt = "", towerIds = new[] { a1, a3 } }),
            HttpStatusCode.BadRequest, "TOWERS_NOT_CONTIGUOUS");
    }

    [Fact]
    [Trait("Req", "FR-006")]
    public async Task FR006_ProjectDetail_ListsTowersOfAllLines_InLineThenSequenceOrder()
    {
        var w = await SeedWorldAsync("230F6");
        var projectId = await ReadIdAsync(await CreateProjectAsync(w.Manager, w.RegionId, "PRJ-230-F6", [w.LineB, w.LineA]));

        var detail = await GetProjectAsync(w.Manager, projectId);
        detail.GetProperty("towers").EnumerateArray().Select(t => t.GetProperty("towerId").GetGuid())
            .Should().Equal(w.ATowers[0], w.ATowers[1], w.ATowers[2], w.BTower);
        detail.GetProperty("towerCount").GetInt32().Should().Be(4);

        var list = await w.Manager.GetAsync($"{ProjectsUrl}?regionId={w.RegionId}");
        list.StatusCode.Should().Be(HttpStatusCode.OK);
        var item = (await Be101World.ReadJsonAsync(list)).GetProperty("data").GetProperty("items")
            .EnumerateArray().Single(p => p.GetProperty("id").GetGuid() == projectId);
        item.GetProperty("transmissionLines").GetArrayLength().Should().Be(2);
    }

    [Fact]
    [Trait("Req", "HC-01")]
    public async Task HC01_CreateProject_401WithoutToken_403ForInspector()
    {
        var w = await SeedWorldAsync("230H1");
        var inspector = _world.Client(w.InspectorId, UserRoles.Inspector);
        var anonymous = _world.Factory.CreateClient();

        (await CreateProjectAsync(anonymous, w.RegionId, "PRJ-230-H1", [w.LineA])).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await CreateProjectAsync(inspector, w.RegionId, "PRJ-230-H2", [w.LineA])).StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    // ---------------------------------------------------------------- Helpers

    private sealed record World(
        Guid RegionId, Guid OtherRegionId, Guid ManagerId, HttpClient Manager, HttpClient Admin,
        Guid LineA, List<Guid> ATowers, Guid LineB, Guid BTower,
        Guid InspectorId, Guid AnalystId, Guid TechnicianId, Guid DroneId);

    /// <summary>Vùng W có tuyến A (A1..A3) và B (B1); vùng W2 để thử lệch vùng.</summary>
    private async Task<World> SeedWorldAsync(string suffix)
    {
        var regionW = await SeedRegionAsync(suffix);
        var regionW2 = await SeedRegionAsync($"{suffix}X");
        var manager = await _world.SeedUserAsync([UserRoles.Manager], regionW);
        var admin = await _world.SeedUserAsync([UserRoles.SystemAdmin]);
        var inspector = await _world.SeedUserAsync([UserRoles.Inspector], regionW);
        var analyst = await _world.SeedUserAsync([UserRoles.Analyst], regionW);
        var technician = await _world.SeedUserAsync([UserRoles.Technician], regionW);
        var drone = await _world.SeedDroneAsync(regionW, TechnicalHealth.Healthy);
        var client = _world.Client(manager, UserRoles.Manager);

        var lineA = await CreateLineAsync(client, regionW, $"LN-{suffix}-A");
        var aTowers = new List<Guid>();
        for (var i = 1; i <= 3; i++)
            aTowers.Add(await CreateTowerAsync(client, regionW, lineA, $"A{i}", i));
        var lineB = await CreateLineAsync(client, regionW, $"LN-{suffix}-B");
        var b1 = await CreateTowerAsync(client, regionW, lineB, "B1", 1);

        return new World(regionW, regionW2, manager, client, _world.Client(admin, UserRoles.SystemAdmin),
            lineA, aTowers, lineB, b1, inspector, analyst, technician, drone);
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

    private Task<Guid> SeedProjectWithoutLinesAsync(World w, string code, InspectionProjectStatus status) =>
        _world.WithDbAsync(async db =>
        {
            var project = new InspectionProject
            {
                ProjectCode = code,
                Name = $"Legacy {code}",
                RegionId = w.RegionId,
                ManagerId = w.ManagerId,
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
            towerCode = $"{towerCode}-{lineId.ToString("N")[..6]}",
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
        HttpClient client, Guid regionId, string projectCode, Guid[]? transmissionLineIds) =>
        Be101World.PostJsonAsync(client, ProjectsUrl, new
        {
            projectCode,
            name = $"Project {projectCode}",
            description = "BE-REQ-230 Gate 5",
            regionId,
            startDate = DateTime.UtcNow.AddHours(-1),
            endDate = DateTime.UtcNow.AddDays(10),
            transmissionLineIds
        });

    private static Task<HttpResponseMessage> UpdateProjectAsync(World w, Guid projectId, string projectCode, Guid[]? transmissionLineIds) =>
        PutJsonAsync(w.Manager, $"{ProjectsUrl}/{projectId}", new
        {
            projectCode,
            name = $"Project {projectCode}",
            regionId = w.RegionId,
            startDate = DateTime.UtcNow.AddHours(-1),
            endDate = DateTime.UtcNow.AddDays(10),
            transmissionLineIds
        });

    private static async Task<Guid> CreateAndActivateProjectAsync(World w, string projectCode, Guid[] lineIds)
    {
        var created = await CreateProjectAsync(w.Manager, w.RegionId, projectCode, lineIds);
        created.StatusCode.Should().Be(HttpStatusCode.Created, await created.Content.ReadAsStringAsync());
        var id = await ReadIdAsync(created);
        var activate = await w.Manager.PostAsync($"{ProjectsUrl}/{id}/activate", null);
        activate.StatusCode.Should().Be(HttpStatusCode.OK, await activate.Content.ReadAsStringAsync());
        return id;
    }

    private static async Task<JsonElement> GetProjectAsync(HttpClient client, Guid projectId)
    {
        var resp = await client.GetAsync($"{ProjectsUrl}/{projectId}");
        resp.StatusCode.Should().Be(HttpStatusCode.OK, await resp.Content.ReadAsStringAsync());
        return (await Be101World.ReadJsonAsync(resp)).GetProperty("data");
    }

    private static async Task<List<Guid>> LineIdsAsync(HttpClient client, Guid projectId) =>
        (await GetProjectAsync(client, projectId)).GetProperty("transmissionLines").EnumerateArray()
            .Select(l => l.GetProperty("id").GetGuid()).ToList();

    private static object Mf01Payload(Guid regionId, Guid projectId, IReadOnlyCollection<Guid> towerIds, DateTime plannedStart) => new
    {
        regionId,
        projectId,
        plannedStart,
        plannedEnd = plannedStart.AddHours(3),
        towerIds,
        inspectorCount = 1,
        analystCount = 1,
        technicianCount = 1,
        maxDronesLimit = 1
    };

    private static async Task<Guid> CreateDraftMissionAsync(World w, Guid assessmentId)
    {
        var resp = await Be101World.PostJsonAsync(w.Manager, $"{Mf01Url}/{assessmentId}/create-mission", new
        {
            assessmentId,
            title = "BE-REQ-230 mission",
            description = "Gate 5 mission",
            personnel = new[]
            {
                new { userId = w.InspectorId, role = "INSPECTOR", isRequired = true },
                new { userId = w.AnalystId, role = "ANALYST", isRequired = true },
                new { userId = w.TechnicianId, role = "TECHNICIAN", isRequired = true }
            },
            droneIds = new[] { w.DroneId },
            saveAsDraft = true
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
