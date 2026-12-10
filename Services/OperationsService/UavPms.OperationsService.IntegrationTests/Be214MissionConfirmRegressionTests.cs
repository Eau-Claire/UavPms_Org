using System.Net;
using System.Net.Http.Headers;
using FluentAssertions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using UavPms.OperationsService.API.Hubs;
using UavPms.OperationsService.Application.Features.Assessments.DTOs;
using UavPms.OperationsService.Domain.Entities;
using UavPms.OperationsService.Domain.Enums;
using UavPms.Shared.Contracts.Constants;

namespace UavPms.OperationsService.IntegrationTests;

[Collection(PostgresCollection.Name)]
public sealed class Be214MissionConfirmRegressionTests(PostgresFixture pg)
{
    [Fact]
    public async Task Confirm_RequiresOwnInspectorAssignment_AndAnalystCanStillAccept()
    {
        if (!pg.Available) return;
        var world = await MissionWorld.CreateAsync(pg);
        var inspectorId = await world.AddUserAsync();
        var analystId = await world.AddUserAsync(UserRoles.Analyst);
        await world.Write(db => db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO "UserRoles" ("UserId", "RoleId", "AssignedAt")
            SELECT {analystId}, "Id", now() FROM "Roles" WHERE "RoleName" = {UserRoles.Inspector}
            """));
        var start = DateTime.UtcNow.Date.AddHours(DateTime.UtcNow.Hour + 1);
        var mission = await world.CreateMissionAsync(start, start.AddHours(2), inspectorId, await world.AddDroneAsync(),
            new MissionPersonnelAssignmentRequest(analystId, MissionAssignment.AnalystRole, true));

        using var factory = new PostgresApiFactory(pg.ConnectionString);
        using var analyst = factory.CreateClient();
        using var inspector = factory.CreateClient();
        analyst.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer",
            Be101World.Token(analystId, UserRoles.Inspector, UserRoles.Analyst));
        inspector.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer",
            Be101World.Token(inspectorId, UserRoles.Inspector));

        var route = $"/api/v1/missions/{mission.Id}";
        using var denied = await Be101World.PostJsonAsync(analyst, route + "/confirm", new { reason = "Ready" });
        denied.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        var afterDenied = await world.LoadMissionAsync(mission.Id);
        afterDenied.Status.Should().Be(MissionStatus.PendingAcceptance);
        afterDenied.Version.Should().Be(mission.Version);
        afterDenied.Assignments.Single(a => a.UserId == analystId).ResponseStatus.Should().Be(MissionAssignmentResponse.Pending);
        (await world.Read(db => db.MissionCommunicationLogs.AnyAsync(l => l.MissionId == mission.Id && l.Type == "CONFIRM")))
            .Should().BeFalse();

        using var accepted = await Be101World.PostJsonAsync(analyst, route + "/assignments/accept", null);
        accepted.StatusCode.Should().Be(HttpStatusCode.OK);
        using var confirmed = await Be101World.PostJsonAsync(inspector, route + "/confirm", new { reason = "Ready" });
        confirmed.StatusCode.Should().Be(HttpStatusCode.OK);
        var afterAccepted = await world.LoadMissionAsync(mission.Id);
        afterAccepted.Assignments.Single(a => a.UserId == analystId).ResponseStatus.Should().Be(MissionAssignmentResponse.Accepted);
        afterAccepted.Assignments.Single(a => a.UserId == inspectorId).ResponseStatus.Should().Be(MissionAssignmentResponse.Accepted);
    }

    private sealed class PostgresApiFactory(string connectionString) : WebApplicationFactory<TelemetryHub>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment("Testing");
            builder.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:DefaultConnection"] = connectionString,
                ["Jwt:SecretKey"] = Be101ApiFactory.JwtSecret,
                ["Jwt:Issuer"] = Be101ApiFactory.JwtIssuer,
                ["Jwt:Audience"] = Be101ApiFactory.JwtAudience,
                ["Mqtt:Enabled"] = "false",
                ["RunMigrations"] = "false"
            }));
            builder.ConfigureServices(services => services.RemoveAll<IHostedService>());
        }
    }
}
