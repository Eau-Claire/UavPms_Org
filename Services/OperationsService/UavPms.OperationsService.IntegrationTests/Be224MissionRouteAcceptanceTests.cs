using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using UavPms.OperationsService.API.Controllers;
using UavPms.OperationsService.Domain.Entities;
using UavPms.OperationsService.Domain.Enums;
using UavPms.Shared.Contracts.Constants;

namespace UavPms.OperationsService.IntegrationTests;

[Collection(PostgresCollection.Name)]
public sealed class Be224MissionRouteAcceptanceTests(PostgresFixture pg)
{
    [Fact]
    public async Task FR003_CompletePreservesTargetAndExportsAnAssignedRoutePdf()
    {
        var world = await MissionWorld.CreateAsync(pg);
        var inspector = await world.AddUserAsync(UserRoles.Inspector);
        var mission = new Mission
        {
            MissionCode = $"MS-{world.Tag}", Title = "Kiểm tra hành lang", ManagerId = world.ManagerId,
            RegionId = world.RegionId, Status = MissionStatus.InProgress, StartedAt = DateTime.UtcNow.AddHours(-1)
        };
        var tower = world.TowerIds[0];
        await using var db = pg.CreateContext();
        db.Add(mission);
        mission.Assignments.Add(new MissionAssignment
        {
            UserId = inspector, AssignmentRole = MissionAssignment.InspectorRole, Status = MissionAssignmentStatus.Active,
            ResponseStatus = MissionAssignmentResponse.Accepted, AssignedById = world.ManagerId
        });
        mission.MissionTargets.Add(new MissionTarget { TowerId = tower, Sequence = 1 });
        await db.SaveChangesAsync();
        await world.AddCompletedMediaAsync(mission.Id);

        using var factory = new WebApplicationFactory<MissionController>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Testing");
            builder.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:DefaultConnection"] = pg.ConnectionString,
                ["Jwt:SecretKey"] = Be101ApiFactory.JwtSecret,
                ["Jwt:Issuer"] = Be101ApiFactory.JwtIssuer,
                ["Jwt:Audience"] = Be101ApiFactory.JwtAudience,
                ["RunMigrations"] = "false",
                ["InspectionProjects:MissionProgressCutoverUtc"] = DateTimeOffset.UtcNow.AddMinutes(-30).ToString("O")
            }));
            builder.ConfigureServices(services => services.RemoveAll<IHostedService>());
        });
        var missionUrl = $"/api/v1/missions/{mission.Id}";
        using var member = factory.CreateClient();
        member.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", Be101World.Token(inspector, UserRoles.Inspector));
        using var write = await member.PutAsJsonAsync($"{missionUrl}/targets/{tower}/inspection", new { status = "Inspected" });
        Assert.Equal(HttpStatusCode.Conflict, write.StatusCode);
        Assert.Equal("INVALID_TARGET_STATUS", (await write.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("errorCode").GetString());
        Assert.False(await db.AuditLogs.AnyAsync(a => a.RecordId == mission.Id && a.ActionType == "TARGET_INSPECTED"));
        using var complete = await member.PostAsync($"{missionUrl}/complete", null);
        Assert.Equal(HttpStatusCode.OK, complete.StatusCode);
        using var detail = await member.GetAsync(missionUrl);
        var data = (await detail.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data");
        Assert.False(data.GetProperty("showsTowerProgress").GetBoolean());
        Assert.Equal(MissionTargetInspectionStatus.Pending, await db.MissionTargets.AsNoTracking()
            .Where(t => t.MissionId == mission.Id && t.TowerId == tower).Select(t => t.InspectionStatus).SingleAsync());

        var report = await db.Reports.AsNoTracking().SingleAsync(r => r.SourceId == mission.Id);
        using var snapshot = JsonDocument.Parse(report.Snapshot!);
        var sections = snapshot.RootElement.GetProperty("sections");
        Assert.Single(sections.GetProperty("Tuyến kiểm tra được giao").EnumerateArray());
        Assert.Single(sections.GetProperty("Minh chứng").EnumerateArray());
        Assert.False(sections.TryGetProperty("Cột điện và kết quả kiểm tra", out _));
        using var manager = factory.CreateClient();
        manager.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", Be101World.Token(world.ManagerId, UserRoles.Manager));
        var reportUrl = $"/api/v1/reports/{report.Id}";
        using var generate = await manager.PostAsync($"{reportUrl}/generate?format=pdf", null);
        Assert.Equal(HttpStatusCode.OK, generate.StatusCode);
        var pdf = await generate.Content.ReadAsByteArrayAsync();
        Assert.StartsWith("%PDF-", Encoding.ASCII.GetString(pdf, 0, 5));
        Assert.Equal(pdf, await manager.GetByteArrayAsync($"{reportUrl}/download?format=pdf"));
    }
}
