using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using UavPms.OperationsService.API.Controllers;
using UavPms.OperationsService.Application.Features.Assessments.DTOs;
using UavPms.OperationsService.Domain.Entities;
using UavPms.OperationsService.Domain.Enums;
using UavPms.Shared.Contracts.Constants;

namespace UavPms.OperationsService.IntegrationTests;

[Collection(PostgresCollection.Name)]
public sealed class Be217MissionStateGate5Tests(PostgresFixture pg)
{
    [Fact]
    public async Task FR001_CreateFromAssessmentWithoutFlagSavesDraftWithoutActiveBookings()
    {
        var world = await MissionWorld.CreateAsync(pg);
        var inspector = await world.AddUserAsync();
        var roster = await world.WithAllRolesAsync([new MissionPersonnelAssignmentRequest(inspector, "INSPECTOR", true)]);
        var drone = await world.AddDroneAsync();
        var start = DateTime.UtcNow.AddDays(2);
        var assessment = await world.AddAssessmentAsync(start, start.AddHours(3), roster.Select(x => x.UserId), [drone]);
        var mission = await world.CreateMissionAsync(MissionWorld.Request(assessment, roster, [drone]));

        var actual = await world.LoadMissionAsync(mission.Id);
        actual.Status.Should().Be(MissionStatus.Draft);
        (await world.BookingsAsync(mission.Id)).Should().NotContain(b => b.Status == ResourceBookingStatus.Active);
    }

    [Theory]
    [InlineData(MissionStatus.Confirmed, false)]
    [InlineData(MissionStatus.Ready, false)]
    [InlineData(MissionStatus.Confirmed, true)]
    [InlineData(MissionStatus.Ready, true)]
    public async Task FR002_PostponeCannotMoveConfirmedOrReadyBackwards(MissionStatus status, bool byMember)
    {
        var world = await MissionWorld.CreateAsync(pg);
        var inspector = await world.AddUserAsync();
        var mission = await SeedAsync(world, status, inspector: inspector);
        using var factory = new ApiFactory(pg.ConnectionString);
        using var client = byMember
            ? Client(factory, inspector, UserRoles.Inspector)
            : Client(factory, world.ManagerId, UserRoles.Manager);
        var action = byMember ? "assignments/postpone" : "postpone";
        using var response = await client.PostAsJsonAsync(Route(mission.Id, action), new { reason = "Cần kiểm tra lại thiết bị" });

        await AssertConflictAsync(response, "INVALID_MISSION_STATE");
        (await world.LoadMissionAsync(mission.Id)).Status.Should().Be(status);
    }

    [Theory]
    [InlineData(MissionStatus.Confirmed)]
    [InlineData(MissionStatus.Ready)]
    public async Task FR003_ConfirmedOrReadyCannotReplaceAnActiveAssignment(MissionStatus status)
    {
        var world = await MissionWorld.CreateAsync(pg);
        var inspector = await world.AddUserAsync();
        var replacement = await world.AddUserAsync();
        var mission = await SeedAsync(world, status, inspector: inspector);
        var assignment = (await world.LoadMissionAsync(mission.Id)).ActiveAssignments().Single();
        using var factory = new ApiFactory(pg.ConnectionString);
        using var client = Client(factory, world.ManagerId, UserRoles.Manager);
        using var response = await client.PostAsJsonAsync(Route(mission.Id, $"assignments/{assignment.Id}/reassign"),
            new { newUserId = replacement, reason = "Thay người khi chưa Start" });

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        var actual = await world.LoadMissionAsync(mission.Id);
        actual.Status.Should().Be(status);
        actual.ActiveAssignments().Select(x => x.UserId).Should().Equal(inspector);
    }

    [Theory]
    [InlineData(MissionStatus.PendingAcceptance)]
    [InlineData(MissionStatus.Confirmed)]
    public async Task FR004_StartBeforeReadyIsRejected(MissionStatus status)
    {
        var world = await MissionWorld.CreateAsync(pg);
        var inspector = await world.AddUserAsync();
        var mission = await SeedAsync(world, status, inspector: inspector);
        using var factory = new ApiFactory(pg.ConnectionString);
        using var client = Client(factory, inspector, UserRoles.Inspector);
        using var response = await client.PostAsync(Route(mission.Id, "start"), null);

        await AssertConflictAsync(response, "INVALID_MISSION_STATE");
        (await world.LoadMissionAsync(mission.Id)).StartedAt.Should().BeNull();
    }

