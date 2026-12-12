using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using UavPms.OperationsService.API.Controllers;
using UavPms.OperationsService.Domain.Entities;
using UavPms.OperationsService.Domain.Enums;
using UavPms.Shared.Contracts.Constants;

namespace UavPms.OperationsService.IntegrationTests;

[Collection(PostgresCollection.Name)]
public sealed class Be216MissionCompletionGate5Tests(PostgresFixture pg)
{
    [Fact]
    public async Task FR001_CompleteUsesInspectorAssignmentAndDirectRegionOrAdmin()
    {
        var world = await MissionWorld.CreateAsync(pg);
        var inspector = await world.AddUserAsync();
        var unassigned = await world.AddUserAsync();
        var outside = await world.AddUserAsync(inScope: false);
        var analyst = await world.AddUserAsync(UserRoles.Analyst);
        var technician = await world.AddUserAsync(UserRoles.Technician);
        var admin = await world.AddUserAsync(UserRoles.SystemAdmin, inScope: false);
        var mission = await SeedMissionAsync(world, inspector, outside);
        var path = $"/api/v1/missions/{mission}/complete";
        using var factory = new ApiFactory(pg.ConnectionString);
        using var anonymous = factory.CreateClient();
        using var manager = Client(factory, world.ManagerId, UserRoles.Manager);
        using var assigned = Client(factory, inspector, UserRoles.Inspector, UserRoles.Manager);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.PostAsync(path, null)).StatusCode);
        foreach (var (user, role) in new[] { (unassigned, UserRoles.Inspector), (outside, UserRoles.Inspector),
                     (analyst, UserRoles.Analyst), (technician, UserRoles.Technician) })
        {
            using var denied = Client(factory, user, role);
            Assert.Equal(HttpStatusCode.Forbidden, (await denied.PostAsync(path, null)).StatusCode);
        }

        using var missing = await assigned.PostAsync($"/api/v1/missions/{Guid.NewGuid()}/complete", null);
        using var managerAttempt = await manager.PostAsync(path, null);
        Assert.Multiple(
            () => Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode),
            () => Assert.Equal(HttpStatusCode.Forbidden, managerAttempt.StatusCode));
        Assert.Equal(HttpStatusCode.OK, (await assigned.PostAsync(path, null)).StatusCode);
        using var global = Client(factory, admin, UserRoles.SystemAdmin);
        var pending = await SeedMissionAsync(world);
        Assert.Equal(HttpStatusCode.OK, (await global.PostAsync($"/api/v1/missions/{pending}/complete", null)).StatusCode);
    }

    [Fact]
    public async Task FR003_CompleteRecordsAllSelectedTowersBeforeSnapshotAndRetiresSkipWrite()
    {
        var world = await MissionWorld.CreateAsync(pg);
        var inspector = await world.AddUserAsync();
        var mission = await SeedMissionAsync(world, inspector);
        using var factory = new ApiFactory(pg.ConnectionString);
        factory.Services.GetRequiredService<IConfiguration>()["InspectionProjects:MissionProgressCutoverUtc"] =
            DateTimeOffset.UtcNow.AddHours(-1).ToString("O");
        using var client = Client(factory, inspector, UserRoles.Inspector);
        var targetRoute = $"/api/v1/missions/{mission}/targets/{world.TowerIds[0]}/inspection";

        using var malformed = new StringContent("{", System.Text.Encoding.UTF8, "application/json");
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PutAsync(targetRoute, malformed)).StatusCode);
        var skip = await client.PutAsJsonAsync(targetRoute, new { status = "Skipped", skipReason = "Khuất tán cây" });
        Assert.Equal(HttpStatusCode.Conflict, skip.StatusCode);
        Assert.Equal("INVALID_TARGET_STATUS", (await skip.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("errorCode").GetString());
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsync($"/api/v1/missions/{mission}/complete", null)).StatusCode);

        await using var db = pg.CreateContext();
        var targets = await db.MissionTargets.Where(t => t.MissionId == mission).ToListAsync();
        Assert.Equal(2, targets.Count);
        Assert.All(targets, target => Assert.Equal(MissionTargetInspectionStatus.Pending, target.InspectionStatus));
        var report = await db.Reports.SingleAsync(r => r.SourceId == mission && r.Version == 1);
        using var snapshot = JsonDocument.Parse(report.Snapshot!);
        var rows = snapshot.RootElement.GetProperty("sections").GetProperty("Tuyến kiểm tra được giao");
        Assert.Equal(2, rows.GetArrayLength());
        Assert.All(rows.EnumerateArray(), row => Assert.DoesNotContain("Đã kiểm tra", row.GetString()));
        Assert.False(await db.Notifications.AnyAsync(n => n.ReferenceId == mission && n.Type == "MISSION_TARGET_SKIPPED"));
    }

    private async Task<Guid> SeedMissionAsync(MissionWorld world, params Guid[] inspectors)
    {
        await using var db = pg.CreateContext();
        var mission = new Mission
        {
            MissionCode = $"MS-216-{Guid.NewGuid():N}"[..23], Title = "BE-REQ-216",
            ManagerId = world.ManagerId, RegionId = world.RegionId, Status = MissionStatus.InProgress,
            StartedAt = DateTime.UtcNow.AddMinutes(-20),
            PlannedStart = DateTime.UtcNow.AddHours(-1), PlannedEnd = DateTime.UtcNow.AddHours(1)
        };
        db.Missions.Add(mission);
        db.MissionAssignments.AddRange(inspectors.Select(id => new MissionAssignment
        {
            MissionId = mission.Id, UserId = id, AssignedById = world.ManagerId,
            AssignmentRole = MissionAssignment.InspectorRole,
            Status = MissionAssignmentStatus.Active, ResponseStatus = MissionAssignmentResponse.Accepted
        }));
        db.MissionTargets.AddRange(world.TowerIds.Select((towerId, index) => new MissionTarget
        {
            MissionId = mission.Id, TowerId = towerId, Sequence = index + 1
        }));
        await db.SaveChangesAsync();
        await world.AddCompletedMediaAsync(mission.Id);
        return mission.Id;
    }

    private static HttpClient Client(ApiFactory factory, Guid user, params string[] roles)
    {
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", Be101World.Token(user, roles));
        return client;
    }

    private sealed class ApiFactory(string connection) : WebApplicationFactory<MissionController>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment("Testing");
            builder.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:DefaultConnection"] = connection,
                ["Jwt:SecretKey"] = Be101ApiFactory.JwtSecret,
                ["Jwt:Issuer"] = Be101ApiFactory.JwtIssuer,
                ["Jwt:Audience"] = Be101ApiFactory.JwtAudience,
                ["RunMigrations"] = "false"
            }));
            builder.ConfigureServices(services => services.RemoveAll<IHostedService>());
        }
    }
}
