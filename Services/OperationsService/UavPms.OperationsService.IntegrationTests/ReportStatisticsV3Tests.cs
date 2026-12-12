using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using UavPms.OperationsService.Domain.Entities;
using UavPms.OperationsService.Domain.Enums;
using UavPms.Shared.Contracts.Constants;

namespace UavPms.OperationsService.IntegrationTests;

public sealed class ReportStatisticsV3Tests
{
    [Fact]
    public async Task Statistics_KeepsLegacyKeysAndCountsV3OnlyWithinDirectManagerScope()
    {
        using var world = new Be101World();
        var inside = await world.SeedRegionAsync();
        var outside = await world.SeedRegionAsync();
        var managerId = await world.SeedUserAsync([UserRoles.Manager], inside.RegionId);
        await world.WithDbAsync(async db =>
        {
            db.Reports.AddRange(
                MakeReport(ReportType.MissionAudit, inside.RegionId),
                MakeReport(ReportType.ClosedTicket, inside.RegionId),
                MakeReport(ReportType.Defect, inside.RegionId),
                MakeReport(ReportType.MissionAudit, outside.RegionId),
                MakeReport(ReportType.ClosedTicket, outside.RegionId),
                MakeReport(ReportType.ClosedTicket, null),
                MakeReport(ReportType.MissionAudit, inside.RegionId, deleted: true));
            await db.SaveChangesAsync();
        });

        using var client = world.Client(managerId, UserRoles.Manager);
        using var response = await client.GetAsync("/api/v1/reports/statistics");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var data = (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data");
        var byType = data.GetProperty("byType");
        Assert.Equal(1, byType.GetProperty("missionaudit").GetInt32());
        Assert.Equal(1, byType.GetProperty("closedticket").GetInt32());
        Assert.Equal(1, byType.GetProperty("defect").GetInt32());
        foreach (var key in new[] { "periodic", "thermal", "corridor" })
            Assert.Equal(0, byType.GetProperty(key).GetInt32());
    }

    private static Report MakeReport(ReportType type, Guid? regionId, bool deleted = false) => new()
    {
        Code = $"BC-{Guid.NewGuid():N}"[..15],
        Title = "Báo cáo kiểm thử",
        Type = type,
        Status = ReportStatus.Approved,
        RegionId = regionId,
        IsDeleted = deleted
    };
}