    [Theory]
    [InlineData(MissionStatus.Draft)]
    [InlineData(MissionStatus.PendingAcceptance)]
    [InlineData(MissionStatus.Confirmed)]
    [InlineData(MissionStatus.Ready)]
    [InlineData(MissionStatus.Postponed)]
    [InlineData(MissionStatus.InProgress)]
    [InlineData(MissionStatus.Suspended)]
    public async Task FR005_SuspendBeforeStartIsRejected(MissionStatus status)
    {
        var world = await MissionWorld.CreateAsync(pg);
        var mission = await SeedAsync(world, status);
        using var factory = new ApiFactory(pg.ConnectionString);
        using var manager = Client(factory, world.ManagerId, UserRoles.Manager);
        using var response = await manager.PostAsJsonAsync(Route(mission.Id, "suspend"), new { reason = "Kiểm tra hiện trường" });

        await AssertConflictAsync(response, "INVALID_MISSION_STATE");
        var actual = await world.LoadMissionAsync(mission.Id);
        actual.Status.Should().Be(status);
        actual.StartedAt.Should().BeNull();
        (await world.Read(db => db.MissionCommunicationLogs.AnyAsync(x => x.MissionId == mission.Id && x.Type == "SUSPEND")))
            .Should().BeFalse();
    }

    [Theory]
    [InlineData(MissionStatus.Confirmed)]
    [InlineData(MissionStatus.Ready)]
    public async Task FR005_AdminCannotSuspendBeforeStart(MissionStatus status)
    {
        var world = await MissionWorld.CreateAsync(pg);
        var adminId = await world.AddUserAsync(UserRoles.SystemAdmin, inScope: false);
        var mission = await SeedAsync(world, status);
        using var factory = new ApiFactory(pg.ConnectionString);
        using var admin = Client(factory, adminId, UserRoles.SystemAdmin);
        using var response = await admin.PostAsJsonAsync(Route(mission.Id, "suspend"), new { reason = "Kiểm tra hiện trường" });

        await AssertConflictAsync(response, "INVALID_MISSION_STATE");
        (await world.LoadMissionAsync(mission.Id)).Status.Should().Be(status);
    }

    [Fact]
    public async Task FR005_SuspendAndResumeAfterStartKeepMissionAndOriginalStart()
    {
        var world = await MissionWorld.CreateAsync(pg);
        var mission = await SeedAsync(world, MissionStatus.InProgress, hasStarted: true);
        var startedAt = (await world.LoadMissionAsync(mission.Id)).StartedAt;
        using var factory = new ApiFactory(pg.ConnectionString);
        using var manager = Client(factory, world.ManagerId, UserRoles.Manager);
        using var suspend = await manager.PostAsJsonAsync(Route(mission.Id, "suspend"), new { reason = "Kiểm tra hiện trường" });
        Assert.Equal(HttpStatusCode.OK, suspend.StatusCode);
        (await world.LoadMissionAsync(mission.Id)).Status.Should().Be(MissionStatus.Suspended);

        using var resume = await manager.PostAsJsonAsync(Route(mission.Id, "resume"), new { reason = "Tiếp tục kiểm tra" });
        Assert.Equal(HttpStatusCode.OK, resume.StatusCode);
        var actual = await world.LoadMissionAsync(mission.Id);
        actual.Status.Should().Be(MissionStatus.InProgress);
        actual.StartedAt.Should().Be(startedAt);
    }

    [Fact]
    public async Task FR005_LegacySuspendedBeforeStartCannotResume()
    {
        var world = await MissionWorld.CreateAsync(pg);
        var mission = await SeedAsync(world, MissionStatus.Suspended);
        using var factory = new ApiFactory(pg.ConnectionString);
        using var manager = Client(factory, world.ManagerId, UserRoles.Manager);
        using var response = await manager.PostAsJsonAsync(Route(mission.Id, "resume"), new { reason = "Muốn nối lại" });

        await AssertConflictAsync(response, "INVALID_MISSION_STATE");
        var actual = await world.LoadMissionAsync(mission.Id);
        actual.Status.Should().Be(MissionStatus.Suspended);
        actual.StartedAt.Should().BeNull();
    }

    [Fact]
    public async Task FR005_FR006_LegacySuspendedBeforeStartCanCancel()
    {
        var world = await MissionWorld.CreateAsync(pg);
        var mission = await SeedAsync(world, MissionStatus.Suspended);
        using var factory = new ApiFactory(pg.ConnectionString);
        using var manager = Client(factory, world.ManagerId, UserRoles.Manager);
        using var cancel = await manager.PostAsJsonAsync(Route(mission.Id, "cancel"), new { reason = "Đóng bản ghi đình chỉ cũ" });

        Assert.Equal(HttpStatusCode.OK, cancel.StatusCode);
        var actual = await world.LoadMissionAsync(mission.Id);
        actual.Status.Should().Be(MissionStatus.Cancelled);
        actual.StartedAt.Should().BeNull();
    }

