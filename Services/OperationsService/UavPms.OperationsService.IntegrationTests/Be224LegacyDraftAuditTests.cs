using System.Net;
using System.Net.Http.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using UavPms.OperationsService.Domain.Entities;
using UavPms.OperationsService.Domain.Enums;
using UavPms.Shared.Contracts.Constants;

namespace UavPms.OperationsService.IntegrationTests;

public sealed class Be224LegacyDraftAuditTests
{
    [Fact]
    public async Task FR002_LegacyDraftCancellationProvenByEfAuditDoesNotRequireReason()
    {
        using var world = new Be101World();
        world.Factory.Services.GetRequiredService<IConfiguration>()["InspectionProjects:MissionProgressCutoverUtc"] =
            DateTimeOffset.UtcNow.AddHours(-1).ToString("O");
        var region = await world.SeedRegionAsync();
        var manager = await world.SeedUserAsync([UserRoles.Manager], region.RegionId);
        var projectId = await world.WithDbAsync(async db =>
        {
            var project = new InspectionProject
            {
                ProjectCode = "PRJ-224-AUDIT",
                Name = "Đợt có hủy nháp lịch sử",
                ManagerId = manager,
                RegionId = region.RegionId,
                Status = InspectionProjectStatus.Active,
                StartDate = DateTime.UtcNow.AddDays(-1),
                EndDate = DateTime.UtcNow.AddDays(1)
            };
            var draft = new Mission { MissionCode = "MS-224-OLD-DRAFT", Title = "Nháp", ManagerId = manager };
            project.Missions.Add(draft);
            project.Missions.Add(new Mission
            {
                MissionCode = "MS-224-OLD-COMPLETE", Title = "Đã xong", ManagerId = manager, Status = MissionStatus.Completed
            });
            db.Add(project);
            await db.SaveChangesAsync();
            draft.Status = MissionStatus.Cancelled;
            await db.SaveChangesAsync();
            return project.Id;
        });

        using var client = world.Client(manager, UserRoles.Manager);
        using var tooLong = await client.PostAsJsonAsync($"/api/v1/projects/{projectId}/complete",
            new { earlyCloseReason = new string('x', 501) });
        Assert.Equal(HttpStatusCode.BadRequest, tooLong.StatusCode);
        using var response = await client.PostAsJsonAsync($"/api/v1/projects/{projectId}/complete", new { });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }
}
