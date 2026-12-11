using System.Net;
using System.Net.Http.Headers;
using FluentAssertions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using UavPms.OperationsService.API.Controllers;
using UavPms.OperationsService.Application.Features.Assessments.DTOs;
using UavPms.OperationsService.Domain.Entities;
using UavPms.OperationsService.Domain.Enums;
using UavPms.Shared.Contracts.Constants;

namespace UavPms.OperationsService.IntegrationTests;

/// <summary>
/// BE-REQ-219 Gate 5 Integration Tests (HTTP + JWT + PostgreSQL thật):
/// - FR-002 / HC-01: ConfirmationDeadline chỉ là mốc nhắc; trước/đúng/sau hạn đều Accept & Confirm được 200 nếu đủ phân công/quyền/trạng thái.
/// - Lặp lại Accept sau hạn giữ tính idempotent và không nhân bản Notification / AuditLog.
/// - Giữ guard 401/403/409 và quy tắc Postpone D-28.
/// </summary>
[Collection(PostgresCollection.Name)]
public sealed class Be219AssignmentDeadlineAdvisoryGate5Tests(PostgresFixture pg)
{
    [Theory]
    [InlineData(-30)]
    [InlineData(0)]
    [InlineData(120)]
    public async Task FR002_AcceptAndConfirm_SucceedBeforeExactAndAfterConfirmationDeadline(int pastOffsetMinutes)
    {
        var world = await MissionWorld.CreateAsync(pg);
        var inspectorId = await world.AddUserAsync(UserRoles.Inspector);
        var analystId = await world.AddUserAsync(UserRoles.Analyst);
        var techId = await world.AddUserAsync(UserRoles.Technician);

        var start = DateTime.UtcNow.AddHours(3);
        var mission = await world.CreateAndDispatchMissionAsync(
            start,
            start.AddHours(2),
            inspectorId,
            await world.AddDroneAsync(),
            new MissionPersonnelAssignmentRequest(analystId, MissionAssignment.AnalystRole, true),
            new MissionPersonnelAssignmentRequest(techId, MissionAssignment.TechnicianRole, true));

        var deadline = DateTime.UtcNow.AddMinutes(-pastOffsetMinutes);
        await world.Write(db => db.Database.ExecuteSqlInterpolatedAsync($"""
            UPDATE "Missions" SET "ConfirmationDeadline" = {deadline} WHERE "Id" = {mission.Id}
            """));

        using var factory = new PostgresApiFactory(pg.ConnectionString);
        using var analystClient = AuthenticatedClient(factory, analystId, UserRoles.Analyst);
        using var techClient = AuthenticatedClient(factory, techId, UserRoles.Technician);
        using var inspectorClient = AuthenticatedClient(factory, inspectorId, UserRoles.Inspector);

        using var acceptAnalyst = await Be101World.PostJsonAsync(analystClient, $"/api/v1/missions/{mission.Id}/assignments/accept", null);
        acceptAnalyst.StatusCode.Should().Be(HttpStatusCode.OK);

        using var acceptTech = await Be101World.PostJsonAsync(techClient, $"/api/v1/missions/{mission.Id}/assignments/accept", null);
        acceptTech.StatusCode.Should().Be(HttpStatusCode.OK);

        using var confirmInspector = await Be101World.PostJsonAsync(inspectorClient, $"/api/v1/missions/{mission.Id}/confirm", new { reason = "Xác nhận nhận nhiệm vụ sau hạn" });
        confirmInspector.StatusCode.Should().Be(HttpStatusCode.OK);

        var actual = await world.LoadMissionAsync(mission.Id);
        actual.Status.Should().Be(MissionStatus.Confirmed);
        actual.Assignments.Should().OnlyContain(a => a.ResponseStatus == MissionAssignmentResponse.Accepted);
    }

    [Fact]
    public async Task FR002_AcceptAssignmentAfterDeadline_IsIdempotentWithoutDuplicateNotificationsOrAudits()
    {
        var world = await MissionWorld.CreateAsync(pg);
        var inspectorId = await world.AddUserAsync(UserRoles.Inspector);
        var analystId = await world.AddUserAsync(UserRoles.Analyst);

        var start = DateTime.UtcNow.AddHours(3);
        var mission = await world.CreateAndDispatchMissionAsync(
            start,
            start.AddHours(2),
            inspectorId,
            await world.AddDroneAsync(),
            new MissionPersonnelAssignmentRequest(analystId, MissionAssignment.AnalystRole, true));

        await world.Write(db => db.Database.ExecuteSqlInterpolatedAsync($"""
            UPDATE "Missions" SET "ConfirmationDeadline" = {DateTime.UtcNow.AddHours(-2)} WHERE "Id" = {mission.Id}
            """));

        using var factory = new PostgresApiFactory(pg.ConnectionString);
        using var inspectorClient = AuthenticatedClient(factory, inspectorId, UserRoles.Inspector);

        using var first = await Be101World.PostJsonAsync(inspectorClient, $"/api/v1/missions/{mission.Id}/assignments/accept", null);
        first.StatusCode.Should().Be(HttpStatusCode.OK);

        var afterFirst = await world.LoadMissionAsync(mission.Id);
        var firstRespondedAt = afterFirst.Assignments.Single(a => a.UserId == inspectorId).RespondedAt;
        var notifCountAfterFirst = await world.Read(db => db.Notifications.CountAsync(n => n.ReferenceId == mission.Id));
        var auditCountAfterFirst = await world.Read(db => db.AuditLogs.CountAsync(a => a.RecordId == mission.Id && a.ActionType == "ASSIGNMENT_ACCEPTED"));

        using var second = await Be101World.PostJsonAsync(inspectorClient, $"/api/v1/missions/{mission.Id}/assignments/accept", null);
        second.StatusCode.Should().Be(HttpStatusCode.OK);

        var afterSecond = await world.LoadMissionAsync(mission.Id);
        afterSecond.Assignments.Single(a => a.UserId == inspectorId).RespondedAt.Should().Be(firstRespondedAt);
        var notifCountAfterSecond = await world.Read(db => db.Notifications.CountAsync(n => n.ReferenceId == mission.Id));
        var auditCountAfterSecond = await world.Read(db => db.AuditLogs.CountAsync(a => a.RecordId == mission.Id && a.ActionType == "ASSIGNMENT_ACCEPTED"));

        notifCountAfterSecond.Should().Be(notifCountAfterFirst);
        auditCountAfterSecond.Should().Be(auditCountAfterFirst);
    }