    [Theory]
    [InlineData(MissionStatus.Completed)]
    [InlineData(MissionStatus.Cancelled)]
    public async Task FR006_TerminalStatesCannotBeCancelledOrSuspended(MissionStatus status)
    {
        var world = await MissionWorld.CreateAsync(pg);
        var mission = await SeedAsync(world, status, hasStarted: true);
        using var factory = new ApiFactory(pg.ConnectionString);
        using var manager = Client(factory, world.ManagerId, UserRoles.Manager);
        foreach (var action in new[] { "cancel", "suspend" })
        {
            using var response = await manager.PostAsJsonAsync(Route(mission.Id, action), new { reason = "Kiểm tra trạng thái cuối" });
            await AssertConflictAsync(response, "INVALID_MISSION_STATE");
        }
        (await world.LoadMissionAsync(mission.Id)).Status.Should().Be(status);
    }

    [Fact]
    public async Task HC001_SuspendRejectsUnauthenticatedWrongRoleAndWrongRegion()
    {
        var world = await MissionWorld.CreateAsync(pg);
        var inspector = await world.AddUserAsync();
        var outside = await world.AddUserAsync(UserRoles.Manager, inScope: false);
        var mission = await SeedAsync(world, MissionStatus.InProgress, hasStarted: true, inspector: inspector);
        using var factory = new ApiFactory(pg.ConnectionString);
        using var anonymous = factory.CreateClient();
        using var wrongRole = Client(factory, inspector, UserRoles.Inspector);
        using var wrongRegion = Client(factory, outside, UserRoles.Manager);
        var path = Route(mission.Id, "suspend");
        var body = new { reason = "Kiểm tra vùng" };

        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.PostAsJsonAsync(path, body)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await wrongRole.PostAsJsonAsync(path, body)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await wrongRegion.PostAsJsonAsync(path, body)).StatusCode);
        (await world.LoadMissionAsync(mission.Id)).Status.Should().Be(MissionStatus.InProgress);
    }

    [Fact]
    public async Task HC001_SuspendRejectsMalformedJson()
    {
        var world = await MissionWorld.CreateAsync(pg);
        var mission = await SeedAsync(world, MissionStatus.InProgress, hasStarted: true);
        using var factory = new ApiFactory(pg.ConnectionString);
        using var manager = Client(factory, world.ManagerId, UserRoles.Manager);
        using var malformed = new StringContent("{", System.Text.Encoding.UTF8, "application/json");
        using var response = await manager.PostAsync(Route(mission.Id, "suspend"), malformed);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        (await world.LoadMissionAsync(mission.Id)).Status.Should().Be(MissionStatus.InProgress);
    }

    [Fact]
    public async Task HC001_SuspendMissingMissionReturnsNotFound()
    {
        var world = await MissionWorld.CreateAsync(pg);
        using var factory = new ApiFactory(pg.ConnectionString);
        using var manager = Client(factory, world.ManagerId, UserRoles.Manager);
        using var response = await manager.PostAsJsonAsync(Route(Guid.NewGuid(), "suspend"), new { reason = "Kiểm tra ID không tồn tại" });

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    private async Task<Mission> SeedAsync(MissionWorld world, MissionStatus status, bool hasStarted = false, Guid? inspector = null)
    {
        var now = DateTime.UtcNow;
        var m = new Mission
        {
            MissionCode = $"MS-217-{Guid.NewGuid():N}"[..23], Title = "BE-REQ-217",
            ManagerId = world.ManagerId, RegionId = world.RegionId, Status = status,
            PlannedStart = now.AddMinutes(-30), PlannedEnd = now.AddHours(1),
            StartedAt = hasStarted ? now.AddMinutes(-20) : null
        };
        await world.Write(db =>
        {
            db.Missions.Add(m);
            if (inspector is Guid id)
            {
                db.MissionAssignments.Add(new MissionAssignment
                {
                    MissionId = m.Id, UserId = id, AssignedById = world.ManagerId,
                    AssignmentRole = MissionAssignment.InspectorRole, IsRequired = true,
                    Status = MissionAssignmentStatus.Active, ResponseStatus = MissionAssignmentResponse.Accepted
                });
            }
            return Task.CompletedTask;
        });
        return m;
    }

    private static string Route(Guid missionId, string action) => $"/api/v1/missions/{missionId}/{action}";

    private static async Task AssertConflictAsync(HttpResponseMessage response, string code)
    {
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.False(body.GetProperty("success").GetBoolean());
        Assert.Equal(code, body.GetProperty("errorCode").GetString());
    }

    private static HttpClient Client(ApiFactory factory, Guid user, string role)
    {
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", Be101World.Token(user, role));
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
