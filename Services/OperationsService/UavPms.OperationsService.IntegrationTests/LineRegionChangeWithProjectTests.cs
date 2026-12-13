using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using UavPms.OperationsService.Domain.Entities;
using UavPms.OperationsService.Domain.Enums;
using UavPms.Shared.Contracts.Constants;

namespace UavPms.OperationsService.IntegrationTests;

/// <summary>
/// Đổi vùng của tuyến đang được dự án dùng phải trả 409 LINE_HAS_PROJECTS (trước đây FK tổ hợp tuyến–vùng ném 500).
/// Tuyến chưa có dự án/cột vẫn đổi vùng bình thường.
/// </summary>
public sealed class LineRegionChangeWithProjectTests : IDisposable
{
    private readonly Be101World _world = new();

    public void Dispose() => _world.Dispose();

    [Fact]
    public async Task ChangeLineRegion_WhenLineHasProject_Returns409_OtherwiseOk()
    {
        var regionA = await SeedRegionAsync("LRA");
        var regionB = await SeedRegionAsync("LRB");
        var admin = _world.Client(await _world.SeedUserAsync([UserRoles.SystemAdmin]), UserRoles.SystemAdmin);

        var usedLine = await SeedLineAsync(regionA, "LN-LR-USED");
        var freeLine = await SeedLineAsync(regionA, "LN-LR-FREE");
        await _world.WithDbAsync(async db =>
        {
            var managerId = Guid.NewGuid();
            db.InspectionProjects.Add(new InspectionProject
            {
                ProjectCode = "PRJ-LR-1",
                Name = "Project LR",
                RegionId = regionA,
                ManagerId = managerId,
                Lines = { new InspectionProjectLine { TransmissionLineId = usedLine } },
                Status = InspectionProjectStatus.Draft,
                StartDate = DateTime.UtcNow.AddDays(1),
                EndDate = DateTime.UtcNow.AddDays(5)
            });
            await db.SaveChangesAsync();
            return 0;
        });

        var blocked = await PutLineAsync(admin, usedLine, regionB, "LN-LR-USED");
        var raw = await blocked.Content.ReadAsStringAsync();
        blocked.StatusCode.Should().Be(HttpStatusCode.Conflict, raw);
        using (var doc = JsonDocument.Parse(raw))
            doc.RootElement.GetProperty("errorCode").GetString().Should().Be(ConflictErrorCodes.LineHasProjects);

        var allowed = await PutLineAsync(admin, freeLine, regionB, "LN-LR-FREE");
        allowed.StatusCode.Should().Be(HttpStatusCode.OK, await allowed.Content.ReadAsStringAsync());
    }

    private static Task<HttpResponseMessage> PutLineAsync(HttpClient client, Guid lineId, Guid regionId, string lineCode) =>
        client.PutAsJsonAsync($"/api/v1/lines/{lineId}", new
        {
            regionId,
            lineCode,
            name = $"Line {lineCode}",
            voltageKv = TransmissionLine.SupportedVoltageKv,
            isActive = true
        }, Be101World.Json);

    private Task<Guid> SeedLineAsync(Guid regionId, string lineCode) =>
        _world.WithDbAsync(async db =>
        {
            var line = new TransmissionLine { RegionId = regionId, LineCode = lineCode, Name = $"Line {lineCode}" };
            db.TransmissionLines.Add(line);
            await db.SaveChangesAsync();
            return line.Id;
        });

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
}