    [Fact]
    public async Task FR002_Keeps401_403_InvalidState409_AndD28PostponeRulesRegardlessOfDeadline()
    {
        var world = await MissionWorld.CreateAsync(pg);
        var inspectorId = await world.AddUserAsync(UserRoles.Inspector);
        var analystId = await world.AddUserAsync(UserRoles.Analyst);
        var techId = await world.AddUserAsync(UserRoles.Technician);
        var outsiderId = await world.AddUserAsync(UserRoles.Inspector);

        var start = DateTime.UtcNow.AddHours(3);
        var mission = await world.CreateAndDispatchMissionAsync(
            start,
            start.AddHours(2),
            inspectorId,
            await world.AddDroneAsync(),
            new MissionPersonnelAssignmentRequest(analystId, MissionAssignment.AnalystRole, true),
            new MissionPersonnelAssignmentRequest(techId, MissionAssignment.TechnicianRole, true));

        await world.Write(db => db.Database.ExecuteSqlInterpolatedAsync($"""
            UPDATE "Missions" SET "ConfirmationDeadline" = {DateTime.UtcNow.AddHours(-2)} WHERE "Id" = {mission.Id}
            """));

        using var factory = new PostgresApiFactory(pg.ConnectionString);
        using var anonClient = factory.CreateClient();
        using var managerClient = AuthenticatedClient(factory, world.ManagerId, UserRoles.Manager);
        using var outsiderClient = AuthenticatedClient(factory, outsiderId, UserRoles.Inspector);
        using var inspectorClient = AuthenticatedClient(factory, inspectorId, UserRoles.Inspector);
        using var analystClient = AuthenticatedClient(factory, analystId, UserRoles.Analyst);
        using var techClient = AuthenticatedClient(factory, techId, UserRoles.Technician);

        (await Be101World.PostJsonAsync(anonClient, $"/api/v1/missions/{mission.Id}/assignments/accept", null))
            .StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        (await Be101World.PostJsonAsync(managerClient, $"/api/v1/missions/{mission.Id}/assignments/accept", null))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);

        (await Be101World.PostJsonAsync(outsiderClient, $"/api/v1/missions/{mission.Id}/assignments/accept", null))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);

        // Cả 3 role bắt buộc xác nhận sau hạn -> Confirmed
        (await Be101World.PostJsonAsync(analystClient, $"/api/v1/missions/{mission.Id}/assignments/accept", null))
            .StatusCode.Should().Be(HttpStatusCode.OK);
        (await Be101World.PostJsonAsync(techClient, $"/api/v1/missions/{mission.Id}/assignments/accept", null))
            .StatusCode.Should().Be(HttpStatusCode.OK);
        (await Be101World.PostJsonAsync(inspectorClient, $"/api/v1/missions/{mission.Id}/assignments/accept", null))
            .StatusCode.Should().Be(HttpStatusCode.OK);

        (await world.LoadMissionAsync(mission.Id)).Status.Should().Be(MissionStatus.Confirmed);

        // D-28: Confirmed vẫn chặn Postpone bằng 409
        var postponeConfirmed = await Be101World.PostJsonAsync(inspectorClient, $"/api/v1/missions/{mission.Id}/assignments/postpone", new { reason = "Dời lịch" });
        postponeConfirmed.StatusCode.Should().Be(HttpStatusCode.Conflict);

        // Cancelled mission -> Accept trả 409
        await world.Write(db => db.Database.ExecuteSqlInterpolatedAsync($"""
            UPDATE "Missions" SET "Status" = 'Cancelled' WHERE "Id" = {mission.Id};
            UPDATE "MissionAssignments" SET "ResponseStatus" = 'Pending' WHERE "MissionId" = {mission.Id};
            """));
        var acceptCancelled = await Be101World.PostJsonAsync(inspectorClient, $"/api/v1/missions/{mission.Id}/assignments/accept", null);
        acceptCancelled.StatusCode.Should().Be(HttpStatusCode.Conflict);
    }

    private static HttpClient AuthenticatedClient(PostgresApiFactory factory, Guid userId, params string[] roles)
    {
        var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", Be101World.Token(userId, roles));
        return client;
    }

    private sealed class PostgresApiFactory(string connectionString) : WebApplicationFactory<DronesController>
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
                ["RunMigrations"] = "false"
            }));
            builder.ConfigureServices(services => services.RemoveAll<IHostedService>());
        }
    }
}
