using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using UavPms.OperationsService.API.Controllers;
using UavPms.OperationsService.Domain.Entities;
using UavPms.OperationsService.Domain.Enums;
using UavPms.Shared.Contracts.Constants;

namespace UavPms.OperationsService.IntegrationTests;

[Collection(PostgresCollection.Name)]
public sealed class Be224ProjectMissionProgressGate5Tests(PostgresFixture pg)
{
    [Fact]
    public async Task FR001_ProgressCountsLinkedMissionsAndRetainsClosedHistory()
    {
        var world = await MissionWorld.CreateAsync(pg);
        var cutover = DateTimeOffset.UtcNow.AddHours(-1);
        var project = await SeedProjectAsync(world, null, MissionStatus.Completed, MissionStatus.Suspended,
            MissionStatus.Postponed, MissionStatus.Completed, MissionStatus.Draft, MissionStatus.Cancelled);
        var old = await SeedProjectAsync(world, cutover.AddDays(-1), MissionStatus.Completed);
        var empty = await SeedProjectAsync(world, null, MissionStatus.Draft);
        using var factory = CreateFactory(cutover);
        using var manager = Client(factory, world.ManagerId, UserRoles.Manager);
        var data = await ReadProjectAsync(manager, project);
        Assert.False(data.TryGetProperty("progressBasis", out _)); // BE-REQ-228 FR-003: chỉ còn tiến độ theo nhiệm vụ
        Assert.Equal(2, data.GetProperty("completedMissionCount").GetInt32());
        Assert.Equal(4, data.GetProperty("eligibleMissionCount").GetInt32());
        Assert.Equal(1, data.GetProperty("draftMissionCount").GetInt32());
        Assert.Equal(1, data.GetProperty("cancelledMissionCount").GetInt32());
        Assert.Equal(50, data.GetProperty("missionProgressPercent").GetDouble());
        // BE-REQ-228 FR-005: dự án đóng trước mốc cutover cũ cũng tính theo nhiệm vụ.
        Assert.Equal(100, (await ReadProjectAsync(manager, old)).GetProperty("missionProgressPercent").GetDouble());
        var emptyData = await ReadProjectAsync(manager, empty);
        Assert.Equal(0, emptyData.GetProperty("eligibleMissionCount").GetInt32());
        Assert.Equal(JsonValueKind.Null, emptyData.GetProperty("missionProgressPercent").ValueKind);
    }

    [Fact]
    public async Task FR002_DraftAndZeroCompletedBlockClosure()
    {
        var world = await MissionWorld.CreateAsync(pg);
        var draft = await SeedProjectAsync(world, null, MissionStatus.Completed, MissionStatus.Draft);
        var zero = await SeedProjectAsync(world, null, MissionStatus.Cancelled);
        using var factory = CreateFactory(DateTimeOffset.UtcNow.AddHours(-1));
        using var manager = Client(factory, world.ManagerId, UserRoles.Manager);

        foreach (var project in new[] { draft, zero })
        {
            using var result = await manager.PostAsJsonAsync($"/api/v1/projects/{project}/complete",
                new { earlyCloseReason = "Không thực hiện phần phạm vi đã hủy" });
            Assert.Equal(HttpStatusCode.Conflict, result.StatusCode);
            Assert.Equal("Active", (await ReadProjectAsync(manager, project)).GetProperty("status").GetString());
        }
    }

    [Fact]
    public async Task FR002_UnknownCancelledNeedsReasonButProvenDraftCancellationDoesNot()
    {
        var world = await MissionWorld.CreateAsync(pg);
        var legacy = await SeedProjectAsync(world, null, MissionStatus.Completed, MissionStatus.Completed, MissionStatus.Cancelled);
        var draft = await SeedProjectAsync(world, null, MissionStatus.Completed, MissionStatus.Draft);
        await using var db = pg.CreateContext();
        var mission = db.Missions.Single(m => m.ProjectId == draft && m.Status == MissionStatus.Draft);
        using var factory = CreateFactory(DateTimeOffset.UtcNow.AddHours(-1));
        using var manager = Client(factory, world.ManagerId, UserRoles.Manager);

        Assert.Equal(100, (await ReadProjectAsync(manager, legacy)).GetProperty("missionProgressPercent").GetDouble());
        using var missing = await manager.PostAsJsonAsync($"/api/v1/projects/{legacy}/complete", new { });
        Assert.Equal(HttpStatusCode.BadRequest, missing.StatusCode);
        Assert.Equal("EARLY_CLOSE_REASON_REQUIRED",
            (await missing.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("errorCode").GetString());
        using var withReason = await manager.PostAsJsonAsync($"/api/v1/projects/{legacy}/complete",
            new { earlyCloseReason = "Giảm phạm vi của đợt theo biên bản" });
        Assert.Equal(HttpStatusCode.OK, withReason.StatusCode);
        Assert.Equal("Completed", (await ReadProjectAsync(manager, legacy)).GetProperty("status").GetString());
        using var cancelled = await manager.PostAsJsonAsync($"/api/v1/missions/{mission.Id}/cancel", new { reason = "Hủy nháp" });
        Assert.Equal(HttpStatusCode.OK, cancelled.StatusCode);
        using var withoutReason = await manager.PostAsJsonAsync($"/api/v1/projects/{draft}/complete", new { });
        Assert.Equal(HttpStatusCode.OK, withoutReason.StatusCode);
    }

    private async Task<Guid> SeedProjectAsync(MissionWorld world, DateTimeOffset? closed, params MissionStatus[] statuses)
    {
        await using var db = pg.CreateContext();
        var project = new InspectionProject
        {
            ProjectCode = $"PRJ-{Guid.NewGuid():N}",
            Name = "Đợt kiểm tra",
            ManagerId = world.ManagerId,
            RegionId = world.RegionId,
            Status = closed.HasValue ? InspectionProjectStatus.Completed : InspectionProjectStatus.Active,
            StartDate = DateTime.UtcNow.AddDays(-5),
            EndDate = DateTime.UtcNow.AddDays(5),
            ClosedAt = closed?.UtcDateTime
        };
        db.Add(project);
        foreach (var status in statuses)
        {
            project.Missions.Add(new Mission
            {
                MissionCode = $"MS-{Guid.NewGuid():N}"[..23],
                Title = "Nhiệm vụ kiểm tra",
                AssignedToUserId = world.ManagerId,
                RegionId = world.RegionId,
                ManagerId = world.ManagerId,
                Status = status
            });
        }
        await db.SaveChangesAsync();
        return project.Id;
    }

    private WebApplicationFactory<MissionController> CreateFactory(DateTimeOffset cutover) =>
        new WebApplicationFactory<MissionController>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Testing");
            builder.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:DefaultConnection"] = pg.ConnectionString,
                ["Jwt:SecretKey"] = Be101ApiFactory.JwtSecret,
                ["Jwt:Issuer"] = Be101ApiFactory.JwtIssuer,
                ["Jwt:Audience"] = Be101ApiFactory.JwtAudience,
                ["RunMigrations"] = "false"
            }));
            builder.ConfigureServices(services => services.RemoveAll<IHostedService>());
        });

    private static HttpClient Client(WebApplicationFactory<MissionController> factory, Guid user, string role)
    {
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", Be101World.Token(user, role));
        return client;
    }

    private static async Task<JsonElement> ReadProjectAsync(HttpClient manager, Guid project)
    {
        using var response = await manager.GetAsync($"/api/v1/projects/{project}");
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data");
    }
}
